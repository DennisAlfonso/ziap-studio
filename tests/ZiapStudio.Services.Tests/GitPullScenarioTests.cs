using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>
/// Aggiornamento dal remoto: ogni combinazione realistica di lavoro di due persone. In ogni caso conta quello che
/// NON deve succedere: perdere file, lasciare marcatori di conflitto, lasciare il progetto a metà.
/// </summary>
public sealed class GitPullScenarioTests : IDisposable
{
    private const string Lines = "uno\ndue\ntre\nquattro\ncinque\nsei\nsette\notto\nnove\ndieci\n";

    private readonly GitLab _lab = new(
        ("a.txt", Lines), ("b.txt", "b\n"), ("c.txt", "c\n"), ("data/Items.json", "[1]\n"), ("bin.dat", "BIN\0DATA"));

    private readonly string _a;
    private readonly string _b;

    public GitPullScenarioTests()
    {
        _a = _lab.Clone("a");
        _b = _lab.Clone("b");
    }

    public void Dispose() => _lab.Dispose();

    private Task<GitPullOutcome> PullB() => _lab.Sync.PullAsync(_b, GitLab.Dev);

    private void AssertSafeAfterFailure(string headBefore)
    {
        Assert.Equal(headBefore, GitLab.Head(_b));
        Assert.False(GitLab.HasConflictMarkers(_b));
        Assert.True(GitLab.IsClean(_b));
        Assert.False(File.Exists(Path.Combine(_b, ".git", "index.lock")));
        using var repo = new Repository(_b);
        Assert.False(RepositoryOperationInProgress(repo));
    }

    private static bool RepositoryOperationInProgress(Repository repo) =>
        File.Exists(Path.Combine(repo.Info.Path, "MERGE_HEAD"));

    // ---- niente da fare / fast-forward ----

    [Fact]
    public async Task UpToDate_WhenNothingNew()
    {
        Assert.Equal(GitPullOutcome.UpToDate, await PullB());
        Assert.Equal(GitPullOutcome.UpToDate, await PullB()); // idempotente
    }

    [Fact]
    public async Task UpToDate_WhenOnlyIHaveNewCommits()
    {
        var mine = _lab.Commit(_b, "B", ("b.txt", "b2\n"));
        Assert.Equal(GitPullOutcome.UpToDate, await PullB());
        Assert.Equal(mine, GitLab.Head(_b));
    }

    [Fact]
    public async Task FastForward_BringsNewFilesChangesAndDeletions()
    {
        _lab.Commit(_a, "A", ("b.txt", "b nuovo\n"), ("c.txt", null), ("nuovo/file.txt", "x"));
        _lab.Push(_a);

        Assert.Equal(GitPullOutcome.FastForwarded, await PullB());

        Assert.Equal("b nuovo", GitLab.Read(_b, "b.txt").Trim());
        Assert.False(GitLab.Exists(_b, "c.txt"));
        Assert.True(GitLab.Exists(_b, "nuovo/file.txt"));
        Assert.Equal(GitLab.Head(_a), GitLab.Head(_b));
    }

    [Fact]
    public async Task FastForward_ManyCommitsAtOnce()
    {
        for (var i = 0; i < 15; i++)
        {
            _lab.Commit(_a, "c" + i, ($"gen/f{i}.txt", i.ToString()));
        }

        _lab.Push(_a);
        await PullB();
        Assert.Equal(15, Directory.GetFiles(Path.Combine(_b, "gen")).Length);
    }

    [Fact]
    public async Task FastForward_KeepsUnrelatedLocalEditsAndUntrackedAndIgnoredFiles()
    {
        _lab.Commit(_a, "A", ("b.txt", "b da A\n"));
        _lab.Push(_a);
        GitLab.WriteFile(_b, "c.txt", "mia modifica non committata\n");
        GitLab.WriteFile(_b, "appunti.txt", "non tracciato\n");

        await PullB();

        Assert.Equal("b da A", GitLab.Read(_b, "b.txt").Trim());
        Assert.Equal("mia modifica non committata", GitLab.Read(_b, "c.txt").Trim());
        Assert.Equal("non tracciato", GitLab.Read(_b, "appunti.txt").Trim());
    }

