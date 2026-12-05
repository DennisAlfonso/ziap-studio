using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Git;

public sealed class GitChangeRow
{
    public GitChangeRow(GitFileChange change)
    {
        Path = change.Path;
        IsStaged = change.IsStaged;
        KindLabel = change.Kind switch
        {
            GitChangeKind.Added => "Nuovo",
            GitChangeKind.Modified => "Modificato",
            GitChangeKind.Deleted => "Eliminato",
            GitChangeKind.Renamed => "Rinominato",
            GitChangeKind.Untracked => "Non tracciato",
            GitChangeKind.Conflicted => "Conflitto",
            _ => "Modificato",
        };
        IsConflicted = change.Kind == GitChangeKind.Conflicted;
        IsSelected = !IsConflicted;
    }

    public string Path { get; }

    public string KindLabel { get; }

    public bool IsStaged { get; }

    public bool IsConflicted { get; }

    public bool CanSelect => !IsConflicted;

    public bool IsSelected { get; set; }
}

/// <summary>Stato e azioni del pannello Git: nessuna dipendenza dalla UI, quindi testabile.</summary>
public sealed class GitPanelModel : INotifyPropertyChanged
{
    private readonly IGitRepositoryService _repository;
    private readonly IGitSyncService _sync;
    private readonly IRpgMakerProcessProvider _rpgMaker;
    private readonly Func<GitIdentity?> _identity;
    private readonly string _projectRoot;
    private GitRepositoryStatus _status = GitRepositoryStatus.NotARepository;
    private bool _isBusy;
    private string _commitMessage = string.Empty;
    private string _statusMessage = string.Empty;
    private string _errorMessage = string.Empty;

    public GitPanelModel(
        IGitRepositoryService repository,
        IGitSyncService sync,
        IRpgMakerProcessProvider rpgMaker,
        Func<GitIdentity?> identity,
        string projectRoot)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _sync = sync ?? throw new ArgumentNullException(nameof(sync));
        _rpgMaker = rpgMaker ?? throw new ArgumentNullException(nameof(rpgMaker));
        _identity = identity ?? throw new ArgumentNullException(nameof(identity));
        _projectRoot = projectRoot ?? throw new ArgumentNullException(nameof(projectRoot));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<GitChangeRow> Changes { get; } = [];

    public ObservableCollection<GitCommitSummary> History { get; } = [];

    public bool IsRepository => _status.IsRepository;

    public bool IsNotRepository => !_status.IsRepository;

    public bool IsBusy => _isBusy;

    public string StatusMessage => _statusMessage;

    public string ErrorMessage => _errorMessage;

    public bool HasError => _errorMessage.Length > 0;

