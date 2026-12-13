using ZiapStudio.Core.Git;
using ZiapStudio.Services.Authentication;
using ZiapStudio.Services.Git;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class GitPanelModelTests
{
    private static readonly GitIdentity Dev = new("Dev", "dev@zenkaiverse.test");

    [Fact]
    public async Task Refresh_LoadsStatusAndSelectsChangesExceptConflicts()
    {
        var model = Create(out _, out _, changes:
        [
            new GitFileChange("data/Map001.json", GitChangeKind.Modified, false),
            new GitFileChange("data/Items.json", GitChangeKind.Conflicted, false),
        ]);

        await model.RefreshAsync();

        Assert.True(model.IsRepository);
        Assert.Equal("Branch: feature", model.BranchLabel);
        Assert.True(model.Changes.Single(c => c.Path == "data/Map001.json").CanStage);
        Assert.False(model.Changes.Single(c => c.Path == "data/Items.json").CanStage);
        Assert.False(model.CanPull); // conflitti aperti
    }

    [Fact]
    public async Task Commit_RequiresMessage_ThenCommitsEverythingWhenNothingIsStaged()
    {
        var model = Create(out _, out var sync, changes: [new GitFileChange("a.json", GitChangeKind.Modified, false)]);
        await model.RefreshAsync();
        Assert.False(model.CanCommit);

        model.CommitMessage = "Fix a";
        Assert.True(model.CanCommit);
        await model.CommitAsync();

        Assert.Null(sync.CommittedPaths);
        Assert.Equal("Fix a", sync.CommittedMessage);
        Assert.Equal(string.Empty, model.CommitMessage);
        Assert.False(model.HasError);
    }

    [Fact]
    public async Task Pull_IsBlockedWhileRpgMakerRuns_WithoutTouchingTheRemote()
    {
        var model = Create(out _, out var sync, rpgMakerRunning: true);
        await model.RefreshAsync();

        await model.PullAsync();

        Assert.True(model.HasError);
        Assert.Contains("RPG Maker", model.ErrorMessage);
        Assert.Equal(0, sync.PullCalls);
    }

    [Fact]
    public async Task Sync_PullsThenPushesOwnCommits()
    {
        var model = Create(out _, out var sync, ahead: 1);
        await model.RefreshAsync();
        Assert.True(model.CanSync);

        await model.SyncAsync();

        Assert.Equal(1, sync.PullCalls);
        Assert.Equal(1, sync.PushCalls);
        Assert.Contains("Sincronizzato", model.StatusMessage);
    }

    [Fact]
    public async Task Sync_StopsBeforePushWhenPullFails()
    {
        var model = Create(out _, out var sync, ahead: 1, rpgMakerRunning: true);
        await model.RefreshAsync();

        await model.SyncAsync();

        Assert.True(model.HasError);
        Assert.Equal(0, sync.PushCalls);
    }

    [Fact]
    public async Task Push_SurfacesPermissionErrorsAsMessage()
    {
        var model = Create(out _, out var sync, ahead: 2);
        sync.PushError = new GitAccessDeniedException("Permessi Git insufficienti.");
        await model.RefreshAsync();
        Assert.True(model.CanPush);

        await model.PushAsync();

        Assert.Equal("Permessi Git insufficienti.", model.ErrorMessage);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task Commit_WithoutIdentity_AsksToSignIn()
    {
        var model = Create(out _, out var sync, identity: null,
            changes: [new GitFileChange("a.json", GitChangeKind.Modified, false)]);
        await model.RefreshAsync();
        model.CommitMessage = "x";

        await model.CommitAsync();

        Assert.Contains("Accedi", model.ErrorMessage);
        Assert.Null(sync.CommittedMessage);
    }

    [Fact]
    public void Identity_FallsBackToNoReplyEmail()
    {
        var identity = GitPanelFactory.ToIdentity(new AuthenticationAccount("uid1", " Nick ", null));
        Assert.Equal("Nick", identity!.Name);
        Assert.Equal("uid1@users.noreply.zenkaiverse.net", identity.Email);
        Assert.Null(GitPanelFactory.ToIdentity(null));
    }

    private static GitPanelModel Create(
        out FakeRepository repository,
        out FakeSync sync,
        IReadOnlyList<GitFileChange>? changes = null,
        bool rpgMakerRunning = false,
        int ahead = 0)
    {
        repository = new FakeRepository(changes ?? [], ahead);
        sync = new FakeSync();
        return new GitPanelModel(
            repository,
            sync,
            new FakeRpg(rpgMakerRunning),
            () => Dev,
            "C:/project");
    }

    // Overload per il caso "nessuna identità": il parametro opzionale non distingue null da assente.
    private static GitPanelModel Create(
        out FakeRepository repository,
        out FakeSync sync,
        GitIdentity? identity,
        IReadOnlyList<GitFileChange> changes)
    {
        repository = new FakeRepository(changes, 0);
        sync = new FakeSync();
        return new GitPanelModel(repository, sync, new FakeRpg(false), () => identity, "C:/project");
    }

    private sealed class FakeRpg(bool running) : IRpgMakerProcessProvider
    {
        public bool IsRpgMakerRunning() => running;
    }

    private sealed class FakeRepository(IReadOnlyList<GitFileChange> changes, int ahead) : IGitRepositoryService
    {
        public GitRepositoryStatus GetStatus(string projectRoot) =>
            new(true, "feature", "abc1234", "https://github.com/o/r.git", ahead, 0, changes);

        public IReadOnlyList<GitCommitSummary> GetHistory(string projectRoot, int maxCount = 50) =>
            [new GitCommitSummary("abc1234def", "Initial", "Dev", DateTimeOffset.UtcNow)];

        public IReadOnlyList<GitCommitSummary> GetIncomingHistory(string projectRoot, int maxCount = 50) => [];

        public IReadOnlyList<GitGraphCommit> GetGraph(string projectRoot, int maxCount = 200) => [];

        public GitFileVersions GetFileVersions(string projectRoot, GitFileChange change) => new(null, null);
    }

    private sealed class FakeSync : IGitSyncService
    {
        public string? CommittedMessage { get; private set; }
        public IReadOnlyList<string>? CommittedPaths { get; private set; }
        public int PullCalls { get; private set; }
        public int PushCalls { get; private set; }
        public Exception? PushError { get; set; }

        public string Commit(string projectRoot, string message, GitIdentity identity, IReadOnlyList<string>? paths = null)
        {
            CommittedMessage = message;
            CommittedPaths = paths;
            return "1234567890abcdef";
        }

        public Task<string> CloneAsync(string repository, string parentDirectory, IProgress<GitTransferProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Path.Combine(parentDirectory, "clone"));

        public Task<IReadOnlyList<string>> FetchAsync(string projectRoot, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public void Stage(string projectRoot, IReadOnlyList<string> paths) { }
        public void Unstage(string projectRoot, IReadOnlyList<string> paths) { }
        public void Discard(string projectRoot, IReadOnlyList<string> paths, Action<string> removeUntracked) { }
        public void Ignore(string projectRoot, string path) { }
        public string CommitStaged(string projectRoot, string message, GitIdentity identity) => "1234567890abcdef";

        public Task<string> AmendAsync(string projectRoot, string expectedHeadSha, string? message, GitIdentity identity,
            bool includeAll, CancellationToken cancellationToken = default) => Task.FromResult("1234567890abcdef");

        public Task<GitPullOutcome> PullAsync(string projectRoot, GitIdentity identity, CancellationToken cancellationToken = default)
        {
            PullCalls++;
            return Task.FromResult(GitPullOutcome.UpToDate);
        }

        public Task PushAsync(string projectRoot, CancellationToken cancellationToken = default)
        {
            PushCalls++;
            return PushError is null ? Task.CompletedTask : Task.FromException(PushError);
        }

        public Task<GitPullOutcome> PullFastForwardAsync(string projectRoot, GitIdentity identity, CancellationToken cancellationToken = default) =>
            PullAsync(projectRoot, identity, cancellationToken);

        public Task<GitPullOutcome> MergeAsync(string projectRoot, GitIdentity identity, CancellationToken cancellationToken = default) =>
            Task.FromResult(GitPullOutcome.UpToDate);

        public Task<string> UndoLastCommitAsync(string projectRoot, string expectedHeadSha, CancellationToken cancellationToken = default) =>
            Task.FromResult("Initial");

        public Task<GitRemoteResetPreview> PreviewRemoteResetAsync(string projectRoot, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<GitRemoteResetResult> ResetToRemoteAsync(string projectRoot, GitRemoteResetPreview preview, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
