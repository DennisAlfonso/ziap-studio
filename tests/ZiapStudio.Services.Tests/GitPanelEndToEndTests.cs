using System.ComponentModel;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

/// <summary>Il pannello Git con i servizi veri: quello che vede e preme una persona, dall'inizio alla fine.</summary>
public sealed class GitPanelEndToEndTests : IDisposable
{
    private readonly GitLab _lab = new(("data/Items.json", "[1]\n"), ("b.txt", "b\n"), ("c.txt", "c\n"));
    private readonly string _a;
    private readonly string _b;
    private bool _rpgMakerRunning;
    private GitIdentity? _identity = GitLab.Dev;

    public GitPanelEndToEndTests()
    {
        _a = _lab.Clone("a");
        _b = _lab.Clone("b");
    }

    public void Dispose() => _lab.Dispose();

    private GitPanelModel PanelFor(string path) =>
        new(new LibGit2GitRepositoryService(), _lab.Sync, new Rpg(() => _rpgMakerRunning), () => _identity, path);

    // ---------- flusso normale ----------

    [Fact]
    public async Task FullWorkflow_EditCommitSync_ThenTheOtherPersonSyncs()
    {
        var mine = PanelFor(_a);
        var theirs = PanelFor(_b);
        await mine.RefreshAsync();
        Assert.True(mine.IsRepository);
        Assert.Empty(mine.Changes);

        GitLab.WriteFile(_a, "b.txt", "b modificato\n");
        await mine.RefreshAsync();
        Assert.Equal("b.txt", Assert.Single(mine.Changes).Path);
        Assert.False(mine.CanCommit);                     // manca il messaggio
        mine.CommitMessage = "Cambio b";
        Assert.True(mine.CanCommit);

        await mine.CommitAsync();
        Assert.False(mine.HasError, mine.ErrorMessage);
        Assert.Equal(string.Empty, mine.CommitMessage);
        Assert.Contains("1 da inviare", mine.SyncLabel);

        await mine.SyncAsync();
        Assert.False(mine.HasError, mine.ErrorMessage);
        Assert.Contains("0 da inviare", mine.SyncLabel);
        Assert.Equal(GitLab.Head(_a), _lab.OriginHead());

        await theirs.RefreshAsync();
        await theirs.SyncAsync();
        Assert.False(theirs.HasError, theirs.ErrorMessage);
        Assert.Equal("b modificato", GitLab.Read(_b, "b.txt").Trim());
        Assert.Equal(GitLab.Head(_a), GitLab.Head(_b));
    }

    [Fact]
    public async Task Sync_WhenBothWorked_MergesAndPushesInOneClick()
    {
        _lab.Commit(_a, "A", ("b.txt", "da A\n"));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("c.txt", "da B\n"));
        var panel = PanelFor(_b);
        await panel.RefreshAsync();

