using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Diagnostics;

namespace ZiapStudio.Services.Git;

public sealed class GitChangeRow : INotifyPropertyChanged
{
    private bool _isSelected;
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

    public bool IsStaged { get; internal set; }

    public bool HasUnstagedChanges { get; internal set; }

    public string StagingLabel => IsStaged
        ? HasUnstagedChanges ? "In staging + altre modifiche" : "In staging"
        : "Da preparare";

    public bool IsConflicted { get; }

    public bool CanSelect => !IsConflicted;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            value &= CanSelect;
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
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
    private GitRemoteResetPreview? _remoteResetPreview;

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

    public ObservableCollection<GitCommitSummary> IncomingHistory { get; } = [];

    public string IncomingLabel => _status.BehindBy > 0
        ? $"Commit in arrivo: {_status.BehindBy} (mostrati fino a 30)"
        : "Nessun commit in arrivo nell'ultimo controllo. Usa Controlla (fetch) per verificare.";

    public bool IsRepository => _status.IsRepository;

    public bool IsNotRepository => !_status.IsRepository;

    public bool IsBusy => _isBusy;

    public string StatusMessage => _statusMessage;

    public string ErrorMessage => _errorMessage;

    public bool HasError => _errorMessage.Length > 0;

    public bool CanPrepareRemoteReset => CanPull && _status.AheadBy > 0 && Changes.Count == 0;

    public bool HasRemoteResetPreview => _remoteResetPreview is not null;

    public bool CanApplyRemoteReset => !_isBusy && HasRemoteResetPreview;

    public string RemoteResetHint => Changes.Count > 0
        ? "Per usare la versione remota, prima salva in un commit o sposta al sicuro tutti i file in attesa."
        : "Se i tuoi commit locali non servono, puoi usare la versione remota. Prima viene creato un branch di sicurezza recuperabile; nessun invio al server.";

    public string RemoteResetConfirmation => _remoteResetPreview is not { } preview ? string.Empty :
        $"Verranno rimossi da questo branch {preview.LocalCommitCount} commit locali e scaricati {preview.IncomingCommitCount} commit remoti. " +
        "I file tracciati saranno sostituiti con quelli della versione remota. I commit locali resteranno in un branch di sicurezza.\n\n" +
        string.Join("\n", preview.LocalCommits.Select(c => $"{c.Sha[..7]} · {c.MessageShort} · {c.AuthorName}")) +
        $"\n\nDestinazione: {preview.RemoteBranch} · {preview.RemoteSha[..7]}.";

    public string SelectionLabel => $"{Changes.Count(c => c.IsSelected && c.CanSelect)} di {Changes.Count} file nel prossimo commit";

    public string LastCommitSha => _status.HeadSha ?? string.Empty;

    public string LastCommitMessage => History.FirstOrDefault(c => c.Sha == LastCommitSha)?.MessageShort ?? string.Empty;

    public string UndoCommitHint => CanUndoLastCommit
        ? "Annulla l'ultimo commit locale e riporta le modifiche tra i file in attesa. Il remoto viene verificato prima dell'annullamento."
        : "Si può annullare solo l'ultimo commit locale non inviato, su un branch che traccia origin.";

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

    public bool CanCommit => !_isBusy && _status.IsRepository && _status.BranchName is not null &&
        Changes.All(c => !c.IsConflicted) &&
        _commitMessage.Trim().Length > 0 && Changes.Any(c => c.IsSelected && !c.IsConflicted);

    public bool CanRefresh => !_isBusy;

    public bool CanFetch => !_isBusy && _status.IsRepository;

    public bool CanPull => CanFetch && _status.BranchName is not null && Changes.All(c => !c.IsConflicted);

    public bool CanMerge => CanPull && _status.BehindBy > 0;

    public bool CanSelectChanges => !_isBusy && Changes.Any(c => c.CanSelect);

    public bool CanUndoLastCommit => CanPull && _status.AheadBy > 0 && LastCommitSha.Length > 0;

    public bool CanSync => !_isBusy && _status.IsRepository && Changes.All(c => !c.IsConflicted);

    public bool CanPush => !_isBusy && _status.IsRepository && _status.AheadBy > 0;

    public Task RefreshAsync() => RunAsync(null, ReloadAsync);

