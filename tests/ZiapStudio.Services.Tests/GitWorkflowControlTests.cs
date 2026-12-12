using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

/// <summary>Comandi separati e annullamento: repository e indici reali, nessuna rete esterna.</summary>
public sealed class GitWorkflowControlTests : IDisposable
{
    private readonly GitLab _lab = new(("a.txt", "base a\n"), ("b.txt", "base b\n"));
    private readonly string _mine;
    private readonly string _theirs;

    public GitWorkflowControlTests()
    {
        _mine = _lab.Clone("mine");
        _theirs = _lab.Clone("theirs");
    }

    public void Dispose() => _lab.Dispose();

    private GitPanelModel Panel() => new(new LibGit2GitRepositoryService(), _lab.Sync,
        new ClosedRpgMaker(), () => GitLab.Dev, _mine);

    [Fact]
    public async Task Pull_FastForwardsWithoutPublishingLocalWork()
    {
        _lab.Commit(_theirs, "remote", ("a.txt", "remote a\n"));
        _lab.Push(_theirs);
        GitLab.WriteFile(_mine, "b.txt", "local work\n");
        var remote = _lab.OriginHead();

        var panel = Panel();
        await panel.RefreshAsync();
        await panel.PullAsync();

        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.Equal(remote, GitLab.Head(_mine));
        Assert.Equal(remote, _lab.OriginHead());
        Assert.Equal("local work\n", GitLab.Read(_mine, "b.txt"));
        Assert.All(_lab.Broker.Requests, request => Assert.Equal(GitAccessLevel.Read, request.Level));
    }