        await panel.SyncAsync();

        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.Equal(GitLab.Head(_b), _lab.OriginHead());
        Assert.Equal("da A", GitLab.Read(_b, "b.txt").Trim());
        Assert.Contains("Sincronizzato", panel.StatusMessage);
    }

    [Fact]
    public async Task Sync_WithUncommittedWorkLeftOver_SaysSo()
    {
        _lab.Commit(_a, "A", ("b.txt", "da A\n"));
        _lab.Push(_a);
        GitLab.WriteFile(_b, "c.txt", "lavoro in corso\n");
        var panel = PanelFor(_b);
        await panel.RefreshAsync();

        await panel.SyncAsync();

        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.Contains("non committate", panel.StatusMessage);
        Assert.Equal("lavoro in corso", GitLab.Read(_b, "c.txt").Trim());
    }

    [Fact]
    public async Task Commit_RespectsTheCheckboxes()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        GitLab.WriteFile(_a, "c.txt", "y\n");
        var panel = PanelFor(_a);
        await panel.RefreshAsync();
        panel.Changes.Single(c => c.Path == "c.txt").IsSelected = false;
        panel.NotifySelectionChanged();
        panel.CommitMessage = "solo b";

        await panel.CommitAsync();

        Assert.Equal("c.txt", Assert.Single(panel.Changes).Path); // resta tra le modifiche locali
        Assert.Equal("y", GitLab.Read(_a, "c.txt").Trim());
    }

    [Fact]
    public async Task Commit_WithEverythingUnchecked_CannotBePressed()
    {
        GitLab.WriteFile(_a, "b.txt", "x\n");
        var panel = PanelFor(_a);
        await panel.RefreshAsync();
        panel.CommitMessage = "m";
        Assert.True(panel.CanCommit);
        panel.Changes[0].IsSelected = false;
        panel.NotifySelectionChanged();
        Assert.False(panel.CanCommit);
    }

    // ---------- fallimenti: mai eccezioni fino all'interfaccia, sempre pulsanti di nuovo attivi ----------

    [Fact]
    public async Task Conflict_ShowsAnErrorWithTheFileName_AndTheProjectIsIntact()
    {
        _lab.Commit(_a, "A", ("b.txt", "da A\n"));
        _lab.Push(_a);
        var mine = _lab.Commit(_b, "B", ("b.txt", "da B\n"));
        var panel = PanelFor(_b);
        await panel.RefreshAsync();

        await panel.SyncAsync();

        Assert.True(panel.HasError);
        Assert.Contains("b.txt", panel.ErrorMessage);
        Assert.False(panel.IsBusy);
        Assert.True(panel.CanSync);
        Assert.Equal(mine, GitLab.Head(_b));
        Assert.False(GitLab.HasConflictMarkers(_b));
    }

    [Fact]
    public async Task ErrorClearsOnTheNextSuccessfulAction()
    {
        _lab.Broker.Handler = (_, _) => throw new GitAccessDeniedException("Permessi insufficienti.");
        var panel = PanelFor(_b);
        await panel.RefreshAsync();
        await panel.FetchAsync();
        Assert.Equal("Permessi insufficienti.", panel.ErrorMessage);

        _lab.Broker.Handler = null;
        await panel.FetchAsync();
        Assert.False(panel.HasError);
    }

    [Theory]
    [MemberData(nameof(UnexpectedFailures))]
    public async Task AnyFailureFromBrokerOrNetwork_BecomesAMessage_NeverAnException(Exception failure)
    {
        _lab.Broker.Handler = (_, _) => throw failure;
        var panel = PanelFor(_b);
        await panel.RefreshAsync();

        await panel.FetchAsync();
        await panel.SyncAsync();
        await panel.PullAsync();
        await panel.PushAsync();

        Assert.True(panel.HasError);
        Assert.False(string.IsNullOrWhiteSpace(panel.ErrorMessage));
        Assert.False(panel.IsBusy);
        Assert.True(panel.CanRefresh);
    }

    public static IEnumerable<object[]> UnexpectedFailures()
    {
        yield return [new HttpRequestException("rete assente")];
        yield return [new TaskCanceledException("timeout")];
        yield return [new OperationCanceledException()];
        yield return [new System.Text.Json.JsonException("json")];
        yield return [new IOException("disco")];
        yield return [new UnauthorizedAccessException("accesso negato")];
        yield return [new InvalidOperationException("bug imprevisto")];
        yield return [new ArgumentException("argomento")];
        yield return [new NotSupportedException("non supportato")];
        yield return [new GitAccessDeniedException("permessi")];
        yield return [new Authentication.AuthenticationException("sessione scaduta")];
    }

    [Fact]
    public async Task RpgMakerRunning_BlocksSyncBeforeTouchingTheNetworkOrFiles()
    {
        _lab.Commit(_a, "A", ("b.txt", "da A\n"));
        _lab.Push(_a);
        _rpgMakerRunning = true;
        var panel = PanelFor(_b);
        await panel.RefreshAsync();
        var head = GitLab.Head(_b);

        await panel.SyncAsync();

        Assert.Contains("RPG Maker", panel.ErrorMessage);
        Assert.Equal(head, GitLab.Head(_b));
        Assert.Empty(_lab.Broker.Requests);

        _rpgMakerRunning = false;
        await panel.SyncAsync();
        Assert.False(panel.HasError, panel.ErrorMessage);
        Assert.Equal(GitLab.Head(_a), GitLab.Head(_b));
    }

    [Fact]
    public async Task SignedOut_CommitAndSyncAskToSignIn_WithoutAnyChange()
    {
        _identity = null;
        GitLab.WriteFile(_a, "b.txt", "x\n");
        var panel = PanelFor(_a);
        await panel.RefreshAsync();
        panel.CommitMessage = "m";

        await panel.CommitAsync();
        Assert.Contains("Accedi", panel.ErrorMessage);
        await panel.SyncAsync();
        Assert.Contains("Accedi", panel.ErrorMessage);
        Assert.Single(panel.Changes);
    }

    [Fact]
    public async Task FolderThatIsNotARepository_ShowsTheEmptyStateAndDisablesEverything()
    {
        var plain = Path.Combine(_lab.Root, "plain");
        Directory.CreateDirectory(plain);
        var panel = PanelFor(plain);
        await panel.RefreshAsync();

        Assert.True(panel.IsNotRepository);
        Assert.False(panel.CanSync);
        Assert.False(panel.CanFetch);
        Assert.False(panel.CanCommit);
        Assert.False(panel.HasError);
    }

    [Fact]
    public async Task ConflictedFilesCannotBeSelectedOrCommitted_AndBlockSync()
    {
        _lab.Commit(_a, "A", ("b.txt", "da A\n"));
        _lab.Push(_a);
        _lab.Commit(_b, "B", ("b.txt", "da B\n"));
        _lab.Fetch(_b);
        using (var repo = new LibGit2Sharp.Repository(_b))
        {
            repo.Merge(repo.Head.TrackedBranch.Tip, GitLab.Sig, new LibGit2Sharp.MergeOptions { FileConflictStrategy = LibGit2Sharp.CheckoutFileConflictStrategy.Merge });
        }

        var panel = PanelFor(_b);
        await panel.RefreshAsync();

        var row = panel.Changes.Single(c => c.Path == "b.txt");
        Assert.True(row.IsConflicted);
        Assert.False(row.IsSelected);
        Assert.False(row.CanSelect);
        panel.CommitMessage = "m";
        Assert.False(panel.CanCommit);
        Assert.False(panel.CanSync);
    }

    // ---------- coerenza dell'interfaccia ----------

    [Fact]
    public async Task DoubleClick_WhileBusy_RunsTheOperationOnlyOnce()
    {
        var gate = new TaskCompletionSource();
        _lab.Broker.Handler = async (repo, level) =>
        {
            await gate.Task;
            return new GitAccessGrant("t", DateTimeOffset.UtcNow.AddHours(1), repo, level);
        };
        var panel = PanelFor(_b);
        await panel.RefreshAsync();

        var first = panel.SyncAsync();
        Assert.True(panel.IsBusy);
        Assert.False(panel.CanSync);
        Assert.False(panel.CanRefresh);
        await panel.SyncAsync();  // secondo clic mentre il primo è in corso: ignorato
        await panel.FetchAsync(); // anche un'altra azione
        gate.SetResult();
        await first;

        Assert.Single(_lab.Broker.Requests.Where(r => r.Level == GitAccessLevel.Read));
        Assert.False(panel.IsBusy);
        Assert.True(panel.CanSync);
    }

    [Fact]
    public async Task PropertyChanged_FiresForEverythingTheViewBindsTo()
    {
        var raised = new HashSet<string>();
        var panel = PanelFor(_a);
        ((INotifyPropertyChanged)panel).PropertyChanged += (_, e) => raised.Add(e.PropertyName!);
        GitLab.WriteFile(_a, "b.txt", "x\n");

        await panel.RefreshAsync();
        panel.CommitMessage = "m";
        await panel.CommitAsync();

        foreach (var name in new[]
        {
            nameof(GitPanelModel.IsBusy), nameof(GitPanelModel.CanCommit), nameof(GitPanelModel.CanSync),
            nameof(GitPanelModel.CanFetch), nameof(GitPanelModel.CanRefresh), nameof(GitPanelModel.BranchLabel),
            nameof(GitPanelModel.RemoteLabel), nameof(GitPanelModel.SyncLabel), nameof(GitPanelModel.StatusMessage),
            nameof(GitPanelModel.ErrorMessage), nameof(GitPanelModel.HasError), nameof(GitPanelModel.CommitMessage),
            nameof(GitPanelModel.IsRepository),
        })
        {
            Assert.Contains(name, raised);
        }
    }

    [Fact]
    public async Task Labels_DescribeBranchRemoteAndCounters()
    {
        _lab.Commit(_a, "A", ("c.txt", "x\n"));
        var panel = PanelFor(_a);
        await panel.RefreshAsync();

        Assert.StartsWith("Branch: ", panel.BranchLabel);
        Assert.Equal(_lab.Origin, panel.RemoteLabel);
        Assert.Equal("1 da inviare · 0 da scaricare", panel.SyncLabel);
        Assert.Contains(panel.History, h => h.MessageShort == "A");
    }

    [Fact]
    public async Task DetachedHead_ShowsAReadableLabel_AndCommitExplainsWhy()
    {
        using (var repo = new LibGit2Sharp.Repository(_a))
        {
            LibGit2Sharp.Commands.Checkout(repo, repo.Head.Tip);
        }

        GitLab.WriteFile(_a, "b.txt", "x\n");
        var panel = PanelFor(_a);
        await panel.RefreshAsync();
        Assert.Contains("HEAD staccato", panel.BranchLabel);

        panel.CommitMessage = "m";
        await panel.CommitAsync();
        Assert.True(panel.HasError);
        Assert.Contains("HEAD staccato", panel.ErrorMessage);
    }

    private sealed class Rpg(Func<bool> running) : IRpgMakerProcessProvider
    {
        public bool IsRpgMakerRunning() => running();
    }
}
