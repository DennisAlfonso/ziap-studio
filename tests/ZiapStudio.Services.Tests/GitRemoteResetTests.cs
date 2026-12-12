using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class GitRemoteResetTests : IDisposable
{
    private const string Tilesets = "data/Tilesets.json";
    private readonly GitLab _lab = new((Tilesets, "base tilesets\n"), ("other.txt", "base\n"), (".gitignore", "ignored.txt\ncache\n"));
    private readonly string _mine;
    private readonly string _theirs;
    private bool _rpgRunning;

    public GitRemoteResetTests()
    {
        _mine = _lab.Clone("mine");
        _theirs = _lab.Clone("theirs");
    }

    public void Dispose() => _lab.Dispose();

    private GitPanelModel Panel() => new(new LibGit2GitRepositoryService(), _lab.Sync,
        new Rpg(() => _rpgRunning), () => GitLab.Dev, _mine);

    private string Diverge()
    {
        var local = _lab.Commit(_mine, "cose", (Tilesets, "local tilesets\n"));
        for (var i = 1; i <= 4; i++) _lab.Commit(_theirs, "remote " + i, (Tilesets, $"remote tilesets {i}\n"));
        _lab.Push(_theirs);
        return local;
    }

    [Fact]
    public async Task ColleagueScenario_OneLocalFourRemote_TilesetsConflict_ThenRemoteWithRecoverableBackup()
    {
        var local = Diverge();
        var remote = _lab.OriginHead();
        _lab.Fetch(_mine);
        var conflict = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.MergeAsync(_mine, GitLab.Dev));
        Assert.Contains(Tilesets, conflict.Message);
        Assert.Equal(local, GitLab.Head(_mine));

        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);

        Assert.Equal(1, preview.LocalCommitCount);
        Assert.Equal(4, preview.IncomingCommitCount);
        Assert.Equal("cose", Assert.Single(preview.LocalCommits).MessageShort);
        Assert.Equal(local, GitLab.Head(_mine)); // anteprima senza modifiche
        Assert.Equal("local tilesets\n", GitLab.Read(_mine, Tilesets));

        var result = await _lab.Sync.ResetToRemoteAsync(_mine, preview);

        Assert.Equal(remote, GitLab.Head(_mine));
        Assert.Equal(remote, _lab.OriginHead()); // nessun push o riscrittura remota
        Assert.Equal("remote tilesets 4\n", GitLab.Read(_mine, Tilesets));
        Assert.True(GitLab.IsClean(_mine));
        Assert.StartsWith("codex/backup-before-remote-", result.BackupBranch);
        using var repo = new Repository(_mine);
        var backup = repo.Branches[result.BackupBranch];
        Assert.Equal(local, backup.Tip.Sha);
        Assert.Equal("local tilesets\n", ((Blob)backup.Tip[Tilesets].Target).GetContentText());
        Assert.All(_lab.Broker.Requests, request => Assert.Equal(GitAccessLevel.Read, request.Level));
    }

    [Theory]
    [InlineData("unstaged")]
    [InlineData("staged")]
    [InlineData("untracked")]
    public async Task PendingFilesBlockBothPreviewAndApply_WithoutLosingAnything(string kind)
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        var path = kind == "untracked" ? "new.txt" : "other.txt";
        GitLab.WriteFile(_mine, path, "pending\n");
        using (var repo = new Repository(_mine))
            if (kind == "staged") Commands.Stage(repo, path);

        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.PreviewRemoteResetAsync(_mine));
        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));

        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("pending\n", GitLab.Read(_mine, path));
        using var check = new Repository(_mine);
        Assert.Empty(check.Branches.Where(b => b.FriendlyName.StartsWith("codex/backup-before-remote-")));
    }

    [Fact]
    public async Task HeadChangedAfterPreview_IsRefused()
    {
        Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        var newer = _lab.Commit(_mine, "new local work", ("other.txt", "new work\n"));

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));

        Assert.Contains("cambiati", error.Message);
        Assert.Equal(newer, GitLab.Head(_mine));
        Assert.Equal("new work\n", GitLab.Read(_mine, "other.txt"));
    }

    [Fact]
    public async Task RemoteChangedAfterPreview_RequiresAnotherConfirmation()
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        _lab.Commit(_theirs, "new remote work", ("other.txt", "new remote\n"));
        _lab.Push(_theirs);

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));

        Assert.Contains("conferma", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("local tilesets\n", GitLab.Read(_mine, Tilesets));
    }

    [Fact]
    public async Task SwitchingBranchesAfterPreview_IsRefusedEvenWhenCommitIsTheSame()
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        using (var repo = new Repository(_mine))
        {
            var other = repo.CreateBranch("other");
            repo.Branches.Update(other, b => b.TrackedBranch = repo.Head.TrackedBranch.CanonicalName);
            Commands.Checkout(repo, other);
        }

        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));

        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("other", GitLab.Branch(_mine));
    }

    [Fact]
    public async Task IgnoredFileThatWouldBeOverwritten_IsProtected()
    {
        var local = Diverge();
        _lab.Commit(_theirs, "track previously ignored file", (".gitignore", ""), ("ignored.txt", "remote\n"));
        _lab.Push(_theirs);
        GitLab.WriteFile(_mine, "ignored.txt", "private local file\n");

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.PreviewRemoteResetAsync(_mine));

        Assert.Contains("ignored.txt", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("private local file\n", GitLab.Read(_mine, "ignored.txt"));
    }

    [Fact]
    public async Task IgnoredParentFileThatWouldBecomeADirectory_IsProtected()
    {
        var local = Diverge();
        _lab.Commit(_theirs, "new directory", (".gitignore", ""), ("cache/file.txt", "remote\n"));
        _lab.Push(_theirs);
        GitLab.WriteFile(_mine, "cache", "private local file\n");

        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.PreviewRemoteResetAsync(_mine));

        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("private local file\n", GitLab.Read(_mine, "cache"));
    }

    [Fact]
    public async Task IgnoredFilesNotTouchedByRemote_ArePreserved()
    {
        Diverge();
        GitLab.WriteFile(_mine, "ignored.txt", "local save\n");
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);

        await _lab.Sync.ResetToRemoteAsync(_mine, preview);

        Assert.Equal("local save\n", GitLab.Read(_mine, "ignored.txt"));
    }

    [Fact]
    public async Task NetworkFailureOnConfirmation_DoesNotReset()
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        _lab.Broker.Handler = (_, _) => throw new HttpRequestException("offline");

        await Assert.ThrowsAsync<HttpRequestException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));

        Assert.Equal(local, GitLab.Head(_mine));
    }

    [Fact]
    public async Task IndexLockBlocksReset()
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        File.WriteAllText(Path.Combine(_mine, ".git/index.lock"), "another tool");

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));

        Assert.Contains("index.lock", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
    }

    [Fact]
    public async Task RemoteBranchDeletedAfterPreview_CannotResetToStaleTrackingReference()
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        using (var origin = new Repository(_lab.Origin)) origin.Refs.Remove(preview.LocalBranch);

        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));

        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("local tilesets\n", GitLab.Read(_mine, Tilesets));
    }

    [Fact]
    public async Task ReadOnlyTrackedFileStopsBeforeChangingHeadOrCreatingBackup()
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        var path = Path.Combine(_mine, Tilesets);
        File.SetAttributes(path, FileAttributes.ReadOnly);

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));

        Assert.Contains("sola lettura", error.Message);
        Assert.Equal(local, GitLab.Head(_mine));
        Assert.Equal("local tilesets\n", GitLab.Read(_mine, Tilesets));
    }

    [Fact]
    public async Task FileHeldByAnotherProgramIsNotOverwritten()
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        using (var locked = File.Open(Path.Combine(_mine, Tilesets), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));
            Assert.Equal(local, GitLab.Head(_mine));
        }
        Assert.Equal("local tilesets\n", GitLab.Read(_mine, Tilesets));
    }

    [Fact]
    public async Task CancelledConfirmationDoesNotChangeTheProject()
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview, cancellation.Token));

        Assert.Equal(local, GitLab.Head(_mine));
    }

    [Fact]
    public async Task Panel_PreviewThenConfirm_AlignsAndReportsBackup()
    {
        Diverge();
        var panel = Panel();
        await panel.RefreshAsync();
        Assert.True(panel.CanPrepareRemoteReset);

        await panel.PrepareRemoteResetAsync();

        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.True(panel.CanApplyRemoteReset);
        Assert.Contains("1 commit locali", panel.RemoteResetConfirmation);
        Assert.Contains("4 commit remoti", panel.RemoteResetConfirmation);
        Assert.Contains("cose", panel.RemoteResetConfirmation);
        await panel.ApplyRemoteResetAsync();
        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.False(panel.HasRemoteResetPreview);
        Assert.False(panel.CanPrepareRemoteReset);
        Assert.Equal("0 da inviare · 0 da scaricare", panel.SyncLabel);
        Assert.Contains("codex/backup-before-remote-", panel.StatusMessage);
    }

    [Fact]
    public async Task Panel_CancelOrAnotherOperationInvalidatesConfirmation()
    {
        var local = Diverge();
        var panel = Panel();
        await panel.PrepareRemoteResetAsync();
        panel.CancelRemoteReset();
        Assert.False(panel.HasRemoteResetPreview);
        await panel.ApplyRemoteResetAsync();
        Assert.True(panel.HasError);
        Assert.Equal(local, GitLab.Head(_mine));

        await panel.PrepareRemoteResetAsync();
        await panel.FetchAsync();
        Assert.False(panel.HasRemoteResetPreview);
        Assert.Equal(local, GitLab.Head(_mine));
    }

    [Fact]
    public async Task Panel_RpgMakerRunningBlocksBothPreparationAndConfirmation()
    {
        var local = Diverge();
        var panel = Panel();
        await panel.PrepareRemoteResetAsync();
        _rpgRunning = true;
        await panel.ApplyRemoteResetAsync();
        Assert.Contains("RPG Maker", panel.ErrorMessage);
        await panel.PrepareRemoteResetAsync();
        Assert.Contains("RPG Maker", panel.ErrorMessage);
        Assert.Equal(local, GitLab.Head(_mine));
    }

    [Fact]
    public async Task NoLocalCommits_AsksToUseNormalPull()
    {
        _lab.Commit(_theirs, "remote", (Tilesets, "remote\n"));
        _lab.Push(_theirs);

        var error = await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.PreviewRemoteResetAsync(_mine));

        Assert.Contains("pull", error.Message);
    }

    [Fact]
    public async Task DetachedHeadCannotBeReset()
    {
        var local = Diverge();
        var preview = await _lab.Sync.PreviewRemoteResetAsync(_mine);
        using (var repo = new Repository(_mine)) Commands.Checkout(repo, repo.Head.Tip);

        await Assert.ThrowsAsync<GitOperationException>(() => _lab.Sync.ResetToRemoteAsync(_mine, preview));

        Assert.Equal(local, GitLab.Head(_mine));
    }

    private sealed class Rpg(Func<bool> running) : IRpgMakerProcessProvider
    {
        public bool IsRpgMakerRunning() => running();
    }
}
