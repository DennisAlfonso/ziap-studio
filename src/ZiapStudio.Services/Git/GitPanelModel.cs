using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Diagnostics;

namespace ZiapStudio.Services.Git;

public sealed class GitChangeRow
{
    public GitChangeRow(GitFileChange change)
    {
        Change = change;
        IsConflicted = change.Kind == GitChangeKind.Conflicted;
        (Letter, KindLabel) = change.Kind switch
        {
            GitChangeKind.Added => ("A", "Nuovo, già preparato"),
            GitChangeKind.Deleted => ("D", "Cancellato"),
            GitChangeKind.Renamed => ("R", "Rinominato"),
            GitChangeKind.Untracked => ("U", "Non tracciato: Git non lo conosce ancora"),
            GitChangeKind.Conflicted => ("!", "Conflitto: da risolvere"),
            _ => ("M", "Modificato"),
        };
    }

    public GitFileChange Change { get; }
    public string Path => Change.Path;
    public string FileName => System.IO.Path.GetFileName(Change.Path);
    public string Folder => System.IO.Path.GetDirectoryName(Change.Path)?.Replace('\\', '/') ?? string.Empty;
    public string Letter { get; }
    public string KindLabel { get; }
    public string Help => Change.OldPath is null ? $"{Path}\n{KindLabel}" : $"{Change.OldPath} → {Path}\n{KindLabel}";
    public bool IsStaged => Change.IsStaged;
    public bool IsUnstaged => !Change.IsStaged;
    public bool IsConflicted { get; }
    public bool CanStage => IsUnstaged && !IsConflicted;
    public bool CanDiscard => IsUnstaged && !IsConflicted;
    public bool CanIgnore => Change.Kind == GitChangeKind.Untracked;
    public bool IsYellow => Letter is "M" or "R";
    public bool IsBlue => Letter == "U";
    public bool IsRed => Letter is "D" or "!";
    public bool IsGreen => Letter == "A";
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

    /// <summary>Modifiche non ancora preparate per il commit (compresi file non tracciati e conflitti).</summary>
    public ObservableCollection<GitChangeRow> Changes { get; } = [];

    /// <summary>Modifiche preparate (in staging): sono quelle che entrano nel prossimo commit.</summary>
    public ObservableCollection<GitChangeRow> StagedChanges { get; } = [];

    public ObservableCollection<GitGraphRow> Graph { get; } = [];

    public string ProjectRoot => _projectRoot;

    public string RepositoryName => string.IsNullOrWhiteSpace(_status.RemoteUrl)
        ? System.IO.Path.GetFileName(_projectRoot.TrimEnd('\\', '/'))
        : _status.RemoteUrl!.TrimEnd('/').Split('/')[^1].Replace(".git", string.Empty, StringComparison.OrdinalIgnoreCase);

    public string BranchName => _status.BranchName ?? "HEAD staccato";

    public bool HasStaged => StagedChanges.Count > 0;

    public bool HasChanges => Changes.Count > 0;

    public bool HasNoFiles => Changes.Count == 0 && StagedChanges.Count == 0;

    public string StagedHeader => $"Pronti per il commit ({StagedChanges.Count})";

    public string ChangesHeader => $"Modifiche ({Changes.Count})";

    public string PullCount => _status.BehindBy > 0 ? _status.BehindBy.ToString() : string.Empty;

    public string PushCount => _status.AheadBy > 0 ? _status.AheadBy.ToString() : string.Empty;

    /// <summary>Ci sono commit sia da inviare sia da scaricare: il pull semplice non basta.</summary>
    public bool IsDiverged => _status.AheadBy > 0 && _status.BehindBy > 0;

    /// <summary>Senza file preparati il commit li include tutti: l'interfaccia chiede conferma.</summary>
    public bool CommitsEverything => !HasStaged && HasChanges;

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

    public bool CanPrepareRemoteReset => CanPull && _status.AheadBy > 0 && HasNoFiles;

    public bool HasRemoteResetPreview => _remoteResetPreview is not null;

    public bool CanApplyRemoteReset => !_isBusy && HasRemoteResetPreview;

    public string RemoteResetHint => !HasNoFiles
        ? "Per usare la versione remota, prima salva in un commit o sposta al sicuro tutti i file in attesa."
        : "Se i tuoi commit locali non servono, puoi usare la versione remota. Prima viene creato un branch di sicurezza recuperabile; nessun invio al server.";

