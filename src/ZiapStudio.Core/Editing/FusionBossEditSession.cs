using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;

namespace ZiapStudio.Core.Editing;

/// <summary>I file che il workspace Boss Battle può modificare.</summary>
public enum FusionBossDataSource
{
    /// <summary>FusionEncounters.json: fasi, sequenze e transizioni.</summary>
    Encounters,

    /// <summary>FusionCombat.json: boss, entità nemiche, ricompense.</summary>
    Combat,

    /// <summary>Enemies.json: il database nemici di RPG Maker (statistiche).</summary>
    Enemies,

    /// <summary>La mappa dei prefab (MapXXX.json da cui Alpha ABS evoca i nemici).</summary>
    SpawnMap,
}

/// <summary>
/// Stato di modifica del workspace Boss Battle. Tiene in memoria una copia di lavoro per
/// ciascun file modificabile e una sola cronologia annulla/ripeti: Ctrl+Z annulla l'ultima
/// modifica ovunque sia stata fatta. I percorsi sono puntatori JSON (RFC 6901) relativi al
/// file scelto; senza file indicato si intende FusionEncounters.json.
/// </summary>
public sealed class FusionBossEditSession : INotifyPropertyChanged
{
    private readonly Dictionary<FusionBossDataSource, SourceState> _sources = [];
    private readonly List<EditCommand> _history = [];
    private int _historyIndex;

    public FusionBossEditSession(FusionBossWorkspaceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(document.EncounterSourceRoot);
        ArgumentNullException.ThrowIfNull(document.EncounterSourceSnapshot);

        AddSource(
            FusionBossDataSource.Encounters,
            document.EncounterSourceRoot,
            document.EncounterSourceSnapshot);
        if (document.CombatSourceRoot is not null && document.CombatSourceSnapshot is not null)
        {
            AddSource(
                FusionBossDataSource.Combat,
                document.CombatSourceRoot,
                document.CombatSourceSnapshot);
        }
        if (document.EnemySourceRoot is not null && document.EnemySourceSnapshot is not null)
        {
            AddSource(
                FusionBossDataSource.Enemies,
                document.EnemySourceRoot,
                document.EnemySourceSnapshot);
        }
    }

