using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>Commit, stato e cronologia nelle situazioni che un progetto di gioco incontra davvero.</summary>
public sealed class GitCommitStatusScenarioTests : IDisposable
{
    private readonly GitLab _lab = new(("data/Items.json", "[1]\n"), ("b.txt", "b\n"), ("c.txt", "c\n"));
    private readonly string _a;
    private readonly LibGit2GitRepositoryService _repo = new();

    public GitCommitStatusScenarioTests() => _a = _lab.Clone("a");

    public void Dispose() => _lab.Dispose();

    private string CommitSelected(string message, params string[] paths) =>
        _lab.Sync.Commit(_a, message, GitLab.Dev, paths);

    private static IReadOnlyList<string> ChangedIn(string repoPath)
    {
        using var repo = new Repository(repoPath);
        var parent = repo.Head.Tip.Parents.FirstOrDefault();
        return repo.Diff.Compare<TreeChanges>(parent?.Tree, repo.Head.Tip.Tree).Select(c => c.Path).OrderBy(p => p).ToList();
    }

    // ---------------- COMMIT ----------------

    [Fact]
    public void Commit_OnlySelectedFiles_OthersStayLocalModifications()
    {
        GitLab.WriteFile(_a, "b.txt", "b2\n");
        GitLab.WriteFile(_a, "c.txt", "c2\n");

        CommitSelected("solo b", "b.txt");

        Assert.Equal(new[] { "b.txt" }, ChangedIn(_a));
        var status = _repo.GetStatus(_a);
        Assert.Contains(status.Changes, c => c.Path == "c.txt" && c.Kind == GitChangeKind.Modified && !c.IsStaged);
        Assert.Equal("c2", GitLab.Read(_a, "c.txt").Trim());
    }

    [Fact]
    public void Commit_DeletedFile_RecordsTheDeletion()
    {
        File.Delete(Path.Combine(_a, "c.txt"));
        CommitSelected("via c", "c.txt");
        Assert.Equal(new[] { "c.txt" }, ChangedIn(_a));
        using var repo = new Repository(_a);
        Assert.Null(repo.Head.Tip["c.txt"]);
    }

    [Fact]
    public void Commit_NewNestedFolderAndBinaryAndUnicodeAndSpaces()
    {
        GitLab.WriteFile(_a, "img/sub/pic è.png", "PNG\0BIN");
        GitLab.WriteFile(_a, "nome con spazi/日本語.txt", "ok");

        CommitSelected("nuovi", "img/sub/pic è.png", "nome con spazi/日本語.txt");

        Assert.Equal(new[] { "img/sub/pic è.png", "nome con spazi/日本語.txt" }, ChangedIn(_a));
    }

    [Fact]
    public void Commit_WholeFolderListedFileByFile_WorksForManyFiles()
    {
        for (var i = 0; i < 400; i++)
        {
            GitLab.WriteFile(_a, $"gen/f{i}.txt", i.ToString());
        }

        var paths = Enumerable.Range(0, 400).Select(i => $"gen/f{i}.txt").ToArray();
        CommitSelected("tanti", paths);

        Assert.Equal(400, ChangedIn(_a).Count);
    }

    [Fact]
    public void Commit_LargeBinaryFile_IsFine()
    {
        File.WriteAllBytes(Path.Combine(_a, "grosso.bin"), new byte[15 * 1024 * 1024]);
        CommitSelected("grosso", "grosso.bin");
        Assert.Equal(new[] { "grosso.bin" }, ChangedIn(_a));
    }