    public Task CommitAsync() => RunAsync("Commit creato.", async () =>
    {
        if (!Changes.Any(c => c.IsSelected && c.CanSelect))
            throw new GitOperationException("Seleziona almeno un file da committare.");
        var identity = RequireIdentity();
        var paths = Changes.Where(c => c.IsSelected && !c.IsConflicted).Select(c => c.Path).Distinct(StringComparer.Ordinal).ToList();
        var message = _commitMessage;
        var sha = await Task.Run(() => _sync.Commit(_projectRoot, message, identity, paths));
        _commitMessage = string.Empty;
        OnPropertyChanged(nameof(CommitMessage));
        await ReloadAsync();
        _statusMessage = $"Commit {sha[..7]} creato. Premi Invia (push) per pubblicarlo.";
    });

    public Task FetchAsync() => RunAsync("Controllo completato.", async () =>
    {
        await _sync.FetchAsync(_projectRoot);
        await ReloadAsync();
    });

    public Task PullAsync() => RunAsync(null, () => PullCoreAsync(allowMerge: false));

    public Task MergeAsync() => RunAsync(null, async () =>
    {
        EnsureRpgMakerClosed();
        var outcome = await _sync.MergeAsync(_projectRoot, RequireIdentity());
        await ReloadAsync();
        _statusMessage = DescribePull(outcome);
    });

    public Task UndoLastCommitAsync(string expectedHeadSha) => RunAsync(null, async () =>
    {
        RequireIdentity();
        var message = await _sync.UndoLastCommitAsync(_projectRoot, expectedHeadSha);
        if (string.IsNullOrWhiteSpace(_commitMessage)) CommitMessage = message;
        await ReloadAsync();
        _statusMessage = "Ultimo commit annullato. File e modifiche conservati; puoi correggerli e creare un nuovo commit.";
    });

    public Task PushAsync() => RunAsync("Modifiche inviate.", PushCoreAsync);

    public Task PrepareRemoteResetAsync() => RunAsync(null, async () =>
    {
        EnsureRpgMakerClosed();
        RequireIdentity();
        var preview = await _sync.PreviewRemoteResetAsync(_projectRoot);
        await ReloadAsync();
        _remoteResetPreview = preview;
        NotifyRemoteResetChanged();
        _statusMessage = "Controlla i commit da scartare e conferma solo se non ti servono.";
    });

    public Task ApplyRemoteResetAsync()
    {
        // RunAsync invalida l'anteprima all'avvio: si conserva solo quella confermata.
        var preview = _remoteResetPreview;
        return RunAsync(null, async () =>
        {
            if (preview is null) throw new GitOperationException("Prepara prima l'anteprima dell'allineamento al remoto.");
            EnsureRpgMakerClosed();
            RequireIdentity();
            var result = await _sync.ResetToRemoteAsync(_projectRoot, preview);
            await ReloadAsync();
            _statusMessage = $"Progetto allineato alla versione remota. Nessun push eseguito. Commit locali conservati nel branch {result.BackupBranch}.";
        });
    }

    public void CancelRemoteReset()
    {
        if (_isBusy) return;
        _remoteResetPreview = null;
        NotifyRemoteResetChanged();
    }

    private void NotifyRemoteResetChanged()
    {
        foreach (var name in new[] { nameof(HasRemoteResetPreview), nameof(CanApplyRemoteReset), nameof(RemoteResetConfirmation) })
            OnPropertyChanged(name);
    }

