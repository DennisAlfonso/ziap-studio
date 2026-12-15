using System.ComponentModel;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Combat;
using ZiapStudio.Services.Fusion.Combat;

namespace ZiapStudio.ViewModels;

/// <summary>
/// Workspace Classi. Legge e scrive dallo store condiviso: una modifica fatta in un'altra vista (Arsenale, tabelle)
/// o lo sblocco di una baseline lo aggiornano senza dipendere da quel ViewModel, e viceversa.
/// </summary>
public sealed class ClassWorkspaceViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly Func<Task<FusionClassWorkspaceDocument>> _reload;
    private readonly CombatDocumentStore _store;
    private readonly CombatEditService _editor;
    private FusionClassWorkspaceDocument _document;
    private bool _reloading;
    private bool _reloadRequested;

    public ClassWorkspaceViewModel(FusionClassWorkspaceDocument document, Func<Task<FusionClassWorkspaceDocument>> reload, CombatDocumentStore store)
    {
        _document = document;
        _reload = reload;
        _store = store;
        _editor = new CombatEditService(store);
        _store.Changed += StoreChanged;
        _store.Baselines.Changed += BaselinesChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CombatWorkspace Workspace => _document.Workspace;

    // ---- Modifica ------------------------------------------------------------------------------------

    public bool IsDirty => _store.PendingSessions.Count > 0;

    public bool CanUndo => _store.CanUndoLast;

    public bool CanRedo => _store.CanRedoLast;

    public bool Undo() => _store.UndoLast();

    public bool Redo() => _store.RedoLast();

    /// <summary>Stato dell'editing per la pagina: file con modifiche non salvate e Annulla/Ripeti condivisi.</summary>
    public object Editor => new
    {
        dirty = IsDirty,
        files = _store.PendingSessions.Select(session => Path.GetFileName(session.SourceSnapshot.SourcePath)).Distinct().Order().ToArray(),
        canUndo = CanUndo,
        canRedo = CanRedo,
        undoLabel = _store.LastGestureLabel,
        redoLabel = _store.NextRedoLabel,
    };

    public Task<CombatPlan> PlanAsync(IReadOnlyList<CombatChange> changes) => _editor.PlanAsync(Workspace, changes);

    public Task<CombatPlan> ApplyAsync(IReadOnlyList<CombatChange> changes, string label) => _editor.ApplyAsync(Workspace, changes, label);

    /// <summary>Salva tutte le sessioni con modifiche, con il salvataggio coordinato dello store. Non c'è salvataggio automatico.</summary>
    public Task<CombatSaveResult> SaveAsync() => _store.SaveAllAsync();

    /// <summary>Protezione facoltativa scelta dal Game Designer. Vale fino alla disattivazione o alla chiusura del progetto.</summary>
    public void Protect(IEnumerable<string> baselines) => _store.Baselines.Protect(baselines);

    public void Unprotect(IEnumerable<string>? baselines = null) => _store.Baselines.Unprotect(baselines);

    public async Task ReloadAsync()
    {
        // Store notifications can overlap while Apply/Undo/Redo/Save refresh the catalog.
        // Keep a pending refresh so the last disk/memory coefficients are never dropped.
        if (_reloading) { _reloadRequested = true; return; }
        _reloading = true;
        try
        {
            do
            {
                _reloadRequested = false;
                _document = await _reload();
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Workspace)));
            } while (_reloadRequested);
        }
        finally
        {
            _reloading = false;
        }
    }

    private async void StoreChanged(object? sender, CombatStoreChange change)
    {
        Raise();
        await SafeReloadAsync();
    }

    private void Raise()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDirty)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanUndo)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanRedo)));
    }

    private async void BaselinesChanged(object? sender, EventArgs args) => await SafeReloadAsync();

    private async Task SafeReloadAsync()
    {
        try { await ReloadAsync(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or ZiapStudio.Services.Documents.DocumentLoadException or InvalidOperationException)
        {
            // La vista resta com'era; "Rileggi" mostra l'errore.
        }
    }

    public void Dispose()
    {
        _store.Changed -= StoreChanged;
        _store.Baselines.Changed -= BaselinesChanged;
        _editor.Dispose();
    }
}
