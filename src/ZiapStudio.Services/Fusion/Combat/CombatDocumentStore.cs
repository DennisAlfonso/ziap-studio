using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Combat;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Fusion.Combat;

public sealed record CombatEdit(DocumentEditSession Session, int RecordId, string PropertyPath, JsonNode? Value);

public sealed record CombatGestureInfo(int Id, string Label, string Provenance, IReadOnlyList<string> Files);

public sealed class CombatStoreChange(string kind, IReadOnlyList<string> files) : EventArgs
{
    /// <summary>edit, undo, redo, save, baseline.</summary>
    public string Kind { get; } = kind;
    public IReadOnlyList<string> Files { get; } = files;
}

/// <summary>
/// L'unica sessione di modifica per progetto e file (percorso normalizzato), condivisa da tutte le viste:
/// Arsenale, tabelle database e workspace vedono lo stesso stato, e le modifiche non salvate non si perdono
/// cambiando vista. Raccoglie le modifiche in gesti con provenienza (Annulla/Ripeti per gesto, anche su più
/// file), applica la protezione delle baseline e salva più file con journal e rollback condizionato agli hash.
/// Il salvataggio su più file NON è atomico: è ripristinabile, non transazionale.
/// </summary>
public sealed class CombatDocumentStore(
    FileSystemService fileSystem,
    ProjectWriteCoordinator coordinator,
    DocumentSaveService saveService,
    DocumentValidationService validation,
    JsonTextPatchSerializer serializer,
    DocumentSnapshotService snapshots) : IEditRecorder
{
    private sealed class Entry(DocumentEditSession session) { public DocumentEditSession Session { get; } = session; public int References; }

    private sealed class Gesture(int id, string label, string provenance)
    {
        public int Id { get; } = id;
        public string Label { get; } = label;
        public string Provenance { get; } = provenance;
        public List<(DocumentEditSession Session, int Count)> Items { get; } = [];
        public bool Touches(DocumentEditSession session) => Items.Any(item => item.Session == session);
        public bool TouchesAny(Gesture other) => Items.Any(item => other.Touches(item.Session));
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Gesture> _live = [];
    private readonly List<Gesture> _undone = [];
    private Gesture? _current;
    private int _gestureSequence;
    private string? _root;
    private bool _fusion;
    private string? _contractText;
    private readonly object _writeAuthority = new();
    private readonly object _neverAuthorised = new();

    public CombatBaselineService Baselines { get; } = new();

    public ICombatSaveFault? Fault { get; set; }

    public string? ProjectRoot => _root;

    public bool IsFusionProject => _fusion;

    public event EventHandler<CombatStoreChange>? Changed;

    public IReadOnlyList<DocumentEditSession> Sessions => _entries.Values.Select(entry => entry.Session).ToArray();

    public IReadOnlyList<CombatGestureInfo> Gestures => _live.Select(g => new CombatGestureInfo(g.Id, g.Label, g.Provenance,
        g.Items.Select(item => System.IO.Path.GetFileName(item.Session.SourceSnapshot.SourcePath)).Distinct().ToArray())).ToArray();

    public IReadOnlyList<BaselineStatus> BaselineStatuses => Baselines.Statuses(Sessions);

    // ---- Progetto ------------------------------------------------------------------------------------

    public async Task OpenProjectAsync(ZiapProject project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        CloseProject();
        _root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(project.Path));
        _fusion = fileSystem.FileExists(System.IO.Path.Combine(_root, "js", "plugins", "zenkaiDevPlugins", "FHD_ClassData.js"));
        coordinator.ClearGuards();
        foreach (var relative in new[] { "data/Skills.json", "data/States.json", "data/Classes.json" })
            coordinator.GuardTarget(relative, _writeAuthority);
        // Nessun editor di Studio scrive il riferimento Normale o il contratto: nessuno riceve mai questa autorità.
        coordinator.GuardTarget("data/FHD_BalanceReference.json", _neverAuthorised);
        coordinator.GuardTarget(CombatContract.RelativePath, _neverAuthorised);
        await RefreshBaselinesAsync(cancellationToken);
    }

    public void CloseProject()
    {
        foreach (var entry in _entries.Values) Unhook(entry.Session);
        _entries.Clear();
        _live.Clear();
        _undone.Clear();
        _root = null;
        _fusion = false;
        coordinator.ClearGuards();
        Baselines.Unprotect();
    }

    /// <summary>Ricalcola i record protetti e le impronte dai file su disco.</summary>
    public async Task RefreshBaselinesAsync(CancellationToken cancellationToken = default)
    {
        _contractText = await ReadDiskAsync(CombatContract.RelativePath, cancellationToken);
        Baselines.Refresh(_fusion, _contractText,
            await ReadDiskAsync("data/Skills.json", cancellationToken),
            await ReadDiskAsync("data/States.json", cancellationToken),
            CombatContract.Parse(_contractText).Contract?.BaselineSnapshot is { } snapshot ? await ReadDiskAsync(snapshot.File, cancellationToken) : null);
    }

    private async Task<string?> ReadDiskAsync(string relative, CancellationToken cancellationToken)
    {
        var path = FullPath(relative);
        return fileSystem.FileExists(path) ? await fileSystem.ReadAllTextAsync(path, cancellationToken) : null;
    }

    private string FullPath(string relative) => System.IO.Path.GetFullPath(
        System.IO.Path.Combine(_root ?? throw new InvalidOperationException("Nessun progetto aperto nello store."), relative.Replace('/', System.IO.Path.DirectorySeparatorChar)));

    private string Relative(string path) => System.IO.Path.GetRelativePath(_root!, path).Replace('\\', '/');

    // ---- Sessioni ------------------------------------------------------------------------------------

    /// <summary>La sessione autorevole del file del documento: quella esistente, altrimenti una nuova.</summary>
    public DocumentEditSession Attach(RpgMakerDatabaseDocument document, DocumentEditSession? prepared = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var key = System.IO.Path.GetFullPath(document.SourcePath);
        if (_entries.TryGetValue(key, out var existing))
        {
            existing.References++;
            return existing.Session;
        }
        var session = prepared ?? new DocumentEditSession(document);
        session.Guard = Baselines;
        session.Recorder = this;
        session.PropertyChanged += SessionChanged;
        _entries[key] = new Entry(session) { References = 1 };
        return session;
    }

    /// <summary>Una vista smette di usare la sessione. Con modifiche non salvate la sessione resta, e le ritrova chi la riapre.</summary>
    public void Release(DocumentEditSession session)
    {
        var key = System.IO.Path.GetFullPath(session.SourceSnapshot.SourcePath);
        if (!_entries.TryGetValue(key, out var entry) || entry.Session != session) return;
        entry.References = Math.Max(entry.References - 1, 0);
        if (entry.References == 0 && !session.IsDirty) Drop(key, entry);
    }

    private void Drop(string key, Entry entry)
    {
        Unhook(entry.Session);
        Purge(entry.Session);
        _entries.Remove(key);
    }

    private void Unhook(DocumentEditSession session)
    {
        session.PropertyChanged -= SessionChanged;
        session.Guard = null;
        session.Recorder = null;
    }

    private void SessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        // Dopo un salvataggio la cronologia della sessione riparte da zero: i gesti che la riguardano non valgono più.
        if (args.PropertyName == nameof(DocumentEditSession.SourceSnapshot) && sender is DocumentEditSession session) Purge(session);
    }

    private void Purge(DocumentEditSession session)
    {
        foreach (var list in new[] { _live, _undone })
        {
            foreach (var gesture in list.ToArray())
            {
                gesture.Items.RemoveAll(item => item.Session == session);
                if (gesture.Items.Count == 0) list.Remove(gesture);
            }
        }
    }

    // ---- Gesti ---------------------------------------------------------------------------------------

    /// <summary>Raggruppa le modifiche che seguono, anche su più file, in un solo gesto annullabile.</summary>
    public IDisposable BeginGesture(string label, string provenance)
    {
        if (_current is not null) throw new InvalidOperationException("Un gesto è già aperto.");
        _current = new Gesture(++_gestureSequence, label, provenance);
        return new GestureScope(this);
    }

    private sealed class GestureScope(CombatDocumentStore store) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            store.EndGesture();
        }
    }

    private void EndGesture()
    {
        var gesture = _current;
        _current = null;
        if (gesture is null || gesture.Items.Count == 0) return;
        _live.Add(gesture);
        Raise("edit", gesture);
    }

    /// <summary>
    /// Applica un gesto tutto o niente: se anche una sola modifica è negata (baseline protetta, record
    /// mancante) nessuna viene applicata.
    /// </summary>
    public EditDecision Apply(IReadOnlyList<CombatEdit> edits, string label, string provenance)
    {
        foreach (var edit in edits)
        {
            var decision = edit.Session.Check(edit.RecordId, edit.PropertyPath, edit.Value);
            if (!decision.Allowed)
            {
                return decision;
            }
        }
        using (BeginGesture(label, provenance))
        {
            foreach (var edit in edits) edit.Session.SetValue(edit.RecordId, edit.PropertyPath, edit.Value, provenance);
        }
        return EditDecision.Allow;
    }

    void IEditRecorder.Recorded(DocumentEditSession session, string provenance)
    {
        _undone.RemoveAll(gesture => gesture.Touches(session));
        if (_current is not null)
        {
            Add(_current, session);
            return;
        }
        var single = new Gesture(++_gestureSequence, "Modifica", provenance);
        Add(single, session);
        _live.Add(single);
        Raise("edit", single);
    }

    private static void Add(Gesture gesture, DocumentEditSession session)
    {
        var index = gesture.Items.FindIndex(item => item.Session == session);
        if (index < 0) gesture.Items.Add((session, 1));
        else gesture.Items[index] = (session, gesture.Items[index].Count + 1);
    }

    private bool UndoBlocked(Gesture gesture) => _live.Skip(_live.IndexOf(gesture) + 1).Any(later => later.TouchesAny(gesture));

    private bool RedoBlocked(Gesture gesture) => _undone.Skip(_undone.IndexOf(gesture) + 1).Any(later => later.TouchesAny(gesture));

    bool IEditRecorder.CanUndo(DocumentEditSession session) => _live.LastOrDefault(g => g.Touches(session)) is { } gesture && !UndoBlocked(gesture);

    bool IEditRecorder.CanRedo(DocumentEditSession session) => _undone.LastOrDefault(g => g.Touches(session)) is { } gesture && !RedoBlocked(gesture);

    bool IEditRecorder.Undo(DocumentEditSession session)
    {
        if (_live.LastOrDefault(g => g.Touches(session)) is not { } gesture || UndoBlocked(gesture)) return false;
        foreach (var (target, count) in gesture.Items)
        {
            for (var step = 0; step < count; step++) target.UndoStep();
        }
        _live.Remove(gesture);
        _undone.Add(gesture);
        Raise("undo", gesture);
        return true;
    }

    bool IEditRecorder.Redo(DocumentEditSession session)
    {
        if (_undone.LastOrDefault(g => g.Touches(session)) is not { } gesture || RedoBlocked(gesture)) return false;
        // Ripetere non aggira la protezione: se nel frattempo la baseline è stata ribloccata, il gesto non torna.
        foreach (var (target, count) in gesture.Items)
        {
            foreach (var command in target.RedoPreview(count))
            {
                var decision = target.Guard?.Evaluate(target, command.RecordId, command.PropertyPath, command.OldValue, command.NewValue) ?? EditDecision.Allow;
                if (!decision.Allowed)
                {
                    session.SetRejection(decision);
                    return false;
                }
            }
        }
        foreach (var (target, count) in gesture.Items)
        {
            for (var step = 0; step < count; step++) target.RedoStep();
        }
        _undone.Remove(gesture);
        _live.Add(gesture);
        Raise("redo", gesture);
        return true;
    }

    private void Raise(string kind, Gesture gesture) => Changed?.Invoke(this, new CombatStoreChange(kind,
        gesture.Items.Select(item => Relative(item.Session.SourceSnapshot.SourcePath)).Distinct().ToArray()));

    // ---- Annulla e Ripeti condivisi ------------------------------------------------------------------

    public bool CanUndoLast => _live.Count > 0 && !UndoBlocked(_live[^1]);

    public bool CanRedoLast => _undone.Count > 0 && !RedoBlocked(_undone[^1]);

    public string? LastGestureLabel => _live.Count > 0 ? _live[^1].Label : null;

    public string? NextRedoLabel => _undone.Count > 0 ? _undone[^1].Label : null;

    /// <summary>Annulla l'ultimo gesto, di qualunque vista, anche se tocca più file.</summary>
    public bool UndoLast() => CanUndoLast && ((IEditRecorder)this).Undo(_live[^1].Items[0].Session);

    public bool RedoLast() => CanRedoLast && ((IEditRecorder)this).Redo(_undone[^1].Items[0].Session);

    /// <summary>Le sessioni con modifiche non salvate, di qualunque vista.</summary>
    public IReadOnlyList<DocumentEditSession> PendingSessions => _entries.Values.Select(entry => entry.Session).Where(session => session.IsDirty).ToArray();

    // ---- Sessioni aperte dal workspace (senza una scheda) ---------------------------------------------

    /// <summary>
    /// La sessione autorevole di una tabella, creata se nessuna vista l'ha aperta. Chi la chiede la rilascia con
    /// <see cref="Release"/>: la sessione con modifiche non salvate resta nello store.
    /// </summary>
    public async Task<DocumentEditSession> OpenSessionAsync(string relative, CancellationToken cancellationToken = default)
    {
        var path = FullPath(relative);
        if (_entries.TryGetValue(System.IO.Path.GetFullPath(path), out var existing))
        {
            existing.References++;
            return existing.Session;
        }
        var resource = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        var bytes = await fileSystem.ReadAllBytesAsync(path, cancellationToken);
        var document = new RpgMakerDatabaseDocument
        {
            Descriptor = new DocumentDescriptor
            {
                Id = new DocumentId("combat:" + resource),
                DisplayName = System.IO.Path.GetFileName(path),
                Kind = DocumentKind.RpgMakerDatabase,
                ResourceId = new Uri("rpgmaker://database/" + resource),
                SourcePath = path,
            },
            SourcePath = path,
            Definition = RpgMakerDatabaseDefinitions.Get(resource, System.IO.Path.GetFileName(path)),
            SourceRoot = JsonNode.Parse(bytes)!,
            SourceSnapshot = await snapshots.CaptureAsync(path, cancellationToken),
        };
        return Attach(document);
    }

    // ---- Testo di lavoro (per le viste di lettura) ---------------------------------------------------

    /// <summary>Il file com'è con le modifiche non salvate (righe e note invariate), oppure com'è su disco.</summary>
    public async Task<string?> WorkingTextAsync(string relative, CancellationToken cancellationToken = default)
    {
        var path = FullPath(relative);
        if (!fileSystem.FileExists(path)) return null;
        var bytes = await fileSystem.ReadAllBytesAsync(path, cancellationToken);
        if (_entries.TryGetValue(path, out var entry) && entry.Session.IsDirty)
        {
            try { bytes = JsonTextPatchSerializer.ApplyChanges(bytes, entry.Session.ChangeSet.Changes); }
            catch (JsonException) { /* il file è cambiato fuori: si mostra il disco, il salvataggio segnalerà il conflitto */ }
        }
        return new UTF8Encoding(false).GetString(bytes);
    }

    // ---- Salvataggio ---------------------------------------------------------------------------------

    /// <summary>Le sessioni da salvare insieme a quella indicata: quelle legate da gesti non ancora salvati.</summary>
    public IReadOnlyList<DocumentEditSession> SaveSetFor(DocumentEditSession seed)
    {
        var set = new HashSet<DocumentEditSession> { seed };
        bool grew;
        do
        {
            grew = false;
            foreach (var gesture in _live.Concat(_undone).Where(g => g.Items.Any(item => set.Contains(item.Session))))
            {
                foreach (var item in gesture.Items) grew |= set.Add(item.Session);
            }
        }
        while (grew);
        return set.Where(session => session.IsDirty).OrderBy(session => session.SourceSnapshot.SourcePath, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<CombatSaveResult> SaveAsync(DocumentEditSession seed, CancellationToken cancellationToken = default)
    {
        using var authority = coordinator.Authorize(_writeAuthority);
        return await SaveCoreAsync(seed, cancellationToken);
    }

    /// <summary>
    /// Salva tutto ciò che è in sospeso. Gesti diversi toccano file diversi, e un salvataggio copre solo i file legati dai
    /// gesti: si ripete finché non resta nulla, fermandosi al primo problema.
    /// </summary>
    public async Task<CombatSaveResult> SaveAllAsync(CancellationToken cancellationToken = default)
    {
        CombatSaveResult? last = null;
        var files = new List<string>();
        for (var guard = 0; guard < 16 && PendingSessions.Count > 0; guard++)
        {
            last = await SaveAsync(PendingSessions[0], cancellationToken);
            if (!last.IsSuccess) return last with { Files = [.. files, .. last.Files] };
            files.AddRange(last.Files);
        }
        return last is null ? new CombatSaveResult(CombatSaveStatus.NoChanges, "Nessuna modifica da salvare.")
            : last with { Files = files.Distinct().ToArray() };
    }

    private async Task<CombatSaveResult> SaveCoreAsync(DocumentEditSession seed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seed);
        var sessions = SaveSetFor(seed);
        if (sessions.Count == 0) return new(CombatSaveStatus.NoChanges, "Nessuna modifica da salvare.");

        // Il contratto può essere cambiato da altri durante la sessione: la protezione si ricalcola su quello su disco
        // prima di convalidare, così non si salva con una regola ormai superata (né con una baseline sparita).
        if (_fusion && !string.Equals(await ReadDiskAsync(CombatContract.RelativePath, cancellationToken), _contractText, StringComparison.Ordinal))
        {
            await RefreshBaselinesAsync(cancellationToken);
            Changed?.Invoke(this, new CombatStoreChange("baseline", []));
        }

        foreach (var session in sessions)
        {
            var result = validation.Validate(session);
            if (!result.CanSave)
            {
                var first = result.Issues.First(issue => issue.Severity == DocumentValidationSeverity.Error);
                return new(CombatSaveStatus.ValidationFailed, first.Message) { Files = sessions.Select(s => Relative(s.SourceSnapshot.SourcePath)).ToArray() };
            }
        }

        var report = BuildReport(sessions);
        CombatSaveResult outcome;
        if (sessions.Count == 1)
        {
            outcome = await SaveSingleAsync(sessions[0], cancellationToken);
        }
        else
        {
            outcome = await new CombatSaveTransaction(this, fileSystem, coordinator, validation, serializer, snapshots).RunAsync(sessions, cancellationToken);
        }

        if (outcome.IsSuccess)
        {
            var reportPath = await WriteReportAsync(report, outcome.OperationId, cancellationToken);
            await RefreshBaselinesAsync(cancellationToken);
            Changed?.Invoke(this, new CombatStoreChange("save", outcome.Files));
            return reportPath is null ? outcome : outcome with { ReportPath = reportPath };
        }
        return outcome;
    }

    private async Task<CombatSaveResult> SaveSingleAsync(DocumentEditSession session, CancellationToken cancellationToken)
    {
        var relative = Relative(session.SourceSnapshot.SourcePath);
        var result = await saveService.SaveAsync(session, cancellationToken);
        var status = result.Status switch
        {
            DocumentSaveStatus.Saved or DocumentSaveStatus.NoChanges => CombatSaveStatus.Saved,
            DocumentSaveStatus.ValidationFailed => CombatSaveStatus.ValidationFailed,
            DocumentSaveStatus.ExternalModification => CombatSaveStatus.ExternalModification,
            _ => result.Exception is ProjectWriteException { Failure: ProjectWriteFailure.RpgMakerActive or ProjectWriteFailure.RevalidationRequired }
                ? CombatSaveStatus.Blocked : CombatSaveStatus.Failed,
        };
        return new(status, string.IsNullOrEmpty(result.Message) ? (status == CombatSaveStatus.Saved ? $"Salvato {relative}." : string.Empty) : result.Message) { Files = [relative], OperationId = Guid.NewGuid().ToString("N") };
    }

    // ---- Resoconto semantico -------------------------------------------------------------------------

    private JsonObject BuildReport(IReadOnlyList<DocumentEditSession> sessions)
    {
        var files = new JsonArray();
        foreach (var session in sessions)
        {
            var changes = new JsonArray();
            foreach (var change in session.ChangeSet.Changes)
            {
                var id = int.TryParse(change.Target[(change.Target.LastIndexOf('/') + 1)..], out var parsed) ? parsed : 0;
                var record = (session.WorkingState as JsonArray)?.OfType<JsonObject>().FirstOrDefault(row => row["id"]?.GetValue<int>() == id);
                changes.Add(new JsonObject
                {
                    ["recordId"] = id,
                    ["recordName"] = record?["name"]?.ToString(),
                    ["path"] = change.PropertyPath,
                    ["before"] = change.OldValueExists ? change.OldValue?.DeepClone() : null,
                    ["after"] = change.NewValue?.DeepClone(),
                    ["provenance"] = change.Provenance,
                });
            }
            files.Add(new JsonObject { ["file"] = Relative(session.SourceSnapshot.SourcePath), ["changes"] = changes });
        }
        var gestures = new JsonArray(_live.Where(g => g.Items.Any(item => sessions.Contains(item.Session)))
            .Select(g => (JsonNode)new JsonObject
            {
                ["label"] = g.Label,
                ["provenance"] = g.Provenance,
                ["files"] = new JsonArray(g.Items.Select(item => (JsonNode)JsonValue.Create(Relative(item.Session.SourceSnapshot.SourcePath))!).Distinct(new JsonTextComparer()).ToArray()),
            }).ToArray());
        return new JsonObject
        {
            ["savedAt"] = DateTimeOffset.UtcNow.ToString("O"),
            ["files"] = files,
            ["gestures"] = gestures,
            ["protectedBaselines"] = new JsonArray(Baselines.Protected.Order(StringComparer.Ordinal).Select(name => (JsonNode)JsonValue.Create(name)!).ToArray()),
        };
    }

    private sealed class JsonTextComparer : IEqualityComparer<JsonNode>
    {
        public bool Equals(JsonNode? x, JsonNode? y) => x?.ToJsonString() == y?.ToJsonString();
        public int GetHashCode(JsonNode value) => value.ToJsonString().GetHashCode();
    }

    private async Task<string?> WriteReportAsync(JsonObject report, string operationId, CancellationToken cancellationToken)
    {
        var interesting = report["files"]!.AsArray().Any(file => file!["file"]!.ToString().EndsWith("Skills.json", StringComparison.OrdinalIgnoreCase)
            || file["file"]!.ToString().EndsWith("States.json", StringComparison.OrdinalIgnoreCase) || file["file"]!.ToString().EndsWith("Classes.json", StringComparison.OrdinalIgnoreCase))
            || report["files"]!.AsArray().Count > 1;
        if (!interesting) return null;
        try
        {
            report["operationId"] = operationId;
            var path = FullPath($".ziap/combat-changes/{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{operationId[..Math.Min(8, operationId.Length)]}.json");
            await coordinator.WriteAsync(new ProjectWriteRequest
            {
                ProjectRoot = _root!,
                TargetPath = path,
                Operation = ProjectWriteOperation.CreateNew,
                Contents = JsonSerializer.SerializeToUtf8Bytes(report, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
            }, cancellationToken);
            return Relative(path);
        }
        catch (Exception exception) when (exception is ProjectWriteException or IOException)
        {
            // Il resoconto è un di più: se non si scrive, il salvataggio resta valido.
            return null;
        }
    }

    // ---- Recupero ------------------------------------------------------------------------------------

    internal string RecoveryRoot => FullPath(".ziap/recovery/combat");

    internal string ProjectRootPath => _root!;

    internal string RelativePath(string path) => Relative(path);

    internal string Absolute(string relative) => FullPath(relative);

    internal void NotifySaved(IReadOnlyList<DocumentEditSession> sessions, IReadOnlyDictionary<string, DocumentSourceSnapshot> saved)
    {
        foreach (var session in sessions) session.AcceptSavedSnapshot(saved[session.SourceSnapshot.SourcePath]);
    }

    /// <summary>I salvataggi interrotti trovati nel progetto (journal non concluso).</summary>
    public async Task<IReadOnlyList<CombatJournal>> FindRecoveriesAsync(CancellationToken cancellationToken = default)
    {
        var found = new List<CombatJournal>();
        if (!Directory.Exists(RecoveryRoot)) return found;
        foreach (var directory in Directory.GetDirectories(RecoveryRoot))
        {
            var path = System.IO.Path.Combine(directory, "journal.json");
            if (!fileSystem.FileExists(path)) continue;
            var journal = JsonSerializer.Deserialize<CombatJournal>(await fileSystem.ReadAllTextAsync(path, cancellationToken));
            if (journal is not null && journal.State is not ("Completed" or "RolledBack")) found.Add(journal);
        }
        return found;
    }

    /// <summary>
    /// Riporta agli originali i file che il salvataggio interrotto aveva già scritto, ma solo se sono ancora
    /// come li ha lasciati Studio. Un file cambiato nel frattempo non si tocca: resta come conflitto.
    /// </summary>
    public async Task<CombatRecoveryResult> RecoverAsync(string operationId, CancellationToken cancellationToken = default)
    {
        using var authority = coordinator.Authorize(_writeAuthority);
        return await new CombatSaveTransaction(this, fileSystem, coordinator, validation, serializer, snapshots).RecoverAsync(operationId, cancellationToken);
    }

    internal static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
