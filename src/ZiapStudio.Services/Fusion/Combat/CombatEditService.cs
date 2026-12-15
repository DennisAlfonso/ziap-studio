using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Combat;

namespace ZiapStudio.Services.Fusion.Combat;

/// <summary>Una modifica chiesta dalla pagina: il campo (chiave del collegamento) e il valore digitato.</summary>
public sealed record CombatChange(string Key, string Value);

public sealed record CombatPlanItem
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    /// <summary>Il record che verrà modificato, per esempio «Skills #41 Alterazione Acquatica».</summary>
    public required string Record { get; init; }
    public string Before { get; init; } = string.Empty;
    public string After { get; init; } = string.Empty;
    public bool Valid { get; init; }
    public string Error { get; init; } = string.Empty;
    public IReadOnlyList<string> Baselines { get; init; } = [];
    /// <summary>Altre abilità che usano lo stesso stato: la modifica vale anche per loro.</summary>
    public IReadOnlyList<string> SharedWith { get; init; } = [];
}

public sealed record CombatPlan
{
    public IReadOnlyList<CombatPlanItem> Items { get; init; } = [];
    public IReadOnlyList<string> Files { get; init; } = [];
    public IReadOnlyList<string> Records { get; init; } = [];
    public IReadOnlyList<string> Baselines { get; init; } = [];
    public bool CanApply { get; init; }
    public string Message { get; init; } = string.Empty;
}

/// <summary>
/// Modifica dei campi semantici delle abilità e degli stati. Parte dai collegamenti calcolati da Studio (non da ciò che
/// dice la pagina), converte i valori, ricompone la nota senza toccare il resto e passa dallo store: stessa protezione
/// delle baseline, un solo gesto Annulla/Ripeti anche su più file, nessun salvataggio automatico.
/// </summary>
public sealed class CombatEditService(CombatDocumentStore store) : IDisposable
{
    private readonly Dictionary<string, DocumentEditSession> _sessions = new(StringComparer.Ordinal);

    public async Task<CombatPlan> PlanAsync(CombatWorkspace workspace, IReadOnlyList<CombatChange> changes, CancellationToken cancellationToken = default) =>
        (await EvaluateAsync(workspace, changes, cancellationToken)).Plan;

    /// <summary>Applica le modifiche come un solo gesto, tutto o niente. Non salva.</summary>
    public async Task<CombatPlan> ApplyAsync(CombatWorkspace workspace, IReadOnlyList<CombatChange> changes, string label, CancellationToken cancellationToken = default)
    {
        var (plan, edits) = await EvaluateAsync(workspace, changes, cancellationToken);
        if (!plan.CanApply || edits.Count == 0) return plan;
        var decision = store.Apply(edits, label, "Classi");
        return decision.Allowed ? plan : plan with { CanApply = false, Message = decision.Reason };
    }

    private async Task<DocumentEditSession> SessionAsync(string file, CancellationToken cancellationToken)
    {
        if (_sessions.TryGetValue(file, out var existing)) return existing;
        var session = await store.OpenSessionAsync($"data/{file}.json", cancellationToken);
        _sessions[file] = session;
        return session;
    }

    private static Dictionary<string, (CombatField Field, string Owner, IReadOnlyList<CombatUse> UsedBy)> Index(CombatWorkspace workspace)
    {
        var map = new Dictionary<string, (CombatField, string, IReadOnlyList<CombatUse>)>(StringComparer.Ordinal);
        void Add(CombatField field, string owner, IReadOnlyList<CombatUse> usedBy)
        {
            if (field.Edit is { } edit) map.TryAdd(edit.Key, (field, owner, usedBy));
        }
        var states = workspace.States.ToDictionary(state => state.Id);
        foreach (var @class in workspace.Classes)
        {
            foreach (var ability in @class.Abilities)
            {
                var owner = $"Skills #{ability.Id} {ability.Name}";
                foreach (var field in ability.Sections.SelectMany(section => section.Fields)) Add(field, owner, []);
                foreach (var effect in ability.Effects)
                {
                    var usedBy = states.TryGetValue(effect.StateId, out var state) ? state.UsedBy : [];
                    foreach (var field in effect.Fields) Add(field, field.Edit?.File == "States" ? $"States #{effect.StateId} {effect.StateName}" : owner, field.Edit?.File == "States" ? usedBy : []);
                }
                foreach (var item in ability.Sustain)
                {
                    var usedBy = item.Field.Edit?.File == "States" && states.TryGetValue(item.StateId, out var state) ? state.UsedBy : [];
                    Add(item.Field, item.Field.Edit?.File == "States" ? $"States #{item.StateId} {states.GetValueOrDefault(item.StateId)?.Name}" : owner, usedBy);
                }
            }
        }
        foreach (var state in workspace.States)
        {
            foreach (var field in state.Fields) Add(field, $"States #{state.Id} {state.Name}", state.UsedBy);
        }
        return map;
    }