    /// <summary>Comando combinato avanzato: fetch, eventuale merge e push.</summary>
    public Task SyncAsync() => RunAsync(null, async () =>
    {
        await PullCoreAsync(allowMerge: true);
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

    private void EnsureRpgMakerClosed()
    {
        if (_rpgMaker.IsRpgMakerRunning())
        {
            throw new GitOperationException(
                "Chiudi RPG Maker prima di scaricare o unire: l'aggiornamento riscrive i file del progetto.");
        }
    }

    private async Task PullCoreAsync(bool allowMerge)
    {
        EnsureRpgMakerClosed();
        var identity = RequireIdentity();
        var outcome = allowMerge
            ? await _sync.PullAsync(_projectRoot, identity)
            : await _sync.PullFastForwardAsync(_projectRoot, identity);
        await ReloadAsync();
        _statusMessage = DescribePull(outcome);
    }

    private static string DescribePull(GitPullOutcome outcome) => outcome switch
        {
            GitPullOutcome.UpToDate => "Il progetto è già aggiornato.",
            GitPullOutcome.FastForwarded => "Progetto aggiornato con le modifiche delle altre persone.",
            _ => "Le tue modifiche e quelle delle altre persone sono state unite automaticamente.",
        };

    private async Task PushCoreAsync()
    {
        await _sync.PushAsync(_projectRoot);
        await ReloadAsync();
    }

    private GitIdentity RequireIdentity() =>
        _identity() ?? throw new GitOperationException("Accedi con myZenkai per usare Git.");

    private async Task RunAsync(string? successMessage, Func<Task> operation, [CallerMemberName] string operationName = "")
    {
        if (_isBusy) return;
        StudioDiagnostics.Record($"Git.{operationName}.Start");
        _remoteResetPreview = null;
        NotifyRemoteResetChanged();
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
        catch (Exception exception)
        {
            StudioDiagnostics.WriteException(exception, $"Git.{operationName}");
            // Qualsiasi errore diventa un messaggio: da qui si arriva da pulsanti che non hanno altra protezione.
            _errorMessage = GitErrorMessages.Describe(exception);
            // Un fetch può essere riuscito prima che pull/push/annullamento si fermino.
            // Mostra comunque i contatori e i file reali, conservando l'errore originale.
            try { await ReloadAsync(); } catch { /* Il primo errore resta quello significativo. */ }
        }
        finally
        {
            SetBusy(false);
            OnPropertyChanged(nameof(StatusMessage));
            OnPropertyChanged(nameof(ErrorMessage));
            OnPropertyChanged(nameof(HasError));
            StudioDiagnostics.Record($"Git.{operationName}.End · error={HasError}");
        }
    }

    private async Task ReloadAsync()
    {
        // Lettura di stato e cronologia su un thread di lavoro: su un progetto grande può richiedere secondi.
        var (status, history, incoming) = await Task.Run(() =>
            (_repository.GetStatus(_projectRoot), _repository.GetHistory(_projectRoot, 30), _repository.GetIncomingHistory(_projectRoot, 30)));
        _status = status;
        var selection = Changes.ToDictionary(c => c.Path, c => c.IsSelected, StringComparer.Ordinal);
        foreach (var row in Changes) row.PropertyChanged -= ChangeSelectionChanged;
        Changes.Clear();
        foreach (var group in status.Changes.GroupBy(c => c.Path, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            // Un file può avere modifiche sia in staging sia sul disco: una sola casella,
            // che include nel commit l'intero contenuto corrente del file.
            var change = group.FirstOrDefault(c => c.Kind == GitChangeKind.Conflicted)
                ?? group.FirstOrDefault(c => !c.IsStaged) ?? group.First();
            var row = new GitChangeRow(change)
            {
                IsStaged = group.Any(c => c.IsStaged),
                HasUnstagedChanges = group.Any(c => !c.IsStaged),
            };
            if (selection.TryGetValue(row.Path, out var selected)) row.IsSelected = selected;
            row.PropertyChanged += ChangeSelectionChanged;
            Changes.Add(row);
        }

        History.Clear();
        foreach (var commit in history)
        {
            History.Add(commit);
        }
        IncomingHistory.Clear();
        foreach (var commit in incoming) IncomingHistory.Add(commit);

        foreach (var name in new[]
        {
            nameof(IsRepository), nameof(IsNotRepository), nameof(BranchLabel), nameof(RemoteLabel),
            nameof(SyncLabel), nameof(LastCommitSha), nameof(LastCommitMessage), nameof(UndoCommitHint),
            nameof(SelectionLabel), nameof(IncomingLabel), nameof(RemoteResetHint),
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>Da chiamare quando l'utente cambia la selezione dei file.</summary>
    public void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(CanCommit));
        OnPropertyChanged(nameof(SelectionLabel));
    }

    private void ChangeSelectionChanged(object? sender, PropertyChangedEventArgs e) => NotifySelectionChanged();

    public void SelectAllChanges(bool selected)
    {
        if (_isBusy) return;
        foreach (var row in Changes.Where(c => c.CanSelect)) row.IsSelected = selected;
        NotifySelectionChanged();
    }

    private void SetBusy(bool value)
    {
        _isBusy = value;
        foreach (var name in new[]
        {
            nameof(IsBusy), nameof(CanRefresh), nameof(CanCommit), nameof(CanFetch), nameof(CanPull), nameof(CanPush), nameof(CanSync),
            nameof(CanMerge), nameof(CanUndoLastCommit), nameof(CanSelectChanges), nameof(UndoCommitHint),
            nameof(CanPrepareRemoteReset), nameof(CanApplyRemoteReset),
        })
        {
            OnPropertyChanged(name);
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