    [Fact]
    public void Commit_MessageIsTrimmed_AndMultilineKept()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        CommitSelected("  Titolo\n\nCorpo del messaggio  \n", "b.txt");
        using var repo = new Repository(_a);
        Assert.StartsWith("Titolo", repo.Head.Tip.Message);
        Assert.Contains("Corpo del messaggio", repo.Head.Tip.Message);
    }

    [Fact]
    public void Commit_AuthorIsTheMyZenkaiIdentity()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        _lab.Sync.Commit(_a, "m", new GitIdentity("  Mario Rossi ", " mario@zenkaiverse.test "), ["b.txt"]);
        using var repo = new Repository(_a);
        Assert.Equal("Mario Rossi", repo.Head.Tip.Author.Name);
        Assert.Equal("mario@zenkaiverse.test", repo.Head.Tip.Committer.Email);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t")]
    public void Commit_BlankMessage_IsRefused(string message)
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        Assert.Throws<GitOperationException>(() => _lab.Sync.Commit(_a, message, GitLab.Dev, ["b.txt"]));
    }

    [Fact]
    public void Commit_NothingChanged_IsRefused()
    {
        Assert.Throws<GitOperationException>(() => CommitSelected("niente", "b.txt"));
    }

    [Fact]
    public void Commit_MissingIdentity_IsRefused()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        Assert.Throws<GitOperationException>(() => _lab.Sync.Commit(_a, "m", new GitIdentity(" ", "x@y.z"), ["b.txt"]));
        Assert.Throws<GitOperationException>(() => _lab.Sync.Commit(_a, "m", new GitIdentity("Dev", ""), ["b.txt"]));
    }

    [Theory]
    [InlineData("../fuori.txt")]
    [InlineData("a/../../fuori.txt")]
    [InlineData("C:\\Windows\\system.ini")]
    [InlineData("/etc/passwd")]
    public void Commit_PathsOutsideTheProject_AreRefused(string path)
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        Assert.Throws<GitOperationException>(() => CommitSelected("m", path));
    }

    [Fact]
    public void Commit_SelectedFileThatNoLongerExists_DoesNotCrashTheApp()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        // "fantasma.txt" è sparito tra l'aggiornamento dell'elenco e il commit
        var ex = Record.Exception(() => CommitSelected("m", "b.txt", "fantasma.txt"));
        Assert.True(ex is null or GitOperationException or LibGit2SharpException, "tipo inatteso: " + ex?.GetType().Name);
        if (ex is null)
        {
            Assert.Equal(new[] { "b.txt" }, ChangedIn(_a));
        }
    }

    [Fact]
    public void Commit_InitialCommitInAnEmptyRepository_Works()
    {
        var fresh = Path.Combine(_lab.Root, "fresh");
        Directory.CreateDirectory(fresh);
        Repository.Init(fresh);
        GitLab.WriteFile(fresh, "primo.txt", "1");

        var sha = _lab.Sync.Commit(fresh, "primo", GitLab.Dev, ["primo.txt"]);

        Assert.Equal(sha, GitLab.Head(fresh));
    }

    [Fact]
    public void Commit_OnDetachedHead_IsRefused_BecauseTheCommitCouldBeLost()
    {
        using (var repo = new Repository(_a))
        {
            Commands.Checkout(repo, repo.Head.Tip);
        }

        GitLab.WriteFile(_a, "b.txt", "x\n");
        Assert.Throws<GitOperationException>(() => CommitSelected("m", "b.txt"));
    }

    [Fact]
    public void Commit_WhileAnotherGitToolHoldsTheIndex_IsRefusedWithAClearMessage()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        File.WriteAllText(Path.Combine(_a, ".git", "index.lock"), "");
        var error = Assert.Throws<GitOperationException>(() => CommitSelected("m", "b.txt"));
        Assert.Contains("index.lock", error.Message);
    }

    [Fact]
    public void Commit_FromASubfolderPath_FindsTheRepository()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        var sha = _lab.Sync.Commit(Path.Combine(_a, "data"), "m", GitLab.Dev, ["b.txt"]);
        Assert.Equal(sha, GitLab.Head(_a));
    }

    [Fact]
    public void Commit_WithNullPaths_CommitsEverythingIncludingUntracked()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        GitLab.WriteFile(_a, "nuovo.txt", "n");
        _lab.Sync.Commit(_a, "tutto", GitLab.Dev);
        Assert.Equal(new[] { "b.txt", "nuovo.txt" }, ChangedIn(_a));
    }

    [Fact]
    public void Commit_DoesNotTouchTheWorkingTreeContent()
    {
        GitLab.WriteFile(_a, "b.txt", "contenuto esatto\n");
        var before = File.ReadAllBytes(Path.Combine(_a, "b.txt"));
        CommitSelected("m", "b.txt");
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(_a, "b.txt")));
    }

    // ---------------- STATUS ----------------

    [Fact]
    public void Status_OutsideRepository_ReportsNotARepository()
    {
        var plain = Path.Combine(_lab.Root, "plain");
        Directory.CreateDirectory(plain);
        Assert.False(_repo.GetStatus(plain).IsRepository);
        Assert.Empty(_repo.GetHistory(plain));
    }

    [Fact]
    public void Status_Clean_HasBranchAndNoChanges()
    {
        var status = _repo.GetStatus(_a);
        Assert.True(status.IsRepository);
        Assert.True(status.IsClean);
        Assert.Equal(GitLab.Branch(_a), status.BranchName);
        Assert.Equal((0, 0), (status.AheadBy, status.BehindBy));
        Assert.Equal(GitLab.Head(_a), status.HeadSha);
    }

    [Fact]
    public void Status_ListsModifiedDeletedUntrackedAndNestedUntracked()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        File.Delete(Path.Combine(_a, "c.txt"));
        GitLab.WriteFile(_a, "nuova/dentro/file.txt", "n");

        var changes = _repo.GetStatus(_a).Changes;

        Assert.Contains(changes, c => c.Path == "b.txt" && c.Kind == GitChangeKind.Modified);
        Assert.Contains(changes, c => c.Path == "c.txt" && c.Kind == GitChangeKind.Deleted);
        Assert.Contains(changes, c => c.Path == "nuova/dentro/file.txt" && c.Kind == GitChangeKind.Untracked);
    }

    [Fact]
    public void Status_IgnoredFilesAreNotListed()
    {
        GitLab.WriteFile(_a, ".gitignore", "save/\n*.log\n");
        _lab.Sync.Commit(_a, "ignore", GitLab.Dev, [".gitignore"]);
        GitLab.WriteFile(_a, "save/file1.rmmzsave", "x");
        GitLab.WriteFile(_a, "debug.log", "x");

        Assert.True(_repo.GetStatus(_a).IsClean);
    }

    [Fact]
    public void Status_StagedAndUnstagedVersionsOfTheSameFile_AreBothReported()
    {
        using (var repo = new Repository(_a))
        {
            GitLab.WriteFile(_a, "b.txt", "uno\n");
            Commands.Stage(repo, "b.txt");
            GitLab.WriteFile(_a, "b.txt", "due\n");
        }

        var changes = _repo.GetStatus(_a).Changes.Where(c => c.Path == "b.txt").ToList();
        Assert.Contains(changes, c => c.IsStaged);
        Assert.Contains(changes, c => !c.IsStaged);
    }

    [Fact]
    public void Status_AheadAndBehind_AreCounted()
    {
        var b = _lab.Clone("b");
        _lab.Commit(b, "B1", ("b.txt", "b1\n"));
        _lab.Commit(b, "B2", ("b.txt", "b2\n"));
        _lab.Push(b);
        _lab.Commit(_a, "A1", ("c.txt", "c1\n"));
        _lab.Fetch(_a);

        var status = _repo.GetStatus(_a);

        Assert.Equal((1, 2), (status.AheadBy, status.BehindBy));
    }

    [Fact]
    public void Status_DetachedHead_HasNoBranchName()
    {
        using (var repo = new Repository(_a))
        {
            Commands.Checkout(repo, repo.Head.Tip);
        }

        var status = _repo.GetStatus(_a);

        Assert.True(status.IsRepository);
        Assert.Null(status.BranchName);
    }

    [Fact]
    public void Status_BranchWithoutUpstream_ReportsZeroZero()
    {
        using (var repo = new Repository(_a))
        {
            Commands.Checkout(repo, repo.CreateBranch("lavoro"));
        }

        var status = _repo.GetStatus(_a);
        Assert.Equal((0, 0), (status.AheadBy, status.BehindBy));
    }

    [Fact]
    public void Status_RepositoryWithoutAnyCommit_DoesNotCrash()
    {
        var fresh = Path.Combine(_lab.Root, "fresh");
        Directory.CreateDirectory(fresh);
        Repository.Init(fresh);
        GitLab.WriteFile(fresh, "a.txt", "1");

        var status = _repo.GetStatus(fresh);

        Assert.True(status.IsRepository);
        Assert.Null(status.HeadSha);
        Assert.Contains(status.Changes, c => c.Path == "a.txt");
        Assert.Empty(_repo.GetHistory(fresh));
    }

    [Fact]
    public void Status_RepositoryWithoutOrigin_HasNoRemoteLabel()
    {
        var fresh = Path.Combine(_lab.Root, "fresh");
        Directory.CreateDirectory(fresh);
        Repository.Init(fresh);
        Assert.Null(_repo.GetStatus(fresh).RemoteUrl);
    }

    [Fact]
    public void Status_ReportsConflictedFilesDuringAnInterruptedMerge()
    {
        var b = _lab.Clone("b");
        _lab.Commit(_a, "A", ("b.txt", "da A\n"));
        _lab.Push(_a);
        _lab.Commit(b, "B", ("b.txt", "da B\n"));
        _lab.Fetch(b);
        using (var repo = new Repository(b))
        {
            repo.Merge(repo.Head.TrackedBranch.Tip, GitLab.Sig, new MergeOptions { FileConflictStrategy = CheckoutFileConflictStrategy.Merge });
        }

        var changes = _repo.GetStatus(b).Changes;

        Assert.Contains(changes, c => c.Path == "b.txt" && c.Kind == GitChangeKind.Conflicted);
        // un merge lasciato a metà da un altro strumento non deve poter essere "committato per sbaglio"
        Assert.Throws<GitOperationException>(() => _lab.Sync.Commit(b, "m", GitLab.Dev, ["b.txt"]));
    }

    [Fact]
    public void Status_ManyUntrackedFiles_StaysResponsive()
    {
        for (var i = 0; i < 3000; i++)
        {
            GitLab.WriteFile(_a, $"gen/{i / 100}/f{i}.txt", "x");
        }

        var started = DateTime.UtcNow;
        var status = _repo.GetStatus(_a);

        Assert.Equal(3000, status.Changes.Count);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Status_FromASubfolder_DescribesTheWholeProject()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        Assert.Contains(_repo.GetStatus(Path.Combine(_a, "data")).Changes, c => c.Path == "b.txt");
    }

    // ---------------- HISTORY ----------------

    [Fact]
    public void History_IsNewestFirst_AndRespectsMaxCount()
    {
        for (var i = 1; i <= 8; i++)
        {
            _lab.Commit(_a, "commit " + i, ("b.txt", i.ToString()));
        }

        var history = _repo.GetHistory(_a, 3);

        Assert.Equal(new[] { "commit 8", "commit 7", "commit 6" }, history.Select(h => h.MessageShort));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void History_NonPositiveCount_ReturnsNothing(int count) =>
        Assert.Empty(_repo.GetHistory(_a, count));

    [Fact]
    public void History_HugeCount_IsCapped()
    {
        Assert.True(_repo.GetHistory(_a, int.MaxValue).Count <= 500);
    }
}