    public string RemoteResetConfirmation => _remoteResetPreview is not { } preview ? string.Empty :
        $"Verranno rimossi da questo branch {preview.LocalCommitCount} commit locali e scaricati {preview.IncomingCommitCount} commit remoti. " +
        "I file tracciati saranno sostituiti con quelli della versione remota. I commit locali resteranno in un branch di sicurezza.\n\n" +
        string.Join("\n", preview.LocalCommits.Select(c => $"{c.Sha[..7]} · {c.MessageShort} · {c.AuthorName}")) +
        $"\n\nDestinazione: {preview.RemoteBranch} · {preview.RemoteSha[..7]}.";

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
            OnPropertyChanged(nameof(CanAmend));
            OnPropertyChanged(nameof(CanUseCommitButton));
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

    private bool HasConflicts => Changes.Any(c => c.IsConflicted);

    public bool CanCommit => !_isBusy && _status.IsRepository && _status.BranchName is not null &&
        !HasConflicts && _commitMessage.Trim().Length > 0 && !HasNoFiles;

    /// <summary>Si può correggere solo un commit non ancora inviato.</summary>
    public bool CanAmend => CanPull && _status.AheadBy > 0 && LastCommitSha.Length > 0 &&
        (!HasNoFiles || _commitMessage.Trim().Length > 0);

    public bool CanUseCommitButton => CanCommit || CanAmend;

    public bool CanEditFiles => !_isBusy && _status.IsRepository;

    public bool CanRefresh => !_isBusy;

    public bool CanFetch => !_isBusy && _status.IsRepository;

    public bool CanPull => CanFetch && _status.BranchName is not null && !HasConflicts;

    public bool CanMerge => CanPull && _status.BehindBy > 0;

    public bool CanUndoLastCommit => CanPull && _status.AheadBy > 0 && LastCommitSha.Length > 0;

    public bool CanSync => !_isBusy && _status.IsRepository && !HasConflicts;

    public bool CanPush => !_isBusy && _status.IsRepository && _status.AheadBy > 0;

    public Task RefreshAsync() => RunAsync(null, ReloadAsync);

