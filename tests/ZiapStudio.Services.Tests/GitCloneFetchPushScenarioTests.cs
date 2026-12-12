using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>Primo download, controllo novità e invio, su repository locali veri.</summary>
public sealed class GitCloneFetchPushScenarioTests : IDisposable
{
    private readonly GitLab _lab = new(("data/Items.json", "[1]\n"), ("img/pic.png", "PNGDATA"), ("nome con spazi/è.txt", "ciao\n"));

    public void Dispose() => _lab.Dispose();

    // ---------------- CLONE ----------------

    [Fact]
    public async Task Clone_CreatesSubfolder_WithAllFiles_TrackingAndNoCredentialsInConfig()
    {
        var parent = Path.Combine(_lab.Root, "parent");
        Directory.CreateDirectory(parent);

        var path = await _lab.Sync.CloneAsync("local/proj", parent);

        Assert.Equal(Path.Combine(parent, "proj"), path);
        Assert.Equal(new[] { "data/Items.json", "img/pic.png", "nome con spazi/è.txt" }, GitLab.Files(path));
        using var repo = new Repository(path);
        Assert.True(repo.Head.IsTracking);
        Assert.DoesNotContain("test-token", File.ReadAllText(Path.Combine(path, ".git", "config")));
        Assert.Equal(("local/proj", GitAccessLevel.Read), Assert.Single(_lab.Broker.Requests));
        Assert.True(GitLab.IsClean(path));
    }

    [Fact]
    public async Task Clone_ReportsDownloadAndCheckoutProgress_EndingComplete()
    {
        var parent = Path.Combine(_lab.Root, "p");
        Directory.CreateDirectory(parent);
        var reports = new List<GitTransferProgress>();

        await _lab.Sync.CloneAsync("local/proj", parent, new SyncProgress(reports));

        Assert.Contains(reports, r => r.Phase == GitTransferPhase.CheckingOut);
        var last = reports.Last(r => r.Phase == GitTransferPhase.CheckingOut);
        Assert.Equal(last.TotalFiles, last.CompletedFiles);
    }

    [Fact]
    public async Task Clone_AlreadyCancelled_LeavesNothingBehind()
    {
        var parent = Path.Combine(_lab.Root, "p");
        Directory.CreateDirectory(parent);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _lab.Sync.CloneAsync("local/proj", parent, null, cts.Token));