    private async Task<(CombatPlan Plan, List<CombatEdit> Edits)> EvaluateAsync(CombatWorkspace workspace, IReadOnlyList<CombatChange> changes, CancellationToken cancellationToken)
    {
        var index = Index(workspace);
        var items = new List<CombatPlanItem>();
        var composed = new Dictionary<(string File, int Id, string Path), (DocumentEditSession Session, JsonNode Value, List<int> Items)>();
        var notes = new Dictionary<(string File, int Id), string>();
        var objects = new Dictionary<(string File, int Id, string Property), JsonObject>();
        var final = new Dictionary<(string File, int Id, string Tag), string>();

        CombatPlanItem Fail(CombatChange change, string label, string record, string error) => new()
        {
            Key = change.Key, Label = label, Record = record, Valid = false, Error = error,
        };

        foreach (var change in changes)
        {
            if (!index.TryGetValue(change.Key, out var known) || known.Field.Edit is not { } edit)
            {
                items.Add(Fail(change, change.Key, string.Empty, "Il campo non è modificabile da Studio."));
                continue;
            }
            var (field, owner, usedBy) = known;
            var label = field.Label;
            var record = owner;
            if (field.NextPhase == CombatNextPhase.ReadOnly)
            {
                items.Add(Fail(change, label, record, "Il campo è in sola lettura."));
                continue;
            }
            if (!edit.TryParse(change.Value, out var stored, out var error))
            {
                items.Add(Fail(change, label, record, error));
                continue;
            }
            if (edit.Control == "stateIds" && stored.Split(',').FirstOrDefault(id => edit.Options.All(option => option.Value != id)) is { } missing)
            {
                items.Add(Fail(change, label, record, $"Lo stato {missing} non esiste."));
                continue;
            }
            var session = await SessionAsync(edit.File, cancellationToken);
            var (path, node, problem) = Compose(session, edit, stored, notes, objects);
            if (problem is not null)
            {
                items.Add(Fail(change, label, record, problem));
                continue;
            }
            var slot = (edit.File, edit.RecordId, path);
            if (!composed.TryGetValue(slot, out var entry)) entry = (session, node!, []);
            composed[slot] = (session, node!, [..entry.Items, items.Count]);
            if (edit.Kind == "tag") final[(edit.File, edit.RecordId, edit.Name)] = stored;
            items.Add(new CombatPlanItem
            {
                Key = change.Key,
                Label = label,
                Record = record,
                Before = Show(edit, edit.Value),
                After = Show(edit, CombatEditBinding.ToDisplay(stored, edit.Factor, edit.Control)),
                Valid = true,
                SharedWith = edit.File == "States" ? usedBy.Select(use => $"{use.Kind} «{use.Name}»").Take(8).ToArray() : [],
            });
        }

        // Regole fra campi: un'ondata ha almeno un impatto.
        foreach (var skill in final.Keys.Where(key => key.Tag is "FHD_RANDOM_WAVE_COUNT" or "FHD_RANDOM_HIT_COUNT").Select(key => key.Id).Distinct().ToArray())
        {
            if (!notes.TryGetValue(("Skills", skill), out var note)) continue;
            var waves = ReadInt(note, "FHD_RANDOM_WAVE_COUNT");
            var hits = ReadInt(note, "FHD_RANDOM_HIT_COUNT");
            if (hits > 0 && waves > hits)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    if (items[i].Valid && composed.Any(pair => pair.Key.File == "Skills" && pair.Key.Id == skill && pair.Value.Items.Contains(i)))
                        items[i] = items[i] with { Valid = false, Error = "Le ondate non possono superare gli impatti totali." };
                }
            }
        }

        // Posizioni: in una classe ogni abilità ha la sua (nessun duplicato, nemmeno dopo lo scambio di due abilità).
        foreach (var slotEdit in final.Where(pair => pair.Key.Tag == "fhd_class_slot").Select(pair => pair.Key.Id).Distinct().ToArray())
        {
            var owner = workspace.Classes.FirstOrDefault(entry => entry.Abilities.Any(ability => ability.Id == slotEdit));
            if (owner is null) continue;
            var slots = owner.Abilities.ToDictionary(ability => ability.Id, ability => ability.Slot);
            foreach (var pair in final.Where(pair => pair.Key.Tag == "fhd_class_slot" && slots.ContainsKey(pair.Key.Id)))
                slots[pair.Key.Id] = int.Parse(pair.Value, System.Globalization.CultureInfo.InvariantCulture);
            var clash = slots.Where(pair => pair.Key != slotEdit && pair.Value == slots[slotEdit]).Select(pair => pair.Key).FirstOrDefault();
            if (clash == 0) continue;
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Valid && items[i].Key == $"Skills:{slotEdit}:tag:fhd_class_slot")
                    items[i] = items[i] with { Valid = false, Error = $"La posizione {slots[slotEdit]} è già usata dall'abilità {clash} della stessa classe." };
            }
        }

        // Protezione delle baseline: la stessa decisione che prenderebbe il salvataggio.
        var edits = new List<CombatEdit>();
        foreach (var ((file, id, path), (session, value, itemIndexes)) in composed)
        {
            var decision = session.Check(id, path, value);
            if (!decision.Allowed)
            {
                foreach (var i in itemIndexes) items[i] = items[i] with { Valid = false, Error = decision.Reason, Baselines = decision.Baselines };
                continue;
            }
            if (!JsonNode.DeepEquals(session.GetValue(id, path), value)) edits.Add(new CombatEdit(session, id, path, value.DeepClone()));
        }

        var files = composed.Keys.Select(key => $"data/{key.File}.json").Distinct().Order().ToArray();
        var records = items.Where(item => item.Valid).Select(item => item.Record).Distinct().ToArray();
        var baselines = items.SelectMany(item => item.Baselines).Distinct().ToArray();
        var valid = items.Count > 0 && items.All(item => item.Valid);
        var plan = new CombatPlan
        {
            Items = items, Files = files, Records = records, Baselines = baselines, CanApply = valid && edits.Count > 0,
            Message = items.Count == 0 ? "Nessuna modifica." : !valid ? "Ci sono valori da correggere o campi protetti: non si applica nulla."
                : edits.Count == 0 ? "I valori sono uguali a quelli attuali." : $"{items.Count} modifiche su {files.Length} file, un solo Annulla.",
        };
        return (plan, edits);
    }

    private static string Show(CombatEditBinding edit, string value)
    {
        var option = edit.Options.FirstOrDefault(candidate => candidate.Value.Equals(value, StringComparison.OrdinalIgnoreCase));
        var text = option?.Label ?? value;
        return edit.Unit.Length > 0 && edit.Control is not ("select" or "boolean") ? $"{text} {edit.Unit}" : text;
    }

    private static int ReadInt(string note, string tag)
    {
        var line = note.Split('\n').LastOrDefault(row => row.TrimStart().StartsWith("<" + tag, StringComparison.Ordinal));
        var digits = new string((line ?? string.Empty).SkipWhile(character => character != ':').Skip(1).TakeWhile(character => char.IsDigit(character) || character == ' ').ToArray());
        return int.TryParse(digits.Trim(), out var value) ? value : 0;
    }

    /// <summary>Il nuovo valore della proprietà del record da scrivere (nota, campo numerico o formula), partendo dal testo di lavoro.</summary>
    private static (string Path, JsonNode? Value, string? Problem) Compose(DocumentEditSession session, CombatEditBinding edit,
        string stored, Dictionary<(string File, int Id), string> notes, Dictionary<(string File, int Id, string Property), JsonObject> objects)
    {
        switch (edit.Kind)
        {
            case "tag" or "abs":
                if (!notes.TryGetValue((edit.File, edit.RecordId), out var note))
                    note = session.GetValue(edit.RecordId, "note")?.GetValue<string>() ?? string.Empty;
                var next = edit.Kind == "tag" ? NoteEditor.SetTag(note, edit.Name, stored) : NoteEditor.SetAbs(note, edit.Name, stored);
                if (next is null) return ("note", null, $"{(edit.Kind == "tag" ? $"Il tag <{edit.Name}>" : $"La chiave {edit.Name}")} non è più nella nota del record.");
                notes[(edit.File, edit.RecordId)] = next;
                return ("note", JsonValue.Create(next), null);
            case "trait":
                var at = edit.Name.IndexOf('#');
                var index = int.Parse(edit.Name[(at + 1)..]);
                // Si riscrive l'intero elenco dei tratti con un solo valore cambiato: gli altri tratti restano identici.
                var key = (edit.File, edit.RecordId, "traits");
                if (!objects.TryGetValue(key, out var holderObject))
                {
                    holderObject = new JsonObject { ["a"] = session.GetValue(edit.RecordId, "traits")?.DeepClone() };
                    objects[key] = holderObject;
                }
                if (holderObject["a"] is not JsonArray list || index >= list.Count || list[index] is not JsonObject row
                    || $"{row["code"]}/{row["dataId"]}" != edit.Name[..at])
                    return ("traits", null, "Il tratto non è più in quella posizione del record: ricarica la pagina.");
                row["value"] = double.Parse(stored, System.Globalization.CultureInfo.InvariantCulture);
                return ("traits", list.DeepClone(), null);
            case "m0":
                var damage = Working(session, edit, "damage", objects);
                var formula = damage["formula"]?.GetValue<string>();
                var replaced = CombatDamageFormulas.WithM0Coefficient(formula, double.Parse(stored, System.Globalization.CultureInfo.InvariantCulture));
                if (replaced is null) return ("damage", null, "La formula non ha più la forma riconosciuta: Studio non la modifica.");
                damage["formula"] = replaced;
                return ("damage", damage.DeepClone(), null);
            default:
                var dot = edit.Name.IndexOf('.');
                var holder = dot > 0 ? Working(session, edit, edit.Name[..dot], objects) : null;
                var current = holder is null ? session.GetValue(edit.RecordId, edit.Name) : holder[edit.Name[(dot + 1)..]];
                JsonNode value = edit.Control switch
                {
                    "boolean" => JsonValue.Create(stored == "true"),
                    "integer" => JsonValue.Create(long.Parse(stored, System.Globalization.CultureInfo.InvariantCulture)),
                    "select" => long.TryParse(stored, out var id) ? JsonValue.Create(id) : JsonValue.Create(stored),
                    _ => decimal.Parse(stored, System.Globalization.CultureInfo.InvariantCulture) is var number && number == decimal.Truncate(number) && current is JsonValue whole && whole.TryGetValue<long>(out _)
                        ? JsonValue.Create((long)number) : JsonValue.Create((double)number),
                };
                if (holder is null) return (edit.Name, value, null);
                holder[edit.Name[(dot + 1)..]] = value;
                return (edit.Name[..dot], holder.DeepClone(), null);
        }
    }

    /// <summary>L'oggetto di un campo annidato (per esempio «damage») come lavoro in corso: più modifiche dello stesso gesto si compongono.</summary>
    private static JsonObject Working(DocumentEditSession session, CombatEditBinding edit, string property,
        Dictionary<(string File, int Id, string Property), JsonObject> objects)
    {
        var key = (edit.File, edit.RecordId, property);
        if (!objects.TryGetValue(key, out var working))
        {
            working = session.GetValue(edit.RecordId, property) as JsonObject ?? new JsonObject();
            objects[key] = working;
        }
        return working;
    }

    public void Dispose()
    {
        foreach (var session in _sessions.Values) store.Release(session);
        _sessions.Clear();
    }
}
