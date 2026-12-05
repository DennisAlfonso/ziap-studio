using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>Scenario a due persone con un remote locale: A e B clonano lo stesso origin.</summary>
public sealed class GitIntegratorTests : IDisposable
{
    private static readonly Signature Sig = new("Dev", "dev@zenkaiverse.test", DateTimeOffset.UtcNow);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ziap-int-" + Guid.NewGuid().ToString("N"));
    private readonly string _a;
    private readonly string _b;

    public GitIntegratorTests()
    {
        var seed = Path.Combine(_root, "seed");
        var origin = Path.Combine(_root, "origin.git");
        _a = Path.Combine(_root, "a");
        _b = Path.Combine(_root, "b");
        Directory.CreateDirectory(seed);
        Repository.Init(seed);
        using (var repo = new Repository(seed))
        {
            Write(seed, "Map001.json", "{\n  \"x\": 1,\n  \"y\": 1,\n  \"z\": 1\n}\n");
            Write(seed, "Items.json", "[1]\n");
            Commands.Stage(repo, "*");
            repo.Commit("seed", Sig, Sig);
        }

        Repository.Clone(seed, origin, new CloneOptions { IsBare = true });
        Repository.Clone(origin, _a);
        Repository.Clone(origin, _b);
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, true);
    }

    [Fact]
    public void UpToDate_WhenNothingNew()
    {
        using var b = new Repository(_b);
        Assert.Equal(GitPullOutcome.UpToDate, GitIntegrator.Integrate(b, Sig));
    }

    [Fact]
    public void FastForwards_WhenColleaguePushedAndIHaveNothing()
    {
        CommitAndPush(_a, "Items.json", "[1,2]\n", "A: item");
        using var b = Fetched(_b);

        Assert.Equal(GitPullOutcome.FastForwarded, GitIntegrator.Integrate(b, Sig));
        Assert.Equal("[1,2]\n", Read(_b, "Items.json"));
    }

    [Fact]
    public void MergesAutomatically_WhenDifferentFilesChanged()
    {
        CommitAndPush(_a, "Items.json", "[1,2]\n", "A: item");
        using (var b0 = new Repository(_b))
        {
            Write(_b, "Map002.json", "{}\n");
            Commands.Stage(b0, "*");
            b0.Commit("B: mappa", Sig, Sig);
        }

        using var b = Fetched(_b);
        Assert.Equal(GitPullOutcome.Merged, GitIntegrator.Integrate(b, Sig));

        Assert.Equal("[1,2]\n", Read(_b, "Items.json"));
        Assert.True(File.Exists(Path.Combine(_b, "Map002.json")));
        Assert.Equal(2, b.Head.Tip.Parents.Count());
        Assert.False(b.RetrieveStatus().IsDirty);
    }

    [Fact]
    public void MergesAutomatically_WhenSameFileDifferentLines()
    {
        CommitAndPush(_a, "Map001.json", "{\n  \"x\": 2,\n  \"y\": 1,\n  \"z\": 1\n}\n", "A: x");
        using (var b0 = new Repository(_b))
        {
            Write(_b, "Map001.json", "{\n  \"x\": 1,\n  \"y\": 1,\n  \"z\": 9\n}\n");
            Commands.Stage(b0, "*");
            b0.Commit("B: z", Sig, Sig);
        }

        using var b = Fetched(_b);
        Assert.Equal(GitPullOutcome.Merged, GitIntegrator.Integrate(b, Sig));
        Assert.Equal("{\n  \"x\": 2,\n  \"y\": 1,\n  \"z\": 9\n}\n", Read(_b, "Map001.json"));
    }

    [Fact]
    public void Conflict_ChangesNothingAndNamesTheFile()
    {
        CommitAndPush(_a, "Items.json", "[1,2]\n", "A: item");
        string headBefore;
        using (var b0 = new Repository(_b))
        {
            Write(_b, "Items.json", "[1,3]\n");
            Commands.Stage(b0, "*");
            headBefore = b0.Commit("B: item", Sig, Sig).Sha;
        }

        using var b = Fetched(_b);
        var error = Assert.Throws<GitOperationException>(() => GitIntegrator.Integrate(b, Sig));

        Assert.Contains("Items.json", error.Message);
        Assert.Equal(headBefore, b.Head.Tip.Sha);
        Assert.Equal("[1,3]\n", Read(_b, "Items.json"));
        Assert.False(b.RetrieveStatus().IsDirty);
    }

    [Fact]
    public void BothSavedInRpgMaker_SystemJsonNoiseAndMapInfosScroll_MergesAutomatically()
    {
        // Stato di partenza condiviso: i due file come li scrive RPG Maker.
        SeedBoth(
            ("data/System.json", "{\"gameTitle\":\"Fusion\",\"editMapId\":1,\"versionId\":1}"),
            ("data/MapInfos.json", "[\nnull,\n{\"id\":1,\"expanded\":false,\"name\":\"Roba\",\"order\":1,\"parentId\":0,\"scrollX\":1,\"scrollY\":1}\n]"));

        CommitAndPush(_a, "data/System.json", "{\"gameTitle\":\"Fusion\",\"editMapId\":4,\"versionId\":22}", "A: salva in RPG Maker");
        using (var a0 = new Repository(_a)) { WriteAndCommit(a0, _a, "data/MapInfos.json", "[\nnull,\n{\"id\":1,\"expanded\":true,\"name\":\"Roba\",\"order\":1,\"parentId\":0,\"scrollX\":50,\"scrollY\":9}\n]", "A: scroll"); a0.Network.Push(a0.Network.Remotes["origin"], a0.Head.CanonicalName); }

        using (var b0 = new Repository(_b))
        {
            WriteAndCommit(b0, _b, "data/System.json", "{\"gameTitle\":\"Fusion Hexella\",\"editMapId\":8,\"versionId\":33}", "B: titolo + salva");
            WriteAndCommit(b0, _b, "data/MapInfos.json", "[\nnull,\n{\"id\":1,\"expanded\":false,\"name\":\"Roba\",\"order\":1,\"parentId\":0,\"scrollX\":77,\"scrollY\":3}\n]", "B: scroll");
        }

        using var b = Fetched(_b);
        Assert.Equal(GitPullOutcome.Merged, GitIntegrator.Integrate(b, Sig));
        Assert.Contains("Fusion Hexella", Read(_b, "data/System.json")); // il cambiamento vero di B resta
        Assert.False(b.RetrieveStatus().IsDirty);
    }

    [Fact]
    public void RealConflictInSystemJson_StillStopsAndNamesTheFile()
    {
        SeedBoth(("data/System.json", "{\"gameTitle\":\"Fusion\",\"versionId\":1}"));
        CommitAndPush(_a, "data/System.json", "{\"gameTitle\":\"Titolo A\",\"versionId\":2}", "A");
        using (var b0 = new Repository(_b))
        {
            WriteAndCommit(b0, _b, "data/System.json", "{\"gameTitle\":\"Titolo B\",\"versionId\":3}", "B");
        }

        using var b = Fetched(_b);
        var error = Assert.Throws<GitOperationException>(() => GitIntegrator.Integrate(b, Sig));
        Assert.Contains("data/System.json", error.Message);
    }

    [Fact]
    public void FastForward_NeverOverwritesAnUntrackedFileWithTheSameName()
    {
        CommitAndPush(_a, "Notes.txt", "versione di A", "A: Notes");
        Write(_b, "Notes.txt", "mio file locale mai committato");
        using var b = Fetched(_b);

        try { GitIntegrator.Integrate(b, Sig); } catch (GitOperationException) { }

        Assert.Equal("mio file locale mai committato", Read(_b, "Notes.txt"));
    }

    [Fact]
    public void Merge_NeverOverwritesAnUntrackedFileWithTheSameName()
    {
        CommitAndPush(_a, "Notes.txt", "versione di A", "A: Notes");
        using (var b0 = new Repository(_b))
        {
            Write(_b, "Map002.json", "{}");
            Commands.Stage(b0, "Map002.json");
            b0.Commit("B: mappa", Sig, Sig);
        }

        Write(_b, "Notes.txt", "mio file locale mai committato");
        using var b = Fetched(_b);

        try { GitIntegrator.Integrate(b, Sig); } catch (GitOperationException) { }

        Assert.Equal("mio file locale mai committato", Read(_b, "Notes.txt"));
    }

    [Fact]
    public void Divergence_WithUncommittedChanges_IsRefusedWithoutLosingWork()
    {
        CommitAndPush(_a, "Items.json", "[1,2]\n", "A: item");
        using (var b0 = new Repository(_b))
        {
            Write(_b, "Map002.json", "{}\n");
            Commands.Stage(b0, "*");
            b0.Commit("B: mappa", Sig, Sig);
        }

        Write(_b, "Map001.json", "lavoro non committato");
        using var b = Fetched(_b);
        var error = Assert.Throws<GitOperationException>(() => GitIntegrator.Integrate(b, Sig));

        Assert.Contains("commit", error.Message);
        Assert.Equal("lavoro non committato", Read(_b, "Map001.json"));
    }

    [Fact]
    public void FastForward_WithUncommittedChangeOnSameFile_IsRefusedWithFriendlyMessage()
    {
        CommitAndPush(_a, "Items.json", "[1,2]\n", "A: item");
        Write(_b, "Items.json", "[locale]\n");
        using var b = Fetched(_b);

        var error = Assert.Throws<GitOperationException>(() => GitIntegrator.Integrate(b, Sig));

        Assert.Contains("non committate", error.Message);
        Assert.Equal("[locale]\n", Read(_b, "Items.json"));
    }

    [Fact]
    public void Commit_CommitsOnlySelectedPaths_EvenIfOthersWereAlreadyStaged()
    {
        using (var a0 = new Repository(_a))
        {
            Write(_a, "Items.json", "[9]\n");
            Write(_a, "Map002.json", "{}\n");
            Commands.Stage(a0, "Items.json"); // già in staging ma NON selezionato
        }

        var sync = new LibGit2GitSyncService(new ThrowingBroker());
        sync.Commit(_a, "solo mappa", new GitIdentity("Dev", "dev@zenkaiverse.test"), ["Map002.json"]);

        using var a = new Repository(_a);
        var changed = a.Diff.Compare<TreeChanges>(a.Head.Tip.Parents.First().Tree, a.Head.Tip.Tree)
            .Select(c => c.Path).ToList();
        Assert.Equal(new[] { "Map002.json" }, changed);
    }

    private void SeedBoth(params (string File, string Content)[] files)
    {
        foreach (var (file, content) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_a, file))!);
            CommitAndPush(_a, file, content, "seed " + file);
        }

        using var b = Fetched(_b);
        b.Merge(b.Branches[b.Head.TrackedBranch.CanonicalName].Tip, Sig);
    }

    private static void WriteAndCommit(Repository repo, string root, string file, string content, string message)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, file))!);
        File.WriteAllText(Path.Combine(root, file), content);
        Commands.Stage(repo, "*");
        repo.Commit(message, Sig, Sig);
    }

    private static Repository Fetched(string path)
    {
        var repo = new Repository(path);
        Commands.Fetch(repo, "origin", repo.Network.Remotes["origin"].FetchRefSpecs.Select(r => r.Specification), null, null);
        return repo;
    }

    private static void CommitAndPush(string path, string file, string content, string message)
    {
        using var repo = new Repository(path);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(path, file))!);
        Write(path, file, content);
        Commands.Stage(repo, "*");
        repo.Commit(message, Sig, Sig);
        repo.Network.Push(repo.Network.Remotes["origin"], repo.Head.CanonicalName);
    }

    // Git può convertire i fine riga (core.autocrlf): i confronti li normalizzano.
    private static string Read(string root, string file) =>
        File.ReadAllText(Path.Combine(root, file)).Replace("\r\n", "\n");

    private static void Write(string root, string file, string content) =>
        File.WriteAllText(Path.Combine(root, file), content);

    private sealed class ThrowingBroker : IGitAccessBroker
    {
        public Task<GitAccessGrant> RequestAccessAsync(string repository, GitAccessLevel level, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException();
    }
}