    [Fact]
    public async Task Pull_DivergenceStopsBeforeMerge_AndRefreshesCountersForExplicitMerge()
    {
        _lab.Commit(_theirs, "remote", ("a.txt", "remote a\n"));
        _lab.Push(_theirs);
        var local = _lab.Commit(_mine, "local", ("b.txt", "local b\n"));
        var index = File.ReadAllBytes(Path.Combine(_mine, ".git/index"));
        var panel = Panel();
        await panel.RefreshAsync();
        Assert.False(panel.CanMerge); // remoto non ancora scaricato

        await panel.PullAsync();

        Assert.True(panel.HasError);
        Assert.Contains("Unisci", panel.ErrorMessage);
        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("base a\n", GitLab.Read(_mine, "a.txt"));
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(_mine, ".git/index")));
        Assert.Equal("1 da inviare · 1 da scaricare", panel.SyncLabel);
        Assert.True(panel.CanMerge);
        Assert.Equal("remote", Assert.Single(panel.IncomingHistory).MessageShort);

        var remote = _lab.OriginHead();
        await panel.MergeAsync();
        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.Equal(remote, _lab.OriginHead()); // merge non pubblica
        Assert.Empty(panel.IncomingHistory);
        Assert.Equal("remote a\n", GitLab.Read(_mine, "a.txt"));
        using var repo = new Repository(_mine);
        Assert.Equal(2, repo.Head.Tip.Parents.Count());
    }

    [Fact]
    public async Task Merge_UsesOnlyTheDownloadedRemote_WithoutFetchOrPush()
    {
        var downloaded = _lab.Commit(_theirs, "first", ("a.txt", "downloaded\n"));
        _lab.Push(_theirs);
        _lab.Fetch(_mine);
        _lab.Commit(_mine, "mine", ("b.txt", "mine\n"));
        var newer = _lab.Commit(_theirs, "second", ("a.txt", "not downloaded\n"));
        _lab.Push(_theirs);
        _lab.Broker.Handler = (_, _) => throw new InvalidOperationException("Merge must not contact broker");

        Assert.Equal(GitPullOutcome.Merged, await _lab.Sync.MergeAsync(_mine, GitLab.Dev));

        Assert.Equal("downloaded\n", GitLab.Read(_mine, "a.txt"));
        Assert.Equal(newer, _lab.OriginHead());
        using var repo = new Repository(_mine);
        Assert.Contains(repo.Head.Tip.Parents, parent => parent.Sha == downloaded);
        Assert.Empty(_lab.Broker.Requests);
    }

    [Fact]
    public async Task ExplicitMerge_ConflictLeavesHeadIndexAndFilesIntact()
    {
        _lab.Commit(_theirs, "remote", ("a.txt", "theirs\n"));
        _lab.Push(_theirs);
        var local = _lab.Commit(_mine, "mine", ("a.txt", "mine\n"));
        _lab.Fetch(_mine);
        var index = File.ReadAllBytes(Path.Combine(_mine, ".git/index"));

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.MergeAsync(_mine, GitLab.Dev));

        Assert.Contains("a.txt", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("mine\n", GitLab.Read(_mine, "a.txt"));
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(_mine, ".git/index")));
        Assert.False(GitLab.HasConflictMarkers(_mine));
    }

    [Fact]
    public async Task Push_WithNewRemoteCommitsDoesNotMergeOrChangeFiles()
    {
        _lab.Commit(_theirs, "remote", ("a.txt", "theirs\n"));
        _lab.Push(_theirs);
        var local = _lab.Commit(_mine, "mine", ("b.txt", "mine\n"));
        var remote = _lab.OriginHead();

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.PushAsync(_mine));

        Assert.Contains("pull", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal(remote, _lab.OriginHead());
        Assert.Equal("base a\n", GitLab.Read(_mine, "a.txt"));
    }

    [Fact]
    public async Task Undo_RestoresParentAndMessage_WhileKeepingIndexAndAllPendingFiles()
    {
        var parent = GitLab.Head(_mine);
        var local = _lab.Commit(_mine, "Fix a\n\nDetails", ("a.txt", "committed\n"));
        GitLab.WriteFile(_mine, "a.txt", "new staged\n");
        using (var repo = new Repository(_mine)) Commands.Stage(repo, "a.txt");
        GitLab.WriteFile(_mine, "a.txt", "work after staging\n");
        GitLab.WriteFile(_mine, "untracked.txt", "untracked\n");
        var index = File.ReadAllBytes(Path.Combine(_mine, ".git/index"));

        var message = await _lab.Sync.UndoLastCommitAsync(_mine, local);

        Assert.Equal("Fix a\n\nDetails", message);
        Assert.Equal(parent, GitLab.Head(_mine));
        Assert.Equal(parent, _lab.OriginHead());
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(_mine, ".git/index")));
        Assert.Equal("work after staging\n", GitLab.Read(_mine, "a.txt"));
        Assert.Equal("untracked\n", GitLab.Read(_mine, "untracked.txt"));
    }

    [Fact]
    public async Task Undo_CommitAlreadyPublishedSinceLastFetch_IsRefused()
    {
        var local = _lab.Commit(_mine, "published", ("a.txt", "published\n"));
        _lab.Push(_mine);
        // Simula un contatore locale obsoleto; il servizio deve controllare il server.
        using (var repo = new Repository(_mine))
            repo.Refs.UpdateTarget(repo.Head.TrackedBranch.Reference, repo.Head.Tip.Parents.Single().Id);

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.UndoLastCommitAsync(_mine, local));

        Assert.Contains("pubblicato", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal(local, _lab.OriginHead());
    }

    [Fact]
    public async Task Undo_CommitPublishedOnAnotherBranch_IsRefusedEvenWithNarrowFetchConfig()
    {
        var local = _lab.Commit(_mine, "shared elsewhere", ("a.txt", "shared\n"));
        using (var repo = new Repository(_mine))
        {
            repo.Network.Push(repo.Network.Remotes["origin"], $"{repo.Head.CanonicalName}:refs/heads/shared");
            repo.Config.Set("remote.origin.fetch", $"+refs/heads/{repo.Head.FriendlyName}:{repo.Head.TrackedBranch.CanonicalName}");
        }

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.UndoLastCommitAsync(_mine, local));

        Assert.Contains("pubblicato", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
    }

    [Fact]
    public async Task Undo_CommitContainedInNewerRemoteHistory_IsRefused()
    {
        var local = _lab.Commit(_mine, "published", ("a.txt", "published\n"));
        _lab.Push(_mine);
        await _lab.Sync.PullFastForwardAsync(_theirs, GitLab.Dev);
        _lab.Commit(_theirs, "later", ("b.txt", "later\n"));
        _lab.Push(_theirs);

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.UndoLastCommitAsync(_mine, local));

        Assert.Contains("pubblicato", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
    }

    [Fact]
    public async Task Undo_HeadChangedAfterConfirmation_IsRefused()
    {
        var shown = _lab.Commit(_mine, "shown", ("a.txt", "shown\n"));
        var current = _lab.Commit(_mine, "later", ("a.txt", "later\n"));

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.UndoLastCommitAsync(_mine, shown));

        Assert.Contains("cambiato", error.Message);
        Assert.Equal(current, GitLab.Head(_mine));
    }

    [Fact]
    public async Task Undo_FailedRemoteVerificationDoesNotChangeAnything()
    {
        var local = _lab.Commit(_mine, "mine", ("a.txt", "mine\n"));
        _lab.Broker.Handler = (_, _) => throw new HttpRequestException("offline");

        await Assert.ThrowsAsync<HttpRequestException>(() => _lab.Sync.UndoLastCommitAsync(_mine, local));

        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("mine\n", GitLab.Read(_mine, "a.txt"));
    }

    [Fact]
    public async Task Undo_IndexLockIsRespected()
    {
        var local = _lab.Commit(_mine, "mine", ("a.txt", "mine\n"));
        File.WriteAllText(Path.Combine(_mine, ".git/index.lock"), "another tool");

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.UndoLastCommitAsync(_mine, local));

        Assert.Contains("index.lock", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
    }

    [Fact]
    public async Task Undo_MergeCommitIsRefused()
    {
        _lab.Commit(_theirs, "remote", ("a.txt", "theirs\n"));
        _lab.Push(_theirs);
        _lab.Commit(_mine, "mine", ("b.txt", "mine\n"));
        await _lab.Sync.PullAsync(_mine, GitLab.Dev);
        var merge = GitLab.Head(_mine);

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.UndoLastCommitAsync(_mine, merge));

        Assert.Contains("merge", error.Message);
        Assert.Equal(merge, GitLab.Head(_mine));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Panel_UndoRecoversCommitMessageButPreservesAnExistingDraft(bool hasDraft)
    {
        var parent = GitLab.Head(_mine);
        _lab.Commit(_mine, "original message", ("a.txt", "committed\n"));
        var panel = Panel();
        await panel.RefreshAsync();
        Assert.True(panel.CanUndoLastCommit);
        if (hasDraft) panel.CommitMessage = "draft";

        await panel.UndoLastCommitAsync(panel.LastCommitSha);

        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.False(panel.CanUndoLastCommit);
        Assert.Equal(parent, GitLab.Head(_mine));
        Assert.Equal(hasDraft ? "draft" : "original message", panel.CommitMessage);
        Assert.Equal("a.txt", Assert.Single(panel.Changes).Path);
        Assert.True(panel.CanCommit);
    }

    [Fact]
    public async Task PendingFiles_AreUniqueAndSelectionSurvivesRefreshFetchAndPartialCommit()
    {
        GitLab.WriteFile(_mine, "a.txt", "staged\n");
        using (var repo = new Repository(_mine)) Commands.Stage(repo, "a.txt");
        GitLab.WriteFile(_mine, "a.txt", "unstaged too\n");
        GitLab.WriteFile(_mine, "b.txt", "excluded\n");
        var panel = Panel();
        await panel.RefreshAsync();
        Assert.Equal(2, panel.Changes.Count);
        var row = panel.Changes.Single(c => c.Path == "a.txt");
        Assert.True(row.IsStaged);
        Assert.True(row.HasUnstagedChanges);
        panel.Changes.Single(c => c.Path == "b.txt").IsSelected = false;
        await panel.RefreshAsync();
        await panel.FetchAsync();
        Assert.False(panel.Changes.Single(c => c.Path == "b.txt").IsSelected);
        Assert.Equal("1 di 2 file nel prossimo commit", panel.SelectionLabel);
        panel.CommitMessage = "only a";

        await panel.CommitAsync();

        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.False(Assert.Single(panel.Changes).IsSelected);
        using var check = new Repository(_mine);
        Assert.Equal("unstaged too\n", ((Blob)check.Head.Tip["a.txt"].Target).GetContentText());
    }

    [Fact]
    public async Task BulkSelectionNotifiesBindings_AndEmptyCommitCannotAlterTheIndex()
    {
        GitLab.WriteFile(_mine, "a.txt", "staged\n");
        using (var repo = new Repository(_mine)) Commands.Stage(repo, "a.txt");
        var panel = Panel();
        await panel.RefreshAsync();
        panel.CommitMessage = "message";
        var notified = new HashSet<string>();
        panel.PropertyChanged += (_, e) => notified.Add(e.PropertyName!);

        panel.SelectAllChanges(false);
        Assert.False(panel.CanCommit);
        var index = File.ReadAllBytes(Path.Combine(_mine, ".git/index"));
        await panel.CommitAsync();

        Assert.True(panel.HasError);
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(_mine, ".git/index")));
        panel.SelectAllChanges(true);
        Assert.True(panel.CanCommit);
        Assert.Contains(nameof(GitPanelModel.SelectionLabel), notified);
        Assert.Contains(nameof(GitPanelModel.CanCommit), notified);
    }

    [Theory]
    [InlineData("modified")]
    [InlineData("added")]
    [InlineData("deleted")]
    public void PartialCommit_PreservesExcludedStagingAndWorkingContent(string kind)
    {
        GitLab.WriteFile(_mine, "a.txt", "selected\n");
        var excluded = kind == "added" ? "new.txt" : "b.txt";
        if (kind == "deleted") File.Delete(Path.Combine(_mine, excluded));
        else GitLab.WriteFile(_mine, excluded, "staged content\n");
        string originalIndexTree;
        using (var repo = new Repository(_mine))
        {
            Commands.Stage(repo, excluded);
            originalIndexTree = repo.Index.WriteToTree().Sha;
        }
        if (kind != "deleted") GitLab.WriteFile(_mine, excluded, "unstaged content\n");

        _lab.Sync.Commit(_mine, "selected only", GitLab.Dev, ["a.txt"]);

        using var check = new Repository(_mine);
        var staged = check.Index.WriteToTree();
        var original = check.Lookup<Tree>(originalIndexTree);
        Assert.Equal(original[excluded]?.Target.Id, staged[excluded]?.Target.Id);
        Assert.Single(check.Diff.Compare<TreeChanges>(check.Head.Tip.Tree, staged));
        Assert.Single(check.Diff.Compare<TreeChanges>(check.Head.Tip.Parents.Single().Tree, check.Head.Tip.Tree));
        if (kind != "deleted") Assert.Equal("unstaged content\n", GitLab.Read(_mine, excluded));
    }

    [Fact]
    public void InvalidCommitSelectionDoesNotPartiallyStageOrUnstageAnything()
    {
        GitLab.WriteFile(_mine, "a.txt", "selected\n");
        GitLab.WriteFile(_mine, "b.txt", "excluded\n");
        using var repo = new Repository(_mine);
        Commands.Stage(repo, "b.txt");
        var tree = repo.Index.WriteToTree().Sha;

        Assert.Throws<GitOperationException>(() => _lab.Sync.Commit(_mine, "bad", GitLab.Dev, ["a.txt", "../outside"]));
        Assert.Throws<GitOperationException>(() => _lab.Sync.Commit(_mine, "empty", GitLab.Dev, []));

        using var check = new Repository(_mine);
        Assert.Equal(tree, check.Index.WriteToTree().Sha);
    }

    private sealed class ClosedRpgMaker : IRpgMakerProcessProvider
    {
        public bool IsRpgMakerRunning() => false;
    }
}
