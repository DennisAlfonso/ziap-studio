using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZiapStudio.Services.Authentication;
using ZiapStudio.Services.Updates;

namespace ZiapStudio.Services.Tests;

public sealed class StudioUpdatesTests
{
    private static readonly byte[] Contents = Encoding.UTF8.GetBytes("verified package");
    private static StudioBuildManifest Release() => new()
    {
        SchemaVersion = 1, AppId = "ziap-studio", Channel = "stable", Version = "0.2.1", Build = 1,
        PublishedAt = DateTimeOffset.UtcNow, ReleaseNotes = "Release", MinimumWindowsBuild = 19041, MinimumUpdaterVersion = "1.0.0",
        Packages = [new() { Rid = "win-x64", Format = "zip", FileName = "Studio.zip", Size = Contents.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(Contents)).ToLowerInvariant(), ArchiveRoot = "Studio" }],
    };

    [Fact]
    public async Task SettingsRoundTripPreservesManualControlAndNormalizesUnknownInput()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.RootPath, "updates.json");
        var store = new StudioUpdateSettingsStore(path, workspace.RootPath);
        var settings = store.Defaults with { CheckAutomatically = false, DownloadAutomatically = true, Channel = "preview", IgnoredBuilds = [4, 9] };
        await store.SaveAsync(settings);
        var actual = await store.LoadAsync();
        Assert.False(actual.CheckAutomatically); Assert.True(actual.DownloadAutomatically);
        Assert.Equal("preview", actual.Channel); Assert.Equal([4, 9], actual.IgnoredBuilds);
        await File.WriteAllTextAsync(path, """{"schemaVersion":1,"channel":"other","downloadDirectory":"../escape","ignoredBuilds":[0,-1,4,4]}""");
        actual = await store.LoadAsync();
        Assert.Equal("stable", actual.Channel); Assert.Equal(workspace.RootPath, actual.DownloadDirectory); Assert.Equal([4], actual.IgnoredBuilds);
    }

    [Fact]
    public void ManifestRejectsTraversalDuplicateRidsAndIncompleteMetadata()
    {
        var release = Release(); release.Validate();
        Assert.Throws<StudioUpdateException>(() => (release with { Packages = [release.Packages[0] with { FileName = "../Studio.zip" }] }).Validate());
        Assert.Throws<StudioUpdateException>(() => (release with { Packages = [release.Packages[0], release.Packages[0]] }).Validate());
        Assert.Throws<StudioUpdateException>(() => (release with { Packages = [release.Packages[0] with { Sha256 = null! }] }).Validate());
        Assert.Throws<StudioUpdateException>(() => (release with { Version = "0.3A" }).Validate());
        Assert.Throws<StudioUpdateException>(() => (release with { Version = "1.0.0-beta.1" }).Validate());
        Assert.Throws<StudioUpdateException>(() => (release with { SchemaVersion = 2 }).Validate());
    }

    [Fact]
    public async Task CatalogUsesCurrentAccountTokenAndRejectsCrossChannelData()
    {
        var calls = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            calls++;
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme); Assert.Equal("current-id-token", request.Headers.Authorization?.Parameter);
            Assert.Equal("?channel=preview", request.RequestUri!.Query);
            return Json(new { releases = new[] { new { manifest = Release(), isCurrent = true } } });
        }));
        var client = Client(http, new Tokens("current-id-token"));
        await Assert.ThrowsAsync<StudioUpdateException>(() => client.GetCatalogAsync("preview", default));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task MissingSessionNeverMakesNetworkRequest()
    {
        using var http = new HttpClient(new Handler(_ => throw new Exception("Unexpected network request")));
        await Assert.ThrowsAsync<StudioUpdateException>(() => Client(http, new Tokens(null)).GetCatalogAsync("stable", default));
    }

    [Theory]
    [InlineData("https://evil.example/Studio.zip")]
    [InlineData("http://storage.googleapis.com/Studio.zip")]
    [InlineData("https://storage.googleapis.com.evil.example/Studio.zip")]
    public async Task DownloadGrantRejectsUntrustedHosts(string url)
    {
        var release = Release(); var package = release.Packages[0];
        using var http = new HttpClient(new Handler(_ => Json(new StudioDownloadGrant(1, package.Rid, package.FileName, package.Size, package.Sha256, url, DateTimeOffset.UtcNow.AddMinutes(5)))));
        await Assert.ThrowsAsync<StudioUpdateException>(() => Client(http, new Tokens("token")).GetDownloadAsync(release, package, default));
    }

    [Fact]
    public async Task VerifiedDownloadIsAtomicAndNeverSendsBearerToStorage()
    {
        using var workspace = new TestWorkspace();
        var release = Release(); var calls = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            calls++; Assert.Null(request.Headers.Authorization);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Contents) };
        }));
        var downloader = new StudioBuildDownloader(http, new GrantClient());
        var path = await downloader.DownloadAsync(workspace.RootPath, release, release.Packages[0], null, default);
        Assert.Equal(Contents, await File.ReadAllBytesAsync(path));
        await downloader.DownloadAsync(workspace.RootPath, release, release.Packages[0], null, default);
        Assert.Equal(1, calls); // A verified cache hit avoids downloading the ZIP again.
        Assert.Empty(Directory.GetFiles(workspace.RootPath, "*.partial", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task CorruptDownloadNeverReplacesExistingFileAndRemovesPartialFile()
    {
        using var workspace = new TestWorkspace();
        var release = Release();
        var path = StudioBuildDownloader.GetPackagePath(workspace.RootPath, release, release.Packages[0]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); await File.WriteAllTextAsync(path, "keep existing file");
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[Contents.Length]) }));
        var downloader = new StudioBuildDownloader(http, new GrantClient());
        await Assert.ThrowsAsync<StudioUpdateException>(() => downloader.DownloadAsync(workspace.RootPath, release, release.Packages[0], null, default));
        Assert.Equal("keep existing file", await File.ReadAllTextAsync(path));
        Assert.Empty(Directory.GetFiles(workspace.RootPath, "*.partial", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task CancelledDownloadLeavesNoPublishedFile()
    {
        using var workspace = new TestWorkspace(); var release = Release(); using var cancellation = new CancellationTokenSource();
        using var http = new HttpClient(new Handler(_ => { cancellation.Cancel(); return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Contents) }; }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new StudioBuildDownloader(http, new GrantClient()).DownloadAsync(workspace.RootPath, release, release.Packages[0], null, cancellation.Token));
        Assert.Empty(Directory.GetFiles(workspace.RootPath, "*", SearchOption.AllDirectories));
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json") };
    private static HttpStudioBuildClient Client(HttpClient http, IIdTokenProvider tokens) => new(http, new("https://service.example/catalog"), new("https://service.example/download"), tokens);
    private sealed class Tokens(string? token) : IIdTokenProvider { public Task<string?> GetValidIdTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(token); }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request)); }
    private sealed class GrantClient : IStudioBuildClient
    {
        public Task<StudioBuildCatalog> GetCatalogAsync(string channel, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<StudioDownloadGrant> GetDownloadAsync(StudioBuildManifest release, StudioBuildPackage package, CancellationToken cancellationToken) =>
            Task.FromResult(new StudioDownloadGrant(release.Build, package.Rid, package.FileName, package.Size, package.Sha256, "https://storage.googleapis.com/bucket/Studio.zip?signature=test", DateTimeOffset.UtcNow.AddMinutes(5)));
    }
}
