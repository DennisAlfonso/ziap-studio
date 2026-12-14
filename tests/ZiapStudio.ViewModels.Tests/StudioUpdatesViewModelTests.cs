using System.Net;
using System.Security.Cryptography;
using ZiapStudio.Services.Updates;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class StudioUpdatesViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ziap-update-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] Contents = [1, 2, 3];
    private StudioUpdateSettingsStore Store => new(Path.Combine(_root, "settings.json"), Path.Combine(_root, "downloads"));
    private static StudioBuildManifest Manifest(int build) => new()
    {
        SchemaVersion = 1, AppId = "ziap-studio", Channel = "stable", Build = build, Version = "0.2." + build,
        PublishedAt = DateTimeOffset.UtcNow, ReleaseNotes = "Novità", MinimumWindowsBuild = 19041, MinimumUpdaterVersion = "1.0.0",
        Packages = [new() { Rid = "win-x64", Format = "zip", FileName = "Studio.zip", Size = Contents.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(Contents)).ToLowerInvariant(), ArchiveRoot = "" }],
    };
    private StudioUpdatesViewModel Model(FakeClient client, Func<bool>? authenticated = null, int installedBuild = 1) => new(Store, client,
        new StudioBuildDownloader(new HttpClient(new Handler()), client), authenticated ?? (() => true), "0.2." + installedBuild, installedBuild, "win-x64", 26100);

    [Fact]
    public async Task ManualPreferenceSuppressesStartupAndLoginChecksButAllowsExplicitCheck()
    {
        var store = Store; await store.SaveAsync(store.Defaults with { CheckAutomatically = false });
        var client = new FakeClient(); var model = Model(client);
        await model.InitializeAsync(); await model.AuthenticationChangedAsync(); await model.CheckAsync(automatic: true);
        Assert.Equal(0, client.Checks); Assert.Empty(model.Releases);
        await model.CheckAsync(); Assert.Equal(1, client.Checks); Assert.True(model.HasNewVersion); Assert.Equal(0, client.Downloads);
    }

    [Fact]
    public async Task IgnoredVersionsRemainVisibleAndManuallyDownloadable()
    {
        var store = Store; await store.SaveAsync(store.Defaults with { DownloadAutomatically = true, IgnoredBuilds = [2] });
        var client = new FakeClient(); var model = Model(client);
        await model.InitializeAsync();
        Assert.Equal(2, model.Releases.Count); Assert.True(model.IsSelectedIgnored); Assert.False(model.HasNewVersion);
        Assert.Equal(0, client.Downloads); Assert.True(model.CanDownload);
        await model.DownloadSelectedAsync(); Assert.Equal(1, client.Downloads); Assert.True(model.HasSelectedDownload);
        await model.ToggleIgnoredAsync(); Assert.False(model.IsSelectedIgnored); Assert.True(model.HasNewVersion);
    }

    [Fact]
    public async Task UserMayChooseAnOlderBuildAndDeleteOnlyItsDownloadedZip()
    {
        var client = new FakeClient(); var model = Model(client, installedBuild: 2);
        await model.InitializeAsync(); model.SelectedRelease = model.Releases.Single(r => r.Manifest.Build == 1);
        Assert.True(model.CanDownload); await model.DownloadSelectedAsync(); Assert.Equal(1, client.LastDownloadedBuild);
        var keepPath = Path.Combine(model.DownloadDirectory, "keep.txt"); await File.WriteAllTextAsync(keepPath, "keep");
        model.RemoveSelectedDownload(); Assert.False(model.HasSelectedDownload); Assert.True(File.Exists(keepPath));
    }

    [Fact]
    public async Task AutomaticDownloadIsOptInAndNeverDownloadsOlderCurrentBuild()
    {
        var store = Store; await store.SaveAsync(store.Defaults with { DownloadAutomatically = true });
        var client = new FakeClient(); var model = Model(client);
        await model.InitializeAsync(); Assert.Equal(1, client.Downloads);
        var alreadyCurrentClient = new FakeClient(); var alreadyCurrent = Model(alreadyCurrentClient, installedBuild: 2);
        await alreadyCurrent.InitializeAsync(); Assert.False(alreadyCurrent.HasNewVersion);
        Assert.Equal(0, alreadyCurrentClient.Downloads);
    }

    [Fact]
    public async Task SignOutCancelsPendingCatalogAndPreventsLateResults()
    {
        var authenticated = true;
        var client = new FakeClient { Pending = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var model = Model(client, () => authenticated);
        var checking = model.InitializeAsync(); Assert.True(model.IsBusy);
        authenticated = false; await model.AuthenticationChangedAsync(); await checking;
        Assert.Empty(model.Releases); Assert.False(model.CanCheck); Assert.False(model.CanDownload); Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task PreferencesCanBeChangedWhileSignedOutAndPersistAcrossRestart()
    {
        var client = new FakeClient(); var model = Model(client, () => false);
        await model.InitializeAsync(); model.CheckAutomatically = false; model.DownloadAutomatically = true; model.Channel = "preview";
        await model.SetDownloadDirectoryAsync(Path.Combine(_root, "chosen"));
        var restarted = Model(client, () => false); await restarted.InitializeAsync();
        Assert.False(restarted.CheckAutomatically); Assert.True(restarted.DownloadAutomatically); Assert.Equal("preview", restarted.Channel);
        Assert.Equal(Path.Combine(_root, "chosen"), restarted.DownloadDirectory); Assert.Equal(0, client.Checks);
    }

    [Fact]
    public async Task UnsignedReleasesCanBeDownloadedButNeverAutomaticallyInstalled()
    {
        var client = new FakeClient(); var model = Model(client); var installs = 0;
        model.InstallRequested = (_, _, _) => { installs++; return Task.FromResult(true); };
        await model.InitializeAsync(); await model.DownloadSelectedAsync(); await model.InstallSelectedAsync();
        Assert.False(model.CanInstall); Assert.Equal(0, installs); Assert.True(model.HasSelectedDownload);
    }

    [Fact]
    public async Task AutomaticDownloadNeverInstallsAndExplicitInstallationMayBeCancelledOrRetried()
    {
        var store = Store; await store.SaveAsync(store.Defaults with { DownloadAutomatically = true });
        var client = new FakeClient { Signed = new("not-used-by-fake-installer", new(1, "RSA-PSS-SHA256", "test", "hash", "signature")) };
        var model = Model(client); var installs = 0;
        model.InstallRequested = (release, path, token) =>
        {
            installs++; Assert.True(model.IsInstalling); Assert.False(model.CanInstall); Assert.True(File.Exists(path));
            Assert.Equal(2, release.Manifest.Build); return Task.FromResult(false);
        };
        await model.InitializeAsync(); Assert.Equal(0, installs); Assert.True(model.CanInstall);
        await model.InstallSelectedAsync(); Assert.Equal(1, installs); Assert.True(model.CanInstall); Assert.False(model.IsBusy);
        model.InstallRequested = (_, _, _) => throw new StudioUpdateException("Preparazione fallita");
        await model.InstallSelectedAsync(); Assert.Equal("Preparazione fallita", model.Message); Assert.True(model.CanInstall);
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
    private sealed class Handler : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Contents) }); }
    private sealed class FakeClient : IStudioBuildClient
    {
        public StudioSignedManifest? Signed;
        public int Checks, Downloads, LastDownloadedBuild;
        public TaskCompletionSource<StudioBuildCatalog>? Pending;
        public Task<StudioBuildCatalog> GetCatalogAsync(string channel, CancellationToken cancellationToken)
        {
            Checks++;
            return Pending is not null ? Pending.Task.WaitAsync(cancellationToken) : Task.FromResult(new StudioBuildCatalog([new(Manifest(2), true, Signed), new(Manifest(1), false, Signed)]));
        }
        public Task<StudioDownloadGrant> GetDownloadAsync(StudioBuildManifest release, StudioBuildPackage package, CancellationToken cancellationToken)
        {
            Downloads++; LastDownloadedBuild = release.Build;
            return Task.FromResult(new StudioDownloadGrant(release.Build, package.Rid, package.FileName, package.Size, package.Sha256, "https://storage.googleapis.com/bucket/Studio.zip", DateTimeOffset.UtcNow.AddMinutes(5)));
        }
    }
}