    /// <summary>
    /// Sessione su un insieme libero di file (usata dal workspace Nemici, che non modifica
    /// FusionEncounters.json). Le proprietà <see cref="SourceSnapshot"/> e
    /// <see cref="WorkingState"/> valgono solo se tra i file c'è quello degli scontri.
    /// </summary>
    public FusionBossEditSession(
        IEnumerable<(FusionBossDataSource Source, JsonNode Root, DocumentSourceSnapshot Snapshot)> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        foreach (var (source, root, snapshot) in sources)
        {
            ArgumentNullException.ThrowIfNull(root);
            ArgumentNullException.ThrowIfNull(snapshot);
            AddSource(source, root, snapshot);
        }
        if (_sources.Count == 0)
        {
            throw new ArgumentException("La sessione richiede almeno un file.", nameof(sources));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>I file caricati in questa sessione.</summary>
    public IReadOnlyList<FusionBossDataSource> Sources => _sources.Keys.OrderBy(source => source).ToArray();

    /// <summary>Istantanea di FusionEncounters.json.</summary>
    public DocumentSourceSnapshot SourceSnapshot => _sources[FusionBossDataSource.Encounters].Snapshot;

    /// <summary>Copia di lavoro di FusionEncounters.json.</summary>
    public JsonNode WorkingState => _sources[FusionBossDataSource.Encounters].Working;

    public bool IsDirty => _sources.Values.Any(source => source.IsDirty);

    public bool CanUndo => _historyIndex > 0;

    public bool CanRedo => _historyIndex < _history.Count;

    /// <summary>I file con modifiche non ancora salvate, nell'ordine di salvataggio.</summary>
    public IReadOnlyList<FusionBossDataSource> DirtySources => _sources
        .Where(pair => pair.Value.IsDirty)
        .Select(pair => pair.Key)
        .OrderBy(source => source)
        .ToArray();

    public bool HasSource(FusionBossDataSource source) => _sources.ContainsKey(source);

    public bool IsSourceDirty(FusionBossDataSource source) =>
        _sources.TryGetValue(source, out var state) && state.IsDirty;

    public JsonNode? WorkingStateOf(FusionBossDataSource source) =>
        _sources.TryGetValue(source, out var state) ? state.Working : null;

    /// <summary>Contenuto del file come era al caricamento o all'ultimo salvataggio.</summary>
    public JsonNode? OriginalStateOf(FusionBossDataSource source) =>
        _sources.TryGetValue(source, out var state) ? state.Original.DeepClone() : null;

    public DocumentSourceSnapshot? SnapshotOf(FusionBossDataSource source) =>
        _sources.TryGetValue(source, out var state) ? state.Snapshot : null;

    public JsonNode? GetValue(string pointer) => GetValue(FusionBossDataSource.Encounters, pointer);

    public JsonNode? GetValue(FusionBossDataSource source, string pointer)
    {
        if (!_sources.TryGetValue(source, out var state) ||
            !TryResolve(state.Working, pointer, out _, out _, out var value, out var existed) ||
            !existed)
        {
            return null;
        }
        return value?.DeepClone();
    }

    /// <summary>Il valore di partenza (prima delle modifiche non salvate), o null se non esisteva.</summary>
    public JsonNode? GetOriginalValue(FusionBossDataSource source, string pointer)
    {
        if (!_sources.TryGetValue(source, out var state) ||
            !TryResolve(state.Original, pointer, out _, out _, out var value, out var existed) ||
            !existed)
        {
            return null;
        }
        return value?.DeepClone();
    }

    public bool SetValue(string pointer, JsonNode? value) =>
        SetValues([(FusionBossDataSource.Encounters, pointer, value)]);

    public bool SetValue(FusionBossDataSource source, string pointer, JsonNode? value) =>
        SetValues([(source, pointer, value)]);

    public bool SetValues(IEnumerable<(string Pointer, JsonNode? Value)> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        return SetValues(changes.Select(change =>
            (FusionBossDataSource.Encounters, change.Pointer, change.Value)));
    }

    public bool SetValues(IEnumerable<(FusionBossDataSource Source, string Pointer, JsonNode? Value)> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var mutations = new List<Mutation>();
        foreach (var (source, pointer, value) in changes)
        {
            var mutation = PlanSet(source, pointer, value);
            if (mutation is not null)
            {
                mutations.Add(mutation);
            }
        }
        return Apply(mutations);
    }

    /// <summary>Toglie una proprietà dall'oggetto che la contiene (non la imposta a null).</summary>
    public bool RemoveValue(FusionBossDataSource source, string pointer)
    {
        var state = RequireSource(source);
        if (!TryResolve(state.Working, pointer, out var parent, out var segment, out var oldValue, out var existed))
        {
            throw new InvalidOperationException($"Il percorso JSON '{pointer}' non è modificabile.");
        }
        if (!existed)
        {
            return false;
        }
        if (parent is not JsonObject)
        {
            throw new InvalidOperationException($"Il percorso JSON '{pointer}' non è una proprietà e non si può rimuovere.");
        }
        return Apply([new Mutation(source, pointer, oldValue?.DeepClone(), null, true, false)]);
    }

    public bool Undo()
    {
        if (!CanUndo)
        {
            return false;
        }
        _history[--_historyIndex].Undo(WriteMutation, InvalidateSources);
        NotifyStateChanged();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
        {
            return false;
        }
        _history[_historyIndex++].Execute(WriteMutation, InvalidateSources);
        NotifyStateChanged();
        return true;
    }

    /// <summary>Registra il salvataggio di FusionEncounters.json.</summary>
    public void AcceptSavedSnapshot(DocumentSourceSnapshot snapshot) =>
        AcceptSavedSnapshot(FusionBossDataSource.Encounters, snapshot);

    /// <summary>
    /// Registra che un file è stato scritto su disco: da ora lo stato salvato coincide con la
    /// copia di lavoro. La cronologia si svuota solo quando non resta nulla da salvare, così
    /// un salvataggio parziale non fa perdere l'annulla delle modifiche rimaste.
    /// </summary>
    public void AcceptSavedSnapshot(FusionBossDataSource source, DocumentSourceSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var state = RequireSource(source);
        state.Snapshot = snapshot;
        state.Original = state.Working.DeepClone();
        state.InvalidateDirty();
        if (!IsDirty)
        {
            _history.Clear();
            _historyIndex = 0;
        }
        OnPropertyChanged(nameof(SourceSnapshot));
        NotifyStateChanged();
    }

    public static string EscapePointerSegment(string value) =>
        value.Replace("~", "~0", StringComparison.Ordinal)
            .Replace("/", "~1", StringComparison.Ordinal);

    private void AddSource(FusionBossDataSource source, JsonNode root, DocumentSourceSnapshot snapshot) =>
        _sources[source] = new SourceState(root.DeepClone(), root.DeepClone(), snapshot);

    private SourceState RequireSource(FusionBossDataSource source) =>
        _sources.TryGetValue(source, out var state)
            ? state
            : throw new InvalidOperationException($"Il file {source} non è disponibile in questa sessione.");

    private Mutation? PlanSet(FusionBossDataSource source, string pointer, JsonNode? value)
    {
        var state = RequireSource(source);
        if (!TryResolve(state.Working, pointer, out var parent, out var segment, out var oldValue, out var existed))
        {
            throw new InvalidOperationException($"Il percorso JSON '{pointer}' non è modificabile.");
        }
        if (existed && JsonNode.DeepEquals(oldValue, value))
        {
            return null;
        }
        return new Mutation(
            source,
            pointer,
            oldValue?.DeepClone(),
            value?.DeepClone(),
            existed,
            true);
    }

    private bool Apply(List<Mutation> mutations)
    {
        if (mutations.Count == 0)
        {
            return false;
        }
        if (_historyIndex < _history.Count)
        {
            _history.RemoveRange(_historyIndex, _history.Count - _historyIndex);
        }
        var command = new EditCommand(mutations);
        command.Execute(WriteMutation, InvalidateSources);
        _history.Add(command);
        _historyIndex++;
        NotifyStateChanged();
        return true;
    }

    /// <summary>
    /// Scrive (o toglie) un valore ritrovando il contenitore dal percorso al momento della
    /// scrittura. Non si conserva il nodo: dopo un annulla che ricrea un oggetto, le modifiche
    /// fatte al suo interno devono finire nell'oggetto nuovo, non in quello scartato.
    /// </summary>
    private void WriteMutation(FusionBossDataSource source, string pointer, JsonNode? value, bool remove)
    {
        var state = RequireSource(source);
        if (!TryResolve(state.Working, pointer, out var parent, out var segment, out _, out _))
        {
            throw new InvalidOperationException($"Il percorso JSON '{pointer}' non è più raggiungibile.");
        }
        if (parent is JsonObject jsonObject)
        {
            if (remove)
            {
                jsonObject.Remove(segment);
            }
            else
            {
                jsonObject[segment] = value;
            }
            return;
        }
        if (parent is JsonArray jsonArray &&
            int.TryParse(segment, out var index) &&
            index >= 0 && index < jsonArray.Count && !remove)
        {
            jsonArray[index] = value;
            return;
        }
        throw new InvalidOperationException($"Impossibile scrivere il segmento JSON '{segment}'.");
    }

    private void InvalidateSources(IEnumerable<FusionBossDataSource> sources)
    {
        foreach (var source in sources)
        {
            if (_sources.TryGetValue(source, out var state))
            {
                state.InvalidateDirty();
            }
        }
    }

    private static bool TryResolve(
        JsonNode root,
        string pointer,
        out JsonNode parent,
        out string segment,
        out JsonNode? value,
        out bool existed)
    {
        parent = root;
        segment = string.Empty;
        value = null;
        existed = false;
        var segments = ParsePointer(pointer);
        if (segments.Count == 0)
        {
            return false;
        }
        JsonNode? current = root;
        for (var index = 0; index < segments.Count - 1; index++)
        {
            current = ReadChild(current, segments[index], out var childExists);
            if (!childExists || current is null)
            {
                return false;
            }
        }
        if (current is not JsonObject && current is not JsonArray)
        {
            return false;
        }
        parent = current;
        segment = segments[^1];
        value = ReadChild(parent, segment, out existed);
        return parent is JsonObject || existed;
    }

    private static JsonNode? ReadChild(JsonNode? parent, string segment, out bool existed)
    {
        existed = false;
        if (parent is JsonObject jsonObject)
        {
            existed = jsonObject.TryGetPropertyValue(segment, out var value);
            return value;
        }
        if (parent is JsonArray jsonArray &&
            int.TryParse(segment, out var index) &&
            index >= 0 && index < jsonArray.Count)
        {
            existed = true;
            return jsonArray[index];
        }
        return null;
    }

    private static IReadOnlyList<string> ParsePointer(string pointer)
    {
        if (string.IsNullOrWhiteSpace(pointer) || pointer[0] != '/')
        {
            return [];
        }
        return pointer.Split('/').Skip(1).Select(segment =>
            segment.Replace("~1", "/", StringComparison.Ordinal)
                .Replace("~0", "~", StringComparison.Ordinal)).ToArray();
    }

    private void NotifyStateChanged()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(WorkingState));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>
    /// Copia di lavoro di un file. «Dirty» confronta due alberi JSON, quindi il risultato si
    /// ricorda finché una modifica non lo invalida: si legge a ogni ridisegno.
    /// </summary>
    private sealed class SourceState(JsonNode working, JsonNode original, DocumentSourceSnapshot snapshot)
    {
        private bool? _isDirty;

        public JsonNode Working { get; } = working;

        public JsonNode Original { get; set; } = original;

        public DocumentSourceSnapshot Snapshot { get; set; } = snapshot;

        public bool IsDirty => _isDirty ??= !JsonNode.DeepEquals(Working, Original);

        public void InvalidateDirty() => _isDirty = null;
    }

    private sealed class EditCommand(IReadOnlyList<Mutation> mutations)
    {
        public void Execute(
            Action<FusionBossDataSource, string, JsonNode?, bool> write,
            Action<IEnumerable<FusionBossDataSource>> invalidate)
        {
            foreach (var mutation in mutations)
            {
                write(mutation.Source, mutation.Pointer, mutation.NewValue?.DeepClone(), !mutation.NewValueExists);
            }
            invalidate(mutations.Select(mutation => mutation.Source).Distinct());
        }

        public void Undo(
            Action<FusionBossDataSource, string, JsonNode?, bool> write,
            Action<IEnumerable<FusionBossDataSource>> invalidate)
        {
            foreach (var mutation in mutations.Reverse())
            {
                write(mutation.Source, mutation.Pointer, mutation.OldValue?.DeepClone(), !mutation.OldValueExisted);
            }
            invalidate(mutations.Select(mutation => mutation.Source).Distinct());
        }
    }

    private sealed record Mutation(
        FusionBossDataSource Source,
        string Pointer,
        JsonNode? OldValue,
        JsonNode? NewValue,
        bool OldValueExisted,
        bool NewValueExists);
}
