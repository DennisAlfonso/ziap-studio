using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class ProjectChangeMonitorTransientFilesTests
{
    [Fact]
    public async Task LockedFileDoesNotCrashAdvisoryFlushAndIsMarkedExternal()
    {
        using var workspace = new TestWorkspace(); var path = workspace.WriteFile("data/FHD_PrismaticConverter.json", "{}");
        using var monitor = new ProjectChangeMonitor(new FileSystemService(), new SelfWriteRegistry(), startWatching: false);
        monitor.OpenProject(workspace.RootPath); var changes = new List<ProjectChangeNotification>(); monitor.Changed += (_, change) => changes.Add(change);
        monitor.Queue(ProjectChangeKind.Changed, path);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await monitor.FlushAsync();
        var notification = Assert.Single(changes); Assert.Null(notification.ContentHash); Assert.Equal(ProjectChangeOrigin.ExternalWrite, notification.Origin);
    }
    [Fact]
    public async Task PlaytestProfilesAreIgnoredWhileRealCatalogRemainsTracked()
    {
        using var workspace = new TestWorkspace(); var temporary = workspace.WriteFile(".tmp/prismatic-profile/Network State.TMP", "{}");
        var catalog = workspace.WriteFile("data/FHD_PrismaticConverter.json", "{}");
        using var monitor = new ProjectChangeMonitor(new FileSystemService(), new SelfWriteRegistry(), startWatching: false);
        monitor.OpenProject(workspace.RootPath); var changes = new List<ProjectChangeNotification>(); monitor.Changed += (_, change) => changes.Add(change);
        monitor.Queue(ProjectChangeKind.Created, temporary); monitor.Queue(ProjectChangeKind.Changed, catalog); await monitor.FlushAsync();
        Assert.Equal(catalog, Assert.Single(changes).Change.Path);
    }
}