    public string CommitMessage
    {
        get => _commitMessage;
        set
        {
            if (_commitMessage == value) return;
            _commitMessage = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanCommit));
        }
    }

    public string BranchLabel => _status.IsRepository
        ? $"Branch: {_status.BranchName ?? "(HEAD staccato)"}"
        : "Questa cartella non è un repository Git.";

    public string RemoteLabel => string.IsNullOrWhiteSpace(_status.RemoteUrl)
        ? "Nessun remote 'origin'."
        : _status.RemoteUrl!;

    public string SyncLabel => !_status.IsRepository
        ? string.Empty
        : $"{_status.AheadBy} da inviare · {_status.BehindBy} da scaricare";

    public bool CanCommit => !_isBusy && _status.IsRepository &&
        _commitMessage.Trim().Length > 0 && Changes.Any(c => c.IsSelected && !c.IsConflicted);

    public bool CanRefresh => !_isBusy;

    public bool CanFetch => !_isBusy && _status.IsRepository;

    public bool CanPull => !_isBusy && _status.IsRepository && Changes.All(c => !c.IsConflicted);

    public bool CanSync => !_isBusy && _status.IsRepository && Changes.All(c => !c.IsConflicted);

    public bool CanPush => !_isBusy && _status.IsRepository && _status.AheadBy > 0;

    public Task RefreshAsync() => RunAsync(null, ReloadAsync);

    public Task CommitAsync() => RunAsync("Commit creato.", async () =>
    {
        var identity = RequireIdentity();
        var paths = Changes.Where(c => c.IsSelected && !c.IsConflicted).Select(c => c.Path).ToList();
        var message = _commitMessage;
        var sha = await Task.Run(() => _sync.Commit(_projectRoot, message, identity, paths));
        _commitMessage = string.Empty;
        OnPropertyChanged(nameof(CommitMessage));
        await ReloadAsync();
        _statusMessage = $"Commit {sha[..7]} creato. Premi Sincronizza per inviarlo.";
    });

    public Task FetchAsync() => RunAsync("Controllo completato.", async () =>
    {
        await _sync.FetchAsync(_projectRoot);
        await ReloadAsync();
    });

    public Task PullAsync() => RunAsync(null, PullCoreAsync);

    public Task PushAsync() => RunAsync("Modifiche inviate.", PushCoreAsync);

    /// <summary>Scarica le novità delle altre persone e poi invia i propri commit: l'unica azione che serve di solito.</summary>
    public Task SyncAsync() => RunAsync(null, async () =>
    {
        await PullCoreAsync();
        if (_status.AheadBy > 0)
        {
            await PushCoreAsync();
            _statusMessage = "Sincronizzato: novità scaricate e modifiche inviate.";
        }
        else if (_statusMessage.Length == 0)
        {
            _statusMessage = "Sincronizzato.";
        }

        if (Changes.Count > 0)
        {
            _statusMessage += " Hai ancora modifiche locali non committate.";
        }
    });

    private async Task PullCoreAsync()
    {
        if (_rpgMaker.IsRpgMakerRunning())
        {
            throw new GitOperationException(
                "Chiudi RPG Maker prima di scaricare: l'aggiornamento riscrive i file del progetto.");
        }

        var outcome = await _sync.PullAsync(_projectRoot, RequireIdentity());
        await ReloadAsync();
        _statusMessage = outcome switch
        {
            GitPullOutcome.UpToDate => "Il progetto è già aggiornato.",
            GitPullOutcome.FastForwarded => "Progetto aggiornato con le modifiche delle altre persone.",
            _ => "Le tue modifiche e quelle delle altre persone sono state unite automaticamente.",
        };
    }

    private async Task PushCoreAsync()
    {
        await _sync.PushAsync(_projectRoot);
        await ReloadAsync();
    }

    private GitIdentity RequireIdentity() =>
        _identity() ?? throw new GitOperationException("Accedi con myZenkai per usare Git.");

    private async Task RunAsync(string? successMessage, Func<Task> operation)
    {
        if (_isBusy) return;
        SetBusy(true);
        _errorMessage = string.Empty;
        _statusMessage = string.Empty;
        try
        {
            await operation();
            if (successMessage is not null && _statusMessage.Length == 0)
            {
                _statusMessage = successMessage;
            }
        }
        catch (Exception exception) when (exception is GitOperationException or GitAccessDeniedException)
        {
            _errorMessage = exception.Message;
        }
        catch (Exception exception) when (exception is LibGit2Sharp.LibGit2SharpException or IOException or HttpRequestException)
        {
            _errorMessage = "Operazione Git non riuscita. Riprova o controlla la connessione.";
        }
        finally
        {
            SetBusy(false);
            OnPropertyChanged(nameof(StatusMessage));
            OnPropertyChanged(nameof(ErrorMessage));
            OnPropertyChanged(nameof(HasError));
        }
    }

    private async Task ReloadAsync()
    {
        // Lettura di stato e cronologia su un thread di lavoro: su un progetto grande può richiedere secondi.
        var (status, history) = await Task.Run(() =>
            (_repository.GetStatus(_projectRoot), _repository.GetHistory(_projectRoot, 30)));
        _status = status;
        Changes.Clear();
        foreach (var change in status.Changes)
        {
            Changes.Add(new GitChangeRow(change));
        }

        History.Clear();
        foreach (var commit in history)
        {
            History.Add(commit);
        }

        foreach (var name in new[]
        {
            nameof(IsRepository), nameof(IsNotRepository), nameof(BranchLabel), nameof(RemoteLabel),
            nameof(SyncLabel),
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>Da chiamare quando l'utente cambia la selezione dei file.</summary>
    public void NotifySelectionChanged() => OnPropertyChanged(nameof(CanCommit));

    private void SetBusy(bool value)
    {
        _isBusy = value;
        foreach (var name in new[]
        {
            nameof(IsBusy), nameof(CanRefresh), nameof(CanCommit), nameof(CanFetch), nameof(CanPull), nameof(CanPush), nameof(CanSync),
        })
        {
            OnPropertyChanged(name);
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