    /// <summary>Rilegge file e cronologia senza cancellare messaggi o anteprime (la finestra torna in primo piano).</summary>
    public async Task RefreshQuietlyAsync()
    {
        if (_isBusy) return;
        SetBusy(true);
        try
        {
            await ReloadAsync();
        }
        catch (Exception exception)
        {
            StudioDiagnostics.WriteException(exception, "Git.RefreshQuietly");
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Il file com'è nell'ultimo commit, o null se non esisteva.</summary>
    public Task<byte[]?> ReadHeadAsync(GitChangeRow row) =>
        Task.Run(() => _repository.GetFileVersions(_projectRoot, row.Change with { IsStaged = true }).Before);

    public Task CommitAsync() => RunAsync(null, async () =>
    {
        var sha = await CommitCoreAsync();
        _statusMessage = $"Commit {Short(sha)} creato. Premi Invia (push) per pubblicarlo.";
    });

    public Task CommitAndPushAsync() => RunAsync(null, async () =>
    {
        var sha = await CommitCoreAsync();
        await PushCoreAsync();
        _statusMessage = $"Commit {Short(sha)} creato e inviato.";
    });

    public Task CommitAndSyncAsync() => RunAsync(null, async () =>
    {
        // Verificato prima del commit, per non lasciare l'operazione a metà.
        EnsureRpgMakerClosed();
        var sha = await CommitCoreAsync();
        await PullCoreAsync(allowMerge: true);
        await PushCoreAsync();
        _statusMessage = $"Commit {Short(sha)} creato e progetto sincronizzato.";
    });

    public Task AmendAsync() => RunAsync(null, async () =>
    {
        var identity = RequireIdentity();
        var sha = await _sync.AmendAsync(_projectRoot, LastCommitSha, _commitMessage, identity, CommitsEverything);
        ClearCommitMessage();
        await ReloadAsync();
        _statusMessage = $"Ultimo commit aggiornato ({Short(sha)}). Premi Invia (push) per pubblicarlo.";
    });

    public Task StageAsync(params GitChangeRow[] rows) =>
        FileOperationAsync(rows.Where(r => r.CanStage), paths => _sync.Stage(_projectRoot, paths));

    public Task StageAllAsync() => StageAsync(Changes.ToArray());

    public Task UnstageAsync(params GitChangeRow[] rows) =>
        FileOperationAsync(rows.Where(r => r.IsStaged), paths => _sync.Unstage(_projectRoot, paths));

    public Task UnstageAllAsync() => UnstageAsync(StagedChanges.ToArray());

    /// <summary>removeUntracked elimina i file nuovi: l'interfaccia li manda nel Cestino.</summary>
    public Task DiscardAsync(Action<string> removeUntracked, params GitChangeRow[] rows) =>
        FileOperationAsync(rows.Where(r => r.CanDiscard), paths =>
        {
            EnsureRpgMakerClosed();
            _sync.Discard(_projectRoot, paths, removeUntracked);
        });

    public Task IgnoreAsync(GitChangeRow row) =>
        FileOperationAsync(row.CanIgnore ? [row] : [], paths => _sync.Ignore(_projectRoot, paths[0]));

    public Task<GitFileVersions> ReadVersionsAsync(GitChangeRow row) =>
        Task.Run(() => _repository.GetFileVersions(_projectRoot, row.Change));

    private Task FileOperationAsync(IEnumerable<GitChangeRow> rows, Action<IReadOnlyList<string>> operation,
        [CallerMemberName] string operationName = "")
    {
        // Un file rinominato occupa due percorsi: vanno trattati insieme.
        var paths = rows.SelectMany(r => r.Change.OldPath is null ? [r.Path] : new[] { r.Change.OldPath, r.Path })
            .Distinct(StringComparer.Ordinal).ToList();
        if (paths.Count == 0) return Task.CompletedTask;
        return RunAsync(null, async () =>
        {
            await Task.Run(() => operation(paths));
            await ReloadAsync();
        }, operationName);
    }

    private async Task<string> CommitCoreAsync()
    {
        if (HasNoFiles) throw new GitOperationException("Non ci sono modifiche da committare.");
        var identity = RequireIdentity();
        var message = _commitMessage;
        var everything = CommitsEverything;
        var sha = await Task.Run(() => everything
            ? _sync.Commit(_projectRoot, message, identity)
            : _sync.CommitStaged(_projectRoot, message, identity));
        ClearCommitMessage();
        await ReloadAsync();
        return sha;
    }

    private void ClearCommitMessage()
    {
        _commitMessage = string.Empty;
        OnPropertyChanged(nameof(CommitMessage));
    }

    private static string Short(string sha) => sha.Length > 7 ? sha[..7] : sha;

    public Task FetchAsync() => RunAsync(null, async () =>
    {
        var skipped = await _sync.FetchAsync(_projectRoot);
        await ReloadAsync();
        _statusMessage = skipped.Count == 0
            ? "Controllo completato."
            : "Controllo completato. Remoti non controllati: " + string.Join(", ", skipped) + ".";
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

        if (!HasNoFiles)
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
        var (status, history, incoming, graph) = await Task.Run(() =>
            (_repository.GetStatus(_projectRoot), _repository.GetHistory(_projectRoot, 30),
                _repository.GetIncomingHistory(_projectRoot, 30), GitGraphLayout.Build(_repository.GetGraph(_projectRoot, 200))));
        _status = status;
        Changes.Clear();
        StagedChanges.Clear();
        foreach (var change in status.Changes.OrderBy(c => c.Path, StringComparer.Ordinal))
        {
            (change.IsStaged ? StagedChanges : Changes).Add(new GitChangeRow(change));
        }

        History.Clear();
        foreach (var commit in history)
        {
            History.Add(commit);
        }
        IncomingHistory.Clear();
        foreach (var commit in incoming) IncomingHistory.Add(commit);
        Graph.Clear();
        foreach (var row in graph) Graph.Add(row);

        foreach (var name in new[]
        {
            nameof(IsRepository), nameof(IsNotRepository), nameof(BranchLabel), nameof(RemoteLabel),
            nameof(SyncLabel), nameof(LastCommitSha), nameof(LastCommitMessage), nameof(UndoCommitHint),
            nameof(IncomingLabel), nameof(RemoteResetHint), nameof(RepositoryName), nameof(BranchName),
            nameof(HasStaged), nameof(HasChanges), nameof(HasNoFiles), nameof(StagedHeader),
            nameof(ChangesHeader), nameof(CommitsEverything), nameof(PullCount), nameof(PushCount), nameof(IsDiverged),
        })
        {
            OnPropertyChanged(name);
        }
    }

    private void SetBusy(bool value)
    {
        _isBusy = value;
        foreach (var name in new[]
        {
            nameof(IsBusy), nameof(CanRefresh), nameof(CanCommit), nameof(CanAmend), nameof(CanUseCommitButton),
            nameof(CanEditFiles), nameof(CanFetch), nameof(CanPull), nameof(CanPush), nameof(CanSync),
            nameof(CanMerge), nameof(CanUndoLastCommit), nameof(UndoCommitHint),
            nameof(CanPrepareRemoteReset), nameof(CanApplyRemoteReset),
        })
        {
            OnPropertyChanged(name);
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