        Assert.False(Directory.Exists(Path.Combine(parent, "proj")));
    }

    [Fact]
    public async Task Clone_CancelledIntoPreExistingEmptyFolder_KeepsTheEmptyFolder()
    {
        var parent = Path.Combine(_lab.Root, "p");
        Directory.CreateDirectory(Path.Combine(parent, "proj"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _lab.Sync.CloneAsync("local/proj", parent, null, cts.Token));

        Assert.True(Directory.Exists(Path.Combine(parent, "proj")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(parent, "proj")));
    }

    [Fact]
    public async Task Clone_IntoEmptyExistingFolder_Works()
    {
        var parent = Path.Combine(_lab.Root, "p");
        Directory.CreateDirectory(Path.Combine(parent, "proj"));
        var path = await _lab.Sync.CloneAsync("local/proj", parent);
        Assert.True(GitLab.Exists(path, "data/Items.json"));
    }

    [Fact]
    public async Task Clone_IntoNonEmptyFolder_IsRefusedAndTouchesNothing()
    {
        var target = Path.Combine(_lab.Root, "p", "proj");
        GitLab.WriteFile(target, "mio.txt", "importante");

        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.CloneAsync("local/proj", Path.Combine(_lab.Root, "p")));

        Assert.Equal("importante", File.ReadAllText(Path.Combine(target, "mio.txt")));
        Assert.Empty(_lab.Broker.Requests);
    }

    [Fact]
    public async Task Clone_WhenBrokerDenies_ThrowsAccessDeniedAndLeavesNoFiles()
    {
        _lab.Broker.Handler = (_, _) => throw new GitAccessDeniedException("Permessi Git insufficienti.");
        var parent = Path.Combine(_lab.Root, "p");
        Directory.CreateDirectory(parent);

        await Assert.ThrowsAsync<GitAccessDeniedException>(() => _lab.Sync.CloneAsync("local/proj", parent));

        var target = Path.Combine(parent, "proj");
        Assert.True(!Directory.Exists(target) || !Directory.EnumerateFileSystemEntries(target).Any());
    }

    [Fact]
    public async Task Clone_WhenRemoteIsBroken_ReportsFriendlyErrorAndCleansUp()
    {
        var lab = new GitLab();
        try
        {
            var broken = new LibGit2GitSyncService(
                lab.Broker,
                new GitRemoteResolver(_ => null, _ => Path.Combine(lab.Root, "non-esiste.git")));
            var parent = Path.Combine(lab.Root, "p");
            Directory.CreateDirectory(parent);

            var error = await Assert.ThrowsAsync<GitOperationException>(() => broken.CloneAsync("local/proj", parent));

            Assert.Contains("Download non riuscito", error.Message);
            Assert.False(Directory.Exists(Path.Combine(parent, "proj")));
        }
        finally
        {
            lab.Dispose();
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("solo")]
    [InlineData("../x/y")]
    [InlineData("a/b/c")]
    [InlineData(".git/x")]
    [InlineData("a/.b")]
    public async Task Clone_InvalidNames_AreRejectedBeforeAnyNetworkOrDiskAccess(string name)
    {
        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.CloneAsync(name, _lab.Root));
        Assert.Empty(_lab.Broker.Requests);
    }

    [Fact]
    public async Task Clone_MissingParent_IsRejected()
    {
        await Assert.ThrowsAsync<GitOperationException>(
            () => _lab.Sync.CloneAsync("local/proj", Path.Combine(_lab.Root, "non-esiste")));
    }

    // ---------------- FETCH ----------------

    [Fact]
    public async Task Fetch_UpdatesBehindCount_WithoutTouchingWorkingTreeOrHead()
    {
        var a = _lab.Clone("a");
        var b = _lab.Clone("b");
        _lab.Commit(a, "A", ("data/Items.json", "[1,2]\n"));
        _lab.Push(a);
        var headBefore = GitLab.Head(b);

        await _lab.Sync.FetchAsync(b);

        Assert.Equal(headBefore, GitLab.Head(b));
        Assert.Equal("[1]", GitLab.Read(b, "data/Items.json").Trim());
        var status = new LibGit2GitRepositoryService().GetStatus(b);
        Assert.Equal(1, status.BehindBy);
        Assert.Equal(("local/proj", GitAccessLevel.Read), Assert.Single(_lab.Broker.Requests));
    }

    [Fact]
    public async Task Fetch_WhenBrokerDenies_ChangesNothing()
    {
        var b = _lab.Clone("b");
        _lab.Broker.Handler = (_, _) => throw new GitAccessDeniedException("no");
        await Assert.ThrowsAsync<GitAccessDeniedException>(() => _lab.Sync.FetchAsync(b));
    }

    [Fact]
    public async Task Fetch_WithoutOriginRemote_ExplainsTheProblem()
    {
        var lonely = Path.Combine(_lab.Root, "lonely");
        Directory.CreateDirectory(lonely);
        Repository.Init(lonely);

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.FetchAsync(lonely));

        Assert.Contains("origin", error.Message);
    }

    [Fact]
    public async Task Fetch_OutsideAnyRepository_IsAFriendlyError()
    {
        var plain = Path.Combine(_lab.Root, "plain");
        Directory.CreateDirectory(plain);
        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.FetchAsync(plain));
    }

    [Fact]
    public async Task Fetch_WorksFromASubfolderOfTheProject()
    {
        var a = _lab.Clone("a");
        await _lab.Sync.FetchAsync(Path.Combine(a, "data"));
        Assert.Single(_lab.Broker.Requests);
    }

    [Fact]
    public async Task Fetch_TwoConsecutiveTimes_IsHarmless()
    {
        var b = _lab.Clone("b");
        await _lab.Sync.FetchAsync(b);
        await _lab.Sync.FetchAsync(b);
        Assert.True(GitLab.IsClean(b));
    }

    // ---------------- PUSH ----------------

    [Fact]
    public async Task Push_SendsLocalCommitToOrigin_WithWriteGrant()
    {
        var a = _lab.Clone("a");
        var sha = _lab.Commit(a, "A", ("data/Items.json", "[1,2]\n"));

        await _lab.Sync.PushAsync(a);

        Assert.Equal(sha, _lab.OriginHead());
        Assert.Equal(("local/proj", GitAccessLevel.Write), _lab.Broker.Requests[0]);
    }

    [Fact]
    public async Task Push_WithNothingToSend_IsANoOp()
    {
        var a = _lab.Clone("a");
        var before = _lab.OriginHead();
        await _lab.Sync.PushAsync(a);
        Assert.Equal(before, _lab.OriginHead());
    }

    [Fact]
    public async Task Push_WhenRemoteHasNewCommits_IsRefusedAndOriginIsUntouched()
    {
        var a = _lab.Clone("a");
        var b = _lab.Clone("b");
        var aSha = _lab.Commit(a, "A", ("data/Items.json", "[1,2]\n"));
        _lab.Push(a);
        _lab.Commit(b, "B", ("README.md", "b\n"));

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.PushAsync(b));

        Assert.Contains("remoto ha commit", error.Message);
        Assert.Equal(aSha, _lab.OriginHead());
    }

    [Fact]
    public async Task Push_WhenBrokerDeniesWrite_OriginIsUntouched()
    {
        var a = _lab.Clone("a");
        var before = _lab.OriginHead();
        _lab.Commit(a, "A", ("README.md", "x\n"));
        _lab.Broker.Handler = (_, level) => level == GitAccessLevel.Write
            ? throw new GitAccessDeniedException("sola lettura")
            : Task.FromResult(new GitAccessGrant("t", DateTimeOffset.UtcNow.AddHours(1), "local/proj", level));

        await Assert.ThrowsAsync<GitAccessDeniedException>(() => _lab.Sync.PushAsync(a));

        Assert.Equal(before, _lab.OriginHead());
    }

    [Fact]
    public async Task Push_BranchWithoutUpstream_ExplainsTheProblem()
    {
        var a = _lab.Clone("a");
        using (var repo = new Repository(a))
        {
            Commands.Checkout(repo, repo.CreateBranch("feature"));
        }

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.PushAsync(a));

        Assert.Contains("non traccia", error.Message);
    }

    [Fact]
    public async Task Push_DetachedHead_IsRefused()
    {
        var a = _lab.Clone("a");
        using (var repo = new Repository(a))
        {
            Commands.Checkout(repo, repo.Head.Tip);
        }

        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.PushAsync(a));
    }

    [Fact]
    public async Task Push_ManySmallCommitsInARow_AllArrive()
    {
        var a = _lab.Clone("a");
        string last = "";
        for (var i = 0; i < 12; i++)
        {
            last = _lab.Commit(a, "c" + i, ($"file{i}.txt", "x" + i));
        }

        await _lab.Sync.PushAsync(a);

        Assert.Equal(last, _lab.OriginHead());
    }

    [Fact]
    public async Task PushThenPull_RoundTripBetweenTwoPeople()
    {
        var a = _lab.Clone("a");
        var b = _lab.Clone("b");
        _lab.Commit(a, "A", ("data/Items.json", "[1,2]\n"));
        await _lab.Sync.PushAsync(a);

        var outcome = await _lab.Sync.PullAsync(b, GitLab.Dev);

        Assert.Equal(GitPullOutcome.FastForwarded, outcome);
        Assert.Equal("[1,2]", GitLab.Read(b, "data/Items.json").Trim());
        Assert.Equal(GitLab.Head(a), GitLab.Head(b));
    }

    private sealed class SyncProgress(List<GitTransferProgress> sink) : IProgress<GitTransferProgress>
    {
        public void Report(GitTransferProgress value) => sink.Add(value);
    }
}
