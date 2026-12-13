using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

/// <summary>Scheda Git: azioni sui singoli file, amend, grafo e differenze su repository veri.</summary>
public sealed class GitSourceControlTests : IDisposable
{
    private readonly GitLab _lab = new(("data/Items.json", "[1]\n"), ("b.txt", "base b\n"), ("old.txt", "old\n"));
    private readonly string _mine;
    private bool _rpgMakerRunning;

    public GitSourceControlTests() => _mine = _lab.Clone("mine");

    public void Dispose() => _lab.Dispose();

    private GitPanelModel Panel() => new(new LibGit2GitRepositoryService(), _lab.Sync,
        new Rpg(() => _rpgMakerRunning), () => GitLab.Dev, _mine);

    private async Task<GitPanelModel> RefreshedAsync()
    {
        var panel = Panel();
        await panel.RefreshAsync();
        Assert.False(panel.HasError, panel.ErrorMessage);
        return panel;
    }

    private static GitChangeRow Row(GitPanelModel panel, string path) => panel.Changes.Single(c => c.Path == path);

    [Fact]
    public async Task Badges_MarkModifiedUntrackedAndDeletedFiles()
    {
        GitLab.WriteFile(_mine, "b.txt", "changed\n");
        GitLab.WriteFile(_mine, "img/new [1].txt", "new\n");
        File.Delete(Path.Combine(_mine, "old.txt"));

        var panel = await RefreshedAsync();

        Assert.Equal("M", Row(panel, "b.txt").Letter);
        Assert.Equal("U", Row(panel, "img/new [1].txt").Letter);
        Assert.Equal("D", Row(panel, "old.txt").Letter);
    }

    [Fact]
    public async Task StageAndUnstage_MoveOnlyTheChosenFile_IncludingDeletions()
    {
        GitLab.WriteFile(_mine, "b.txt", "changed\n");
        File.Delete(Path.Combine(_mine, "old.txt"));
        var panel = await RefreshedAsync();

        await panel.StageAsync(Row(panel, "old.txt"));
        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.Equal("old.txt", Assert.Single(panel.StagedChanges).Path);
        Assert.Equal("b.txt", Assert.Single(panel.Changes).Path);

        await panel.UnstageAllAsync();
        Assert.Empty(panel.StagedChanges);
        Assert.Equal(2, panel.Changes.Count);
        Assert.False(File.Exists(Path.Combine(_mine, "old.txt")));
    }

    [Fact]
    public async Task Discard_RestoresThePreparedVersion_AndHandsNewFilesToTheRecycleBin()
    {
        GitLab.WriteFile(_mine, "b.txt", "staged\n");
        var panel = await RefreshedAsync();
        await panel.StageAllAsync();
        GitLab.WriteFile(_mine, "b.txt", "newer\n");
        File.Delete(Path.Combine(_mine, "old.txt"));
        GitLab.WriteFile(_mine, "new.txt", "new\n");
        await panel.RefreshAsync();
        var recycled = new List<string>();

        await panel.DiscardAsync(path => { recycled.Add(path); File.Delete(path); }, panel.Changes.ToArray());

        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.Equal("staged", GitLab.Read(_mine, "b.txt").Trim());
        Assert.Equal("old", GitLab.Read(_mine, "old.txt").Trim());
        Assert.Equal(Path.GetFullPath(Path.Combine(_mine, "new.txt")), Assert.Single(recycled));
        Assert.Empty(panel.Changes);
        Assert.Single(panel.StagedChanges);
    }

    [Fact]
    public async Task Discard_IsBlockedWhileRpgMakerRuns()
    {
        GitLab.WriteFile(_mine, "b.txt", "changed\n");
        var panel = await RefreshedAsync();
        _rpgMakerRunning = true;

        await panel.DiscardAsync(File.Delete, Row(panel, "b.txt"));

        Assert.Contains("RPG Maker", panel.ErrorMessage);
        Assert.Equal("changed", GitLab.Read(_mine, "b.txt").Trim());
    }

    [Fact]
    public async Task Ignore_AddsAnEscapedRuleOnlyForThatFile()
    {
        GitLab.WriteFile(_mine, "img/new [1].txt", "new\n");
        GitLab.WriteFile(_mine, "img/new 1.txt", "other\n");
        var panel = await RefreshedAsync();

        await panel.IgnoreAsync(Row(panel, "img/new [1].txt"));

        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.Equal(["/img/new \\[1\\].txt"], File.ReadAllLines(Path.Combine(_mine, ".gitignore")));
        Assert.DoesNotContain(panel.Changes, c => c.Path == "img/new [1].txt");
        Assert.Contains(panel.Changes, c => c.Path == "img/new 1.txt");
    }

    [Fact]
    public async Task Amend_ReplacesAnUnpublishedCommit()
    {
        var parent = GitLab.Head(_mine);
        _lab.Commit(_mine, "first try", ("b.txt", "one\n"));
        GitLab.WriteFile(_mine, "b.txt", "two\n");
        var panel = await RefreshedAsync();
        Assert.True(panel.CanAmend);

        await panel.AmendAsync();

        Assert.False(panel.HasError, panel.ErrorMessage);
        using var repo = new Repository(_mine);
        Assert.Equal("first try", repo.Head.Tip.MessageShort);
        Assert.Equal(parent, repo.Head.Tip.Parents.Single().Sha);
        Assert.Equal("two\n", ((Blob)repo.Head.Tip["b.txt"].Target).GetContentText());
    }

