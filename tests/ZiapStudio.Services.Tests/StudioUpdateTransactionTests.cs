using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZiapStudio.Services.Updates;

namespace ZiapStudio.Services.Tests;

public sealed class StudioUpdateTransactionTests
{
    private static readonly RSA SigningKey = RSA.Create(3072);
    private static readonly StudioReleaseTrust Trust = new(new Dictionary<string, string> { ["test"] = SigningKey.ExportSubjectPublicKeyInfoPem() });

    [Fact]
    public void SignatureBindsExactBytesAndSelectedRelease()
    {
        using var fixture = new Fixture();
        Assert.Equal(12, Trust.Verify(fixture.Job.Release, fixture.Manifest).Build);
        var tampered = fixture.Job.Release with { ManifestBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("{}")) };
        Assert.Throws<StudioUpdateException>(() => Trust.Verify(tampered));
        Assert.Throws<StudioUpdateException>(() => Trust.Verify(fixture.Job.Release, fixture.Manifest with { Build = 13 }));
        Assert.Throws<StudioUpdateException>(() => new StudioReleaseTrust(new Dictionary<string, string>()).Verify(fixture.Job.Release));
        Assert.Throws<StudioUpdateException>(() => Trust.Verify(fixture.Job.Release with {
            Signature = fixture.Job.Release.Signature with { Signature = Convert.ToBase64String(new byte[384]) } }));
    }

    [Fact]
    public async Task InstallsEntirePackageInPlacePreservesUnknownFilesAndRemovesObsoleteManagedFiles()
    {
        using var fixture = new Fixture();
        await fixture.Prepare();
        fixture.Transaction.Apply(fixture.Job);
        Assert.Equal("new exe", fixture.Read("ZiapStudio.exe"));
        Assert.Equal("new dll", fixture.Read("ZiapStudio.dll"));
        Assert.Equal("new resource", fixture.Read("Assets/editor.js"));
        Assert.Equal("personal project", fixture.Read("Projects/keep.json"));
        Assert.False(File.Exists(fixture.PathFor("obsolete.dll")));
        Assert.False(Directory.Exists(fixture.PathFor("Studio-0.6.0")));
        Assert.Equal("AwaitingStartup", StudioUpdateTransaction.ReadJournal(fixture.Job)!.Phase);
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(fixture.JobRoot, "backup", "ZiapStudio.exe")));
        StudioUpdateTransaction.Complete(fixture.Job);
        fixture.Transaction.Rollback(fixture.Job, "must not roll back a confirmed update");
        Assert.Equal("new exe", fixture.Read("ZiapStudio.exe"));
        Assert.Equal("Complete", StudioUpdateTransaction.ReadJournal(fixture.Job)!.Phase);
    }

    [Fact]
    public async Task FailureAfterPartialReplacementRestoresEveryOriginalAndRemovesNewFiles()
    {
        using var fixture = new Fixture();
        await fixture.Prepare();
        var replacements = 0;
        Assert.Throws<IOException>(() => fixture.Transaction.Apply(fixture.Job, _ => { if (++replacements == 4) throw new IOException("simulated full disk"); }));
        fixture.AssertOriginal();
        Assert.False(File.Exists(fixture.PathFor("Assets/editor.js")));
        Assert.Equal("RolledBack", StudioUpdateTransaction.ReadJournal(fixture.Job)!.Phase);
        Assert.Contains("simulated full disk", StudioUpdateTransaction.ReadJournal(fixture.Job)!.Error);
    }

    [Fact]
    public async Task PersistedJournalCanRecoverAfterProcessInterruptionAndRollbackIsRepeatable()
    {
        using var fixture = new Fixture();
        await fixture.Prepare();
        fixture.Transaction.Apply(fixture.Job);
        var fromDisk = StudioUpdateTransaction.ReadJob(Path.Combine(fixture.JobRoot, "job.json"));
        new StudioUpdateTransaction(Trust).Rollback(fromDisk, "interrupted startup");
        fixture.AssertOriginal();
        new StudioUpdateTransaction(Trust).Rollback(fromDisk, "again");
        fixture.AssertOriginal();
    }

    [Fact]
    public async Task LockedOriginalPreventsAnyApplicationFileFromBeingChanged()
    {
        using var fixture = new Fixture();
        await fixture.Prepare();
        using var locked = new FileStream(fixture.PathFor("ZiapStudio.dll"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Throws<IOException>(() => fixture.Transaction.Apply(fixture.Job));
        Assert.Equal("old exe", fixture.Read("ZiapStudio.exe"));
        Assert.Equal("old obsolete", fixture.Read("obsolete.dll"));
        Assert.Equal("BackingUp", StudioUpdateTransaction.ReadJournal(fixture.Job)!.Phase);
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("Studio-0.6.0/../escape.txt")]
    [InlineData("C:/escape.txt")]
    [InlineData("Studio-0.6.0/NUL.txt")]
    [InlineData("Studio-0.6.0/file.txt:stream")]
    [InlineData("Studio-0.6.0/.ziap-update/job.json")]
    [InlineData("Studio-0.6.0/ziapstudio.EXE")]
    public async Task UnsafeOrDuplicateArchiveEntriesAreRejectedBeforeShutdown(string extraEntry)
    {
        using var fixture = new Fixture(extraEntry);
        await Assert.ThrowsAsync<StudioUpdateException>(fixture.Prepare);
        fixture.AssertOriginal();
        Assert.Null(StudioUpdateTransaction.ReadJournal(fixture.Job));
    }

    [Fact]
    public async Task CachedZipAndPreparedFilesAreRecheckedBeforeInstallation()
    {
        using var fixture = new Fixture();
        await fixture.Prepare();
        File.WriteAllText(Path.Combine(fixture.JobRoot, "stage", "ZiapStudio.dll"), "tampered");
        Assert.Throws<StudioUpdateException>(() => fixture.Transaction.Apply(fixture.Job));
        fixture.AssertOriginal();
        Assert.Null(StudioUpdateTransaction.ReadJournal(fixture.Job));
        using var other = new Fixture();
        File.AppendAllText(Path.Combine(other.JobRoot, "package.zip"), "tampered");
        await Assert.ThrowsAsync<StudioUpdateException>(other.Prepare);
        other.AssertOriginal();
    }

    [Fact]
    public async Task CancellationAndUnsupportedUpdaterLeaveInstallationUntouched()
    {
        using var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Transaction.PrepareAsync(fixture.Job, cancellation.Token));
        fixture.AssertOriginal();
        using var future = new Fixture(minimumUpdater: "99.0.0");
        await Assert.ThrowsAsync<StudioUpdateException>(future.Prepare);
        future.AssertOriginal();
    }

    [Fact]
    public async Task LegacyPackageWithoutRestartProtocolIsRejectedBeforeClosingStudio()
    {
        using var fixture = new Fixture(includeCapabilities: false);
        await Assert.ThrowsAsync<StudioUpdateException>(fixture.Prepare);
        fixture.AssertOriginal();
    }

    [Fact]
    public async Task LocalInventoryCannotDeleteAnythingOutsideInstallation()
    {
        using var fixture = new Fixture();
        await fixture.Prepare();
        StudioUpdateFiles.WriteJson(fixture.PathFor(StudioUpdateFiles.InventoryName), new StudioInstalledFiles(1, ["../personal.json"]), StudioUpdateJsonContext.Default.StudioInstalledFiles);
        Assert.Throws<StudioUpdateException>(() => fixture.Transaction.Apply(fixture.Job));
        Assert.Equal("old exe", fixture.Read("ZiapStudio.exe"));
    }

    [Fact]
    public async Task ApplicationLeasesBlockReplacementUntilEveryInstanceHasExited()
    {
        using var fixture = new Fixture();
        using (var first = StudioUpdateFiles.OpenApplicationLease(fixture.Install))
        using (var second = StudioUpdateFiles.OpenApplicationLease(fixture.Install))
            await Assert.ThrowsAsync<IOException>(() => StudioUpdateFiles.OpenUpdateLeaseAsync(fixture.Install, TimeSpan.FromMilliseconds(50), default));
        using var updater = await StudioUpdateFiles.OpenUpdateLeaseAsync(fixture.Install, TimeSpan.FromSeconds(1), default);
        Assert.Throws<IOException>(() => StudioUpdateFiles.OpenApplicationLease(fixture.Install));
    }

    [Fact]
    public async Task JunctionInDestinationIsRejected()
    {
        using var fixture = new Fixture();
        var outside = Path.Combine(fixture.Root, "outside"); Directory.CreateDirectory(outside);
        Directory.CreateSymbolicLink(fixture.PathFor("Assets"), outside);
        await Assert.ThrowsAsync<StudioUpdateException>(fixture.Prepare);
        Assert.Empty(Directory.GetFiles(outside));
        Directory.Delete(fixture.PathFor("Assets"));
    }

    [Fact]
    public async Task PackageWithoutRootAndInstallationWithoutInventoryAreSupported()
    {
        using var fixture = new Fixture(root: "");
        File.Delete(fixture.PathFor(StudioUpdateFiles.InventoryName));
        await fixture.Prepare(); fixture.Transaction.Apply(fixture.Job);
        Assert.Equal("new exe", fixture.Read("ZiapStudio.exe"));
        Assert.Equal("old obsolete", fixture.Read("obsolete.dll"));
        Assert.Equal("personal project", fixture.Read("Projects/keep.json"));
    }

    [Fact]
    public async Task CleanupDiscardsTemporaryPayloadsButKeepsTheLatestBackupAndPersonalFiles()
    {
        using var fixture = new Fixture();
        await fixture.Prepare(); fixture.Transaction.Apply(fixture.Job); StudioUpdateTransaction.Complete(fixture.Job);
        StudioUpdateCleanup.Collect(fixture.Install);
        Assert.False(File.Exists(Path.Combine(fixture.JobRoot, "package.zip")));
        Assert.False(Directory.Exists(Path.Combine(fixture.JobRoot, "stage")));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(fixture.JobRoot, "backup", "ZiapStudio.exe")));
        Assert.Equal("new exe", fixture.Read("ZiapStudio.exe"));
        Assert.Equal("personal project", fixture.Read("Projects/keep.json"));
        Assert.Equal("Complete", StudioUpdateTransaction.ReadJournal(fixture.Job)!.Phase);
    }

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "ziap-updater-tests", Guid.NewGuid().ToString("N"));
        public string Install => Path.Combine(Root, "Studio with spaces");
        public StudioUpdateJob Job { get; }
        public StudioBuildManifest Manifest { get; }
        public StudioUpdateTransaction Transaction { get; } = new(Trust);
        public string JobRoot => StudioUpdateTransaction.JobDirectory(Job);
        private readonly string _originalInventory;

        public Fixture(string? extraEntry = null, bool includeCapabilities = true, string minimumUpdater = "1.0.0", string root = "Studio-0.6.0")
        {
            Directory.CreateDirectory(Install);
            Write("ZiapStudio.exe", "old exe"); Write("ZiapStudio.dll", "old dll"); Write("obsolete.dll", "old obsolete"); Write("Projects/keep.json", "personal project");
            StudioUpdateFiles.WriteJson(PathFor(StudioUpdateFiles.InventoryName), new StudioInstalledFiles(1,
                ["ZiapStudio.exe", "ZiapStudio.dll", "obsolete.dll", StudioUpdateFiles.InventoryName]), StudioUpdateJsonContext.Default.StudioInstalledFiles);
            _originalInventory = Read(StudioUpdateFiles.InventoryName);
            var id = Guid.NewGuid().ToString("N");
            var jobRoot = Path.Combine(Install, StudioUpdateFiles.StateDirectoryName, id); Directory.CreateDirectory(jobRoot);
            var zip = Path.Combine(jobRoot, "package.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                var prefix = root.Length > 0 ? root + "\\" : "";
                Add(archive, prefix + "ZiapStudio.exe", "new exe"); Add(archive, prefix + "ZiapStudio.dll", "new dll");
                Add(archive, prefix + "ZiapStudio.deps.json", "{}"); Add(archive, prefix + "Assets\\editor.js", "new resource");
                Add(archive, prefix + "Updater\\ZiapStudio.Updater.exe", "new helper");
                if (includeCapabilities) Add(archive, prefix + StudioUpdateFiles.CapabilitiesName, "{\"protocolVersion\":1}");
                if (extraEntry is not null) Add(archive, extraEntry, "bad");
            }
            Manifest = new StudioBuildManifest { SchemaVersion = 1, AppId = "ziap-studio", Channel = "stable", Version = "0.6.0", Build = 12,
                PublishedAt = DateTimeOffset.UtcNow, ReleaseNotes = "Update", MinimumWindowsBuild = 19041, MinimumUpdaterVersion = minimumUpdater,
                Packages = [new StudioBuildPackage { Rid = "win-x64", Format = "zip", FileName = "Studio.zip", Size = new FileInfo(zip).Length,
                    Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip))).ToLowerInvariant(), ArchiveRoot = root }] };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(Manifest, StudioUpdateJsonContext.Default.StudioBuildManifest);
            byte[] signature; lock (SigningKey) signature = SigningKey.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            var envelope = new StudioSignedManifest(Convert.ToBase64String(bytes), new(1, "RSA-PSS-SHA256", "test",
                Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), Convert.ToBase64String(signature)));
            Job = new StudioUpdateJob(1, id, Install, Environment.ProcessId, DateTime.UtcNow.Ticks, new string('a', 64), "win-x64", envelope);
            StudioUpdateFiles.WriteJson(Path.Combine(jobRoot, "job.json"), Job, StudioUpdateJsonContext.Default.StudioUpdateJob);
        }

        public Task Prepare() => Transaction.PrepareAsync(Job, default);
        public string PathFor(string relative) => Path.Combine(Install, relative.Replace('/', Path.DirectorySeparatorChar));
        public string Read(string relative) => File.ReadAllText(PathFor(relative));
        private void Write(string relative, string value) { Directory.CreateDirectory(Path.GetDirectoryName(PathFor(relative))!); File.WriteAllText(PathFor(relative), value); }
        public void AssertOriginal()
        {
            Assert.Equal("old exe", Read("ZiapStudio.exe")); Assert.Equal("old dll", Read("ZiapStudio.dll"));
            Assert.Equal("old obsolete", Read("obsolete.dll")); Assert.Equal("personal project", Read("Projects/keep.json"));
            Assert.Equal(_originalInventory, Read(StudioUpdateFiles.InventoryName));
        }
        private static void Add(ZipArchive zip, string name, string content) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(content); }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); }
    }
}