    [Fact]
    public async Task FastForward_WithLocalEditOnTheSameFile_IsRefusedWithoutLosingTheEdit()
    {
        var head = GitLab.Head(_b);
        _lab.Commit(_a, "A", ("b.txt", "b da A\n"));
        _lab.Push(_a);
        GitLab.WriteFile(_b, "b.txt", "la mia versione\n");

        var error = await Assert.ThrowsAsync<GitOperationException>(PullB);

        Assert.Contains("non committate", error.Message);
        Assert.Equal("la mia versione", GitLab.Read(_b, "b.txt").Trim());
        Assert.Equal(head, GitLab.Head(_b));
    }

    // ---- unione senza conflitti ----

    [Fact]
    public async Task Merge_DifferentFiles_KeepsBothAndRecordsTwoParents()
    {
        _lab.Commit(_a, "A", ("b.txt", "b da A\n"));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("c.txt", "c da B\n"));

        Assert.Equal(GitPullOutcome.Merged, await PullB());

        Assert.Equal("b da A", GitLab.Read(_b, "b.txt").Trim());
        Assert.Equal("c da B", GitLab.Read(_b, "c.txt").Trim());
        using var repo = new Repository(_b);
        Assert.Equal(2, repo.Head.Tip.Parents.Count());
        Assert.Equal("Dev", repo.Head.Tip.Author.Name);
        Assert.True(GitLab.IsClean(_b));
        Assert.False(GitLab.HasConflictMarkers(_b));
    }

    [Fact]
    public async Task Merge_SameFileFarApartLines_CombinesBoth()
    {
        _lab.Commit(_a, "A", ("a.txt", Lines.Replace("uno", "UNO")));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("a.txt", Lines.Replace("dieci", "DIECI")));

        await PullB();

        var text = GitLab.Read(_b, "a.txt");
        Assert.Contains("UNO", text);
        Assert.Contains("DIECI", text);
    }

    [Fact]
    public async Task Merge_BothAddDifferentNewFiles_KeepsBoth()
    {
        _lab.Commit(_a, "A", ("nuovo_a.txt", "a"));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("nuovo_b.txt", "b"));

        await PullB();

        Assert.True(GitLab.Exists(_b, "nuovo_a.txt"));
        Assert.True(GitLab.Exists(_b, "nuovo_b.txt"));
    }

    [Fact]
    public async Task Merge_BothAddTheSameFileWithIdenticalContent_NoConflict()
    {
        _lab.Commit(_a, "A", ("uguale.txt", "stesso\n"));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("uguale.txt", "stesso\n"));

        await PullB();

        Assert.Equal("stesso", GitLab.Read(_b, "uguale.txt").Trim());
    }

    [Fact]
    public async Task Merge_BothDeleteTheSameFile_NoConflict()
    {
        _lab.Commit(_a, "A", ("c.txt", null));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("c.txt", null));

        await PullB();

        Assert.False(GitLab.Exists(_b, "c.txt"));
    }

    [Fact]
    public async Task Merge_OneDeletesAFile_OtherEditsADifferentOne_BothApplied()
    {
        _lab.Commit(_a, "A", ("c.txt", null));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("b.txt", "b2\n"));

        await PullB();

        Assert.False(GitLab.Exists(_b, "c.txt"));
        Assert.Equal("b2", GitLab.Read(_b, "b.txt").Trim());
    }

    [Fact]
    public async Task Merge_OneRenamesAFile_OtherEditsIt_FollowsTheRename()
    {
        _lab.Commit(_a, "A", ("a.txt", null), ("rinominato.txt", Lines));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("a.txt", Lines.Replace("dieci", "DIECI")));

        await PullB();

        Assert.False(GitLab.Exists(_b, "a.txt"));
        Assert.Contains("DIECI", GitLab.Read(_b, "rinominato.txt"));
    }

    [Fact]
    public async Task Merge_UntrackedFilesWithOtherNamesAreKept()
    {
        _lab.Commit(_a, "A", ("b.txt", "b da A\n"));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("c.txt", "c da B\n"));
        GitLab.WriteFile(_b, "appunti.txt", "non tracciato\n");

        Assert.Equal(GitPullOutcome.Merged, await PullB());

        Assert.Equal("non tracciato", GitLab.Read(_b, "appunti.txt").Trim());
    }

    [Fact]
    public async Task Merge_ThenPush_ThenTheOtherPersonFastForwards()
    {
        _lab.Commit(_a, "A", ("b.txt", "b da A\n"));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("c.txt", "c da B\n"));
        await PullB();
        await _lab.Sync.PushAsync(_b);

        Assert.Equal(GitPullOutcome.FastForwarded, await _lab.Sync.PullAsync(_a, GitLab.Dev));
        Assert.Equal(GitLab.Head(_a), GitLab.Head(_b));
        Assert.Equal("c da B", GitLab.Read(_a, "c.txt").Trim());
    }

    [Fact]
    public async Task Merge_ManyFilesOnBothSides_StaysFast()
    {
        for (var i = 0; i < 300; i++)
        {
            GitLab.WriteFile(_a, $"gen/a{i}.txt", "a" + i);
            GitLab.WriteFile(_b, $"gen/b{i}.txt", "b" + i);
        }

        _lab.Commit(_a, "A tanti");
        _lab.Push(_a);
        _lab.Commit(_b, "B tanti");

        var started = DateTime.UtcNow;
        await PullB();

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15));
        Assert.Equal(600, Directory.GetFiles(Path.Combine(_b, "gen")).Length);
    }

    // ---- unione che deve fermarsi ----

    [Fact]
    public async Task Conflict_SameLine_StopsAndChangesNothing()
    {
        _lab.Commit(_a, "A", ("a.txt", Lines.Replace("cinque", "CINQUE-A")));
        _lab.Push(_a);
        var mine = _lab.Commit(_b, "B", ("a.txt", Lines.Replace("cinque", "CINQUE-B")));

        var error = await Assert.ThrowsAsync<GitOperationException>(PullB);

        Assert.Contains("a.txt", error.Message);
        AssertSafeAfterFailure(mine);
        Assert.Contains("CINQUE-B", GitLab.Read(_b, "a.txt"));
    }

    [Fact]
    public async Task Conflict_BinaryFileChangedByBoth_StopsAndChangesNothing()
    {
        _lab.Commit(_a, "A", ("bin.dat", "BIN\0A"));
        _lab.Push(_a);
        var mine = _lab.Commit(_b, "B", ("bin.dat", "BIN\0B"));

        var error = await Assert.ThrowsAsync<GitOperationException>(PullB);

        Assert.Contains("bin.dat", error.Message);
        AssertSafeAfterFailure(mine);
    }

    [Fact]
    public async Task Conflict_OneDeletesTheOtherModifies_StopsAndKeepsMyFile()
    {
        _lab.Commit(_a, "A", ("b.txt", null));
        _lab.Push(_a);
        var mine = _lab.Commit(_b, "B", ("b.txt", "b modificato\n"));

        await Assert.ThrowsAsync<GitOperationException>(PullB);

        AssertSafeAfterFailure(mine);
        Assert.Equal("b modificato", GitLab.Read(_b, "b.txt").Trim());
    }

    [Fact]
    public async Task Conflict_BothAddSameFileDifferentContent_Stops()
    {
        _lab.Commit(_a, "A", ("nuovo.txt", "versione A\n"));
        _lab.Push(_a);
        var mine = _lab.Commit(_b, "B", ("nuovo.txt", "versione B\n"));

        await Assert.ThrowsAsync<GitOperationException>(PullB);

        AssertSafeAfterFailure(mine);
        Assert.Equal("versione B", GitLab.Read(_b, "nuovo.txt").Trim());
    }

    [Fact]
    public async Task Conflict_NextToAGoodFile_NothingIsHalfApplied()
    {
        _lab.Commit(_a, "A", ("a.txt", Lines.Replace("cinque", "A")), ("b.txt", "b da A\n"));
        _lab.Push(_a);
        var mine = _lab.Commit(_b, "B", ("a.txt", Lines.Replace("cinque", "B")));

        await Assert.ThrowsAsync<GitOperationException>(PullB);

        AssertSafeAfterFailure(mine);
        Assert.Equal("b", GitLab.Read(_b, "b.txt").Trim()); // il file senza conflitto NON è stato applicato a metà
    }

    [Fact]
    public async Task Conflict_ThenResolvedByRepeatingTheChange_SyncsFine()
    {
        _lab.Commit(_a, "A", ("a.txt", Lines.Replace("cinque", "CINQUE-A")));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("a.txt", Lines.Replace("cinque", "CINQUE-B")));
        await Assert.ThrowsAsync<GitOperationException>(PullB);

        // "uno dei due ripete la modifica dopo la sincronizzazione": B scarta il proprio commit e riparte da quello di A.
        using (var repo = new Repository(_b))
        {
            repo.Reset(ResetMode.Hard, repo.Head.TrackedBranch.Tip);
        }

        _lab.Commit(_b, "B di nuovo", ("a.txt", Lines.Replace("cinque", "CINQUE-A").Replace("dieci", "DIECI")));
        await _lab.Sync.PushAsync(_b);
        Assert.Equal(GitLab.Head(_b), _lab.OriginHead());
    }

    [Fact]
    public async Task Diverged_WithUncommittedTrackedEdit_IsRefusedAndKeepsTheEdit()
    {
        _lab.Commit(_a, "A", ("b.txt", "b da A\n"));
        _lab.Push(_a);
        var mine = _lab.Commit(_b, "B", ("c.txt", "c da B\n"));
        GitLab.WriteFile(_b, "a.txt", "lavoro in corso\n");

        var error = await Assert.ThrowsAsync<GitOperationException>(PullB);

        Assert.Contains("commit", error.Message);
        Assert.Equal("lavoro in corso", GitLab.Read(_b, "a.txt").Trim());
        Assert.Equal(mine, GitLab.Head(_b));
    }

    [Fact]
    public async Task UntrackedFileWithSameNameAsIncoming_IsNeverOverwritten_OnFastForwardAndOnMerge()
    {
        _lab.Commit(_a, "A", ("nuovo.txt", "da A\n"));
        _lab.Push(_a);
        GitLab.WriteFile(_b, "nuovo.txt", "MIO non committato\n");
        await Assert.ThrowsAnyAsync<Exception>(PullB);
        Assert.Equal("MIO non committato", GitLab.Read(_b, "nuovo.txt").Trim());

        File.Delete(Path.Combine(_b, "nuovo.txt"));
        _lab.Commit(_b, "B", ("c.txt", "c da B\n"));
        GitLab.WriteFile(_b, "nuovo.txt", "MIO non committato\n");
        await Assert.ThrowsAsync<GitOperationException>(PullB);
        Assert.Equal("MIO non committato", GitLab.Read(_b, "nuovo.txt").Trim());
    }

    // ---- situazioni anomale ----

    [Fact]
    public async Task DetachedHead_IsRefused()
    {
        using (var repo = new Repository(_b))
        {
            Commands.Checkout(repo, repo.Head.Tip);
        }

        await Assert.ThrowsAsync<GitOperationException>(PullB);
    }

    [Fact]
    public async Task BranchWithoutUpstream_IsRefused()
    {
        using (var repo = new Repository(_b))
        {
            Commands.Checkout(repo, repo.CreateBranch("lavoro"));
        }

        var error = await Assert.ThrowsAsync<GitOperationException>(PullB);
        Assert.Contains("non traccia", error.Message);
    }

    [Fact]
    public async Task RemoteBranchDeleted_DoesNotCrash()
    {
        using (var origin = new Repository(_lab.Origin))
        {
            origin.CreateBranch("altro", origin.Head.Tip);
        }

        using (var repo = new Repository(_b))
        {
            var local = repo.CreateBranch("altro", repo.Head.Tip);
            Commands.Fetch(repo, "origin", ["+refs/heads/*:refs/remotes/origin/*"], null, null);
            repo.Branches.Update(local, b => b.TrackedBranch = "refs/remotes/origin/altro");
            Commands.Checkout(repo, local);
        }

        using (var origin = new Repository(_lab.Origin))
        {
            origin.Branches.Remove("altro");
        }

        // Il ramo remoto sparito non fa esplodere nulla: l'app resta coerente (al massimo dice che è aggiornato).
        try { await PullB(); } catch (GitOperationException) { }
        Assert.True(GitLab.IsClean(_b));
    }

    [Fact]
    public async Task RemoteHistoryRewritten_UnrelatedHistories_FailsWithAClearMessageAndChangesNothing()
    {
        // L'altra persona sostituisce tutta la storia con una nuova, senza antenati in comune.
        var evil = Path.Combine(_lab.Root, "evil");
        Directory.CreateDirectory(evil);
        Repository.Init(evil);
        using (var repo = new Repository(evil))
        {
            GitLab.WriteFile(evil, "altro.txt", "storia nuova");
            Commands.Stage(repo, "*");
            repo.Commit("nuova radice", GitLab.Sig, GitLab.Sig);
            var remote = repo.Network.Remotes.Add("origin", _lab.Origin);
            repo.Network.Push(remote, "+" + repo.Head.CanonicalName + ":refs/heads/" + GitLab.Branch(_b));
        }

        var mine = _lab.Commit(_b, "B", ("c.txt", "c da B\n"));

        var error = await Assert.ThrowsAnyAsync<Exception>(PullB);

        Assert.True(error is GitOperationException, "tipo inatteso: " + error.GetType().Name);
        Assert.Equal(mine, GitLab.Head(_b));
        Assert.True(GitLab.IsClean(_b));
        Assert.Equal("c da B", GitLab.Read(_b, "c.txt").Trim());
    }

    [Fact]
    public async Task BrokerDenied_PullChangesNothing()
    {
        var head = GitLab.Head(_b);
        _lab.Broker.Handler = (_, _) => throw new GitAccessDeniedException("no");
        await Assert.ThrowsAsync<GitAccessDeniedException>(PullB);
        Assert.Equal(head, GitLab.Head(_b));
    }

    [Fact]
    public async Task MissingIdentity_IsRefusedBeforeAnyNetworkAccess()
    {
        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.PullAsync(_b, new GitIdentity("", "")));
        Assert.Empty(_lab.Broker.Requests);
    }

    [Fact]
    public async Task GitIndexLocked_ByAnotherTool_FailsWithoutCorruptingAnything()
    {
        _lab.Commit(_a, "A", ("b.txt", "b da A\n"));
        _lab.Push(_a);
        File.WriteAllText(Path.Combine(_b, ".git", "index.lock"), "");
        var head = GitLab.Head(_b);

        var error = await Assert.ThrowsAsync<GitOperationException>(PullB);

        // Prima ancora di toccare i file: il progetto resta esattamente com'era.
        Assert.Contains("index.lock", error.Message);
        File.Delete(Path.Combine(_b, ".git", "index.lock"));
        Assert.Equal(head, GitLab.Head(_b));
        Assert.Equal("b", GitLab.Read(_b, "b.txt").Trim());
        Assert.True(GitLab.IsClean(_b));
    }
}