    [Fact]
    public async Task Amend_RefusesACommitAlreadyPublished()
    {
        _lab.Commit(_mine, "published", ("b.txt", "one\n"));
        var head = GitLab.Head(_mine);
        _lab.Push(_mine);

        var error = await Assert.ThrowsAsync<GitOperationException>(() =>
            _lab.Sync.AmendAsync(_mine, head, "rewrite", GitLab.Dev, includeAll: false));

        Assert.Contains("inviato", error.Message);
        Assert.Equal(head, GitLab.Head(_mine));
    }

    [Fact]
    public async Task CommitAndPush_PublishesInOneStep()
    {
        GitLab.WriteFile(_mine, "b.txt", "pushed\n");
        var panel = await RefreshedAsync();
        panel.CommitMessage = "publish";

        await panel.CommitAndPushAsync();

        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.Equal(GitLab.Head(_mine), _lab.OriginHead());
    }

    [Fact]
    public async Task Graph_ShowsBothSidesOfADivergence()
    {
        var theirs = _lab.Clone("theirs");
        _lab.Commit(theirs, "remote", ("data/Items.json", "[2]\n"));
        _lab.Push(theirs);
        _lab.Commit(_mine, "local", ("b.txt", "local\n"));
        _lab.Fetch(_mine);

        var panel = await RefreshedAsync();

        Assert.True(panel.IsDiverged);
        Assert.Equal(3, panel.Graph.Count);
        Assert.True(panel.Graph.Single(r => r.Message == "remote").IsIncoming);
        Assert.True(panel.Graph.Single(r => r.Message == "local").Commit.IsOutgoing);
        Assert.Equal(2, panel.Graph.Select(r => r.Lane).Distinct().Count());
        // Le due colonne si ricongiungono nel commit comune.
        Assert.Equal(2, panel.Graph[^1].Segments.Count(s => s.Half == GitGraphHalf.Top));
    }

    [Fact]
    public void GraphLayout_ClosesTheSecondLaneAfterAMerge()
    {
        static GitGraphCommit Commit(string sha, params string[] parents) =>
            new(sha, sha, "Dev", DateTimeOffset.UtcNow, parents, [], false, false, false);

        var rows = GitGraphLayout.Build([Commit("m", "a", "b"), Commit("b", "base"), Commit("a", "base"), Commit("base")]);

        Assert.Equal([0, 1, 0, 0], rows.Select(r => r.Lane));
        Assert.Equal(2, rows[0].Segments.Count(s => s.Half == GitGraphHalf.Bottom));
        Assert.Equal(1, rows[^1].LaneCount == 2 ? 1 : rows[^1].Lane + 1);
    }

    [Fact]
    public async Task FileVersions_CompareIndexWithDisk_AndHeadWithIndex()
    {
        GitLab.WriteFile(_mine, "b.txt", "staged\n");
        var panel = await RefreshedAsync();
        await panel.StageAllAsync();
        GitLab.WriteFile(_mine, "b.txt", "disk\n");
        await panel.RefreshAsync();

        var unstaged = await panel.ReadVersionsAsync(Row(panel, "b.txt"));
        var staged = await panel.ReadVersionsAsync(panel.StagedChanges.Single());

        Assert.Equal("staged", GitTextDiff.Decode(unstaged.Before)!.Trim());
        Assert.Equal("disk", GitTextDiff.Decode(unstaged.After)!.Trim());
        Assert.Equal("base b", GitTextDiff.Decode(staged.Before)!.Trim());
        Assert.Equal("base b", GitTextDiff.Decode(await panel.ReadHeadAsync(Row(panel, "b.txt")))!.Trim());
    }

    [Theory]
    [InlineData("", "a\nb\n")]
    [InlineData("a\nb\n", "")]
    [InlineData("a\nb\nc\nd\n", "a\nx\nc\nd\ne\n")]
    [InlineData("a\nb\nc\n", "c\nb\na\n")]
    [InlineData("x\ny\n", "p\nq\nr\n")]
    public void TextDiff_RebuildsBothSides(string before, string after)
    {
        var rows = GitTextDiff.Compare(before, after, context: 1000)!;

        static string[] Split(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(Split(before), rows.Where(r => r.LeftNumber is not null).Select(r => r.Left));
        Assert.Equal(Split(after), rows.Where(r => r.RightNumber is not null).Select(r => r.Right));
    }

    [Fact]
    public void TextDiff_CollapsesUnchangedLinesAndSplitsMinifiedJson()
    {
        var json = "[" + string.Join(",", Enumerable.Range(0, 300)) + "]";
        var rows = GitTextDiff.Compare(json, json.Replace(",150,", ",999,"), json: true)!;

        var changed = Assert.Single(rows, r => r.Kind == GitDiffKind.Changed);
        Assert.Equal("150,", changed.Left.Trim());
        Assert.Equal("999,", changed.Right.Trim());
        Assert.Equal(2, rows.Count(r => r.Kind == GitDiffKind.Gap));
        Assert.Null(GitTextDiff.Decode([1, 0, 2]));
    }

    private sealed class Rpg(Func<bool> running) : IRpgMakerProcessProvider
    {
        public bool IsRpgMakerRunning() => running();
    }
}
