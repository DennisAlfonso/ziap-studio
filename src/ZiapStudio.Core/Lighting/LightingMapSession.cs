using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Editing;

namespace ZiapStudio.Core.Lighting;

public sealed record LightingSource(string Key, int EventId, string EventName, int? PageIndex, string Tag);
public sealed record LightingCommandSource(string Key, int EventId, int PageIndex, int CommandIndex, string Command, JsonObject Arguments, int Indent);

/// <summary>Only lighting sources can be changed. Event identities, other tags and commands are preserved.</summary>
public sealed partial class LightingMapSession : INotifyPropertyChanged
{
    private sealed record Edit(string Property, JsonNode? Before, JsonNode? After, string? Gesture);
    private readonly List<Edit> _history = [];
    private int _cursor;
    private JsonObject _baseline;
    private readonly Regex _tag;

    public LightingMapSession(int mapId, JsonObject root, DocumentSourceSnapshot snapshot, string noteKey)
    {
        MapId = mapId;
        WorkingState = (JsonObject)root.DeepClone();
        _baseline = (JsonObject)root.DeepClone();
        SourceSnapshot = snapshot;
        NoteKey = noteKey;
        // Community Lighting treats a blank key as Terrax compatibility mode.
        _tag = new Regex("<" + Regex.Escape(noteKey) + @":[ ]*([^>]+)>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public int MapId { get; }
    public string NoteKey { get; }
    public JsonObject WorkingState { get; }
    public DocumentSourceSnapshot SourceSnapshot { get; private set; }
    public JsonObject OriginalState => (JsonObject)_baseline.DeepClone();
    public bool IsDirty => !JsonNode.DeepEquals(_baseline, WorkingState);
    public bool IsSaving { get; private set; }
    public bool CanUndo => !IsSaving && _cursor > 0;
    public bool CanRedo => !IsSaving && _cursor < _history.Count;

    public string ExtractTag(string text)
    {
        if (NoteKey.Length == 0) return text.Trim();
        var match = _tag.Match(text);
        return match.Success ? match.Groups[1].Value.Trim() : "";
    }

    public IReadOnlyList<LightingSource> GetSources()
    {
        var result = new List<LightingSource>();
        if (WorkingState["events"] is not JsonArray events) return result;
        for (var ei = 0; ei < events.Count; ei++)
        {
            if (events[ei] is not JsonObject ev) continue;
            if (IsManagedTileEvent(ev)) continue;
            Add($"{ei}:note", null, ev["note"]?.GetValue<string>() ?? "");
            if (ev["pages"] is not JsonArray pages) continue;
            for (var pi = 0; pi < pages.Count; pi++)
                if (pages[pi]?["list"] is JsonArray list)
                    Add($"{ei}:page:{pi}", pi, FirstComment(list));
            void Add(string key, int? page, string text)
            {
                var tag = ExtractTag(text);
                var type = tag.Split(' ')[0].ToLowerInvariant();
                if (type is "light" or "fire" or "flashlight")
                    result.Add(new(key, ev["id"]!.GetValue<int>(), ev["name"]?.GetValue<string>() ?? "", page, tag));
            }
        }
        return result;
    }

    public IReadOnlyList<LightingCommandSource> GetCommands()
    {
        var result = new List<LightingCommandSource>();
        if (WorkingState["events"] is not JsonArray events) return result;
        for (var ei = 0; ei < events.Count; ei++)
        {
            if (events[ei] is not JsonObject ev || ev["pages"] is not JsonArray pages) continue;
            if (ReadManaged(ev) is not null) continue; // Controller commands belong to Quando, not the ambient command editor.
            for (var pi = 0; pi < pages.Count; pi++)
            {
                if (pages[pi]?["list"] is not JsonArray list) continue;
                for (var ci = 0; ci < list.Count; ci++)
                {
                    var command = list[ci];
                    if (command?["code"]?.GetValue<int>() != 357 || command["parameters"] is not JsonArray p ||
                        p.Count < 4 || p[0]?.GetValue<string>() != "Community_Lighting_MZ" || p[3] is not JsonObject args) continue;
                    result.Add(new($"{ei}:{pi}:{ci}", ev["id"]!.GetValue<int>(), pi, ci,
                        p[1]!.GetValue<string>(), (JsonObject)args.DeepClone(), command["indent"]?.GetValue<int>() ?? 0));
                }
            }
        }
        return result;
    }

    public void SetTag(string key, string tag, string? gesture = null)
    {
        if (tag.Contains('<') || tag.Contains('>') || tag.Contains('\n') ||
            tag.Split(' ')[0].ToLowerInvariant() is not ("light" or "fire" or "flashlight"))
            throw new InvalidOperationException("Il tag deve iniziare con light, fire o flashlight e contenere una sola riga.");
        var source = GetSources().SingleOrDefault(s => s.Key == key) ?? throw new InvalidOperationException("La sorgente luce non esiste più.");
        ValidateManagedTag(source, tag);
        var parts = key.Split(':');
        var ei = int.Parse(parts[0]);
        if (source.PageIndex is null)
        {
            var text = WorkingState["events"]![ei]!["note"]!.GetValue<string>();
            Set($"/events/{ei}/note", JsonValue.Create(ReplaceTag(text, tag)), gesture);
        }
        else
        {
            var pi = source.PageIndex.Value;
            var list = (JsonArray)WorkingState["events"]![ei]!["pages"]![pi]!["list"]!;
            var text = ReplaceTag(FirstComment(list), tag);
            var count = 1;
            while (count < list.Count && list[count]?["code"]?.GetValue<int>() == 408) count++;
            var replacement = (JsonArray)list.DeepClone();
            for (var i = 0; i < count; i++) replacement.RemoveAt(0);
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++) replacement.Insert(i, Command(i == 0 ? 108 : 408, new JsonArray(JsonValue.Create(lines[i]))));
            Set($"/events/{ei}/pages/{pi}/list", replacement, gesture);
        }
    }

    public void SetCommandArguments(string key, JsonObject arguments, string? gesture = null)
    {
        var source = GetCommands().SingleOrDefault(c => c.Key == key) ?? throw new InvalidOperationException("Il comando non esiste più.");
        // Unknown fields are retained; the panel only edits fields already owned by this command.
        var next = (JsonObject)source.Arguments.DeepClone();
        foreach (var (name, value) in arguments)
        {
            if (!next.ContainsKey(name) || value is not JsonValue scalar || !scalar.TryGetValue<string>(out _))
                throw new InvalidOperationException("Parametro del comando non valido.");
            next[name] = value.DeepClone();
        }
        var parts = key.Split(':');
        Set($"/events/{parts[0]}/pages/{parts[1]}/list/{parts[2]}/parameters/3", next, gesture);
    }

    public void SetDaynight(bool enabled)
    {
        var text = WorkingState["note"]?.GetValue<string>() ?? "";
        var existing = ExtractTag(text);
        if (existing.Length > 0 && !existing.StartsWith("daynight", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La nota mappa contiene già un altro tag CL. Modificalo nella sorgente RPG Maker.");
        var next = enabled ? ReplaceTag(text, "daynight") : NoteKey.Length == 0 ? "" : _tag.Replace(text, "", 1);
        Set("/note", JsonValue.Create(next));
    }

    public void AddAmbient(string color)
    {
        if (!Regex.IsMatch(color, @"^#(?:[0-9a-fA-F]{3}){1,2}$")) throw new InvalidOperationException("Colore non valido.");
        var events = (JsonArray)WorkingState["events"]!.DeepClone();
        var id = events.Count;
        events.Add(CreateEvent(id, "ZIAP · Ambiente", "", 0, 0, 3, new JsonArray(
            Command(357, new JsonArray("Community_Lighting_MZ", "setTint", "Set Tint", new JsonObject { ["color"] = color, ["fadeSpeed"] = "0" })),
            Command(214, []), Command(0, []))));
        Set("/events", events);
    }

    public void AddLight(int x, int y)
    {
        var width = WorkingState["width"]!.GetValue<int>();
        var height = WorkingState["height"]!.GetValue<int>();
        if (x < 0 || y < 0 || x >= width || y >= height) throw new InvalidOperationException("Posizione fuori dalla mappa.");
        var events = (JsonArray)WorkingState["events"]!.DeepClone();
        var id = events.Count;
        events.Add(CreateEvent(id, "ZIAP · Luce", Wrap("light 150 #ffe599 B25"), x, y, 0, OwnedLightList()));
        Set("/events", events);
    }

    public string AddLightToEvent(int eventId, int? pageIndex = null)
    {
        RequireEditable();
        if (WorkingState["events"] is not JsonArray events)
            throw new InvalidOperationException("La mappa non contiene un elenco eventi valido.");
        var matches = events.Select((node, index) => (Node: node as JsonObject, Index: index))
            .Where(item => item.Node?["id"]?.GetValue<int>() == eventId).ToArray();
        if (eventId <= 0 || matches.Length != 1)
            throw new InvalidOperationException("L’evento selezionato non esiste più o ha un ID ambiguo.");
        var (ev, index) = matches[0];
        if (pageIndex is not null && NoteKey.Length == 0)
            throw new InvalidOperationException("In modalità Terrax la luce va inserita nella nota dell’evento.");
        var key = pageIndex is null ? $"{index}:note" : $"{index}:page:{pageIndex}";
        if (GetSources().Any(source => source.Key == key)) return key;
        const string defaultTag = "light 150 #ffe599 B25";
        if (pageIndex is null)
        {
            var note = ev!["note"]?.GetValue<string>() ?? "";
            EnsureTagCanBeAdded(note);
            Set($"/events/{index}/note", JsonValue.Create(ReplaceTag(note, defaultTag)));
        }
        else
        {
            if (ev!["pages"] is not JsonArray pages || pageIndex < 0 || pageIndex >= pages.Count ||
                pages[pageIndex.Value]?["list"] is not JsonArray list)
                throw new InvalidOperationException("La pagina selezionata non esiste più.");
            EnsureTagCanBeAdded(FirstComment(list));
            var next = (JsonArray)list.DeepClone();
            if (next.Count > 0 && next[0]?["code"]?.GetValue<int>() == 108)
            {
                var count = 1;
                while (count < next.Count && next[count]?["code"]?.GetValue<int>() == 408) count++;
                var comment = Command(408, new JsonArray(JsonValue.Create(Wrap(defaultTag))));
                comment["indent"] = next[0]?["indent"]?.GetValue<int>() ?? 0;
                next.Insert(count, comment);
            }
            else next.Insert(0, Command(108, new JsonArray(JsonValue.Create(Wrap(defaultTag)))));
            Set($"/events/{index}/pages/{pageIndex}/list", next);
        }
        return key;
    }

    private void EnsureTagCanBeAdded(string text)
    {
        if (ExtractTag(text).Length > 0)
            throw new InvalidOperationException("Questa destinazione contiene già un altro tag di Community Lighting. Scegli una pagina o una destinazione diversa.");
    }

    public bool Undo() { if (!CanUndo) return false; Apply(_history[--_cursor].Property, _history[_cursor].Before); Notify(); return true; }
    public bool Redo() { if (!CanRedo) return false; var edit = _history[_cursor++]; Apply(edit.Property, edit.After); Notify(); return true; }
    public void Discard() { RequireEditable();WorkingState.Clear(); foreach (var (key, value) in _baseline) WorkingState[key] = value?.DeepClone(); _history.Clear(); _cursor = 0; Notify(); }
    public void AcceptSaved(DocumentSourceSnapshot snapshot) { SourceSnapshot = snapshot; _baseline = (JsonObject)WorkingState.DeepClone(); _history.Clear(); _cursor = 0; Notify(nameof(SourceSnapshot)); }
    public void BeginSave() { RequireEditable();IsSaving=true;Notify(nameof(IsSaving)); }
    public void EndSave() { IsSaving=false;Notify(nameof(IsSaving)); }
    private void RequireEditable() { if(IsSaving)throw new InvalidOperationException("Salvataggio in corso. Attendi prima di modificare la mappa."); }

    private void Set(string path, JsonNode? value, string? gesture = null)
    {
        RequireEditable();
        var old = Read(path);
        if (JsonNode.DeepEquals(old, value)) return;
        if (_cursor < _history.Count) _history.RemoveRange(_cursor, _history.Count - _cursor);
        if (gesture is not null && _cursor > 0 && _history[^1].Property == path && _history[^1].Gesture == gesture)
            _history[^1] = _history[^1] with { After = value?.DeepClone() };
        else { _history.Add(new(path, old?.DeepClone(), value?.DeepClone(), gesture)); _cursor++; }
        Apply(path, value);
        Notify();
    }

    private JsonNode? Read(string path)
    {
        JsonNode? node = WorkingState;
        foreach (var part in path.Split('/').Skip(1)) node = node is JsonArray a ? a[int.Parse(part)] : node?[part];
        return node;
    }

    private void Apply(string path, JsonNode? value)
    {
        if (path.Length == 0) { foreach (var (key, entry) in value!.AsObject()) Apply(key, entry); return; }
        var parts = path.Split('/').Skip(1).ToArray();
        JsonNode node = WorkingState;
        foreach (var part in parts.SkipLast(1)) node = node is JsonArray a ? a[int.Parse(part)]! : node[part]!;
        if (node is JsonArray array) array[int.Parse(parts[^1])] = value?.DeepClone(); else node[parts[^1]] = value?.DeepClone();
    }

    private void SetBatch(IReadOnlyDictionary<string, JsonNode?> changes)
    {
        RequireEditable(); if (changes.Count == 0) return;
        var before = new JsonObject(); var after = new JsonObject();
        foreach (var (path, value) in changes) { before[path] = Read(path)?.DeepClone(); after[path] = value?.DeepClone(); }
        if (_cursor < _history.Count) _history.RemoveRange(_cursor, _history.Count - _cursor);
        _history.Add(new("", before, after, null)); _cursor++; Apply("", after); Notify();
    }

    private string Wrap(string tag) => NoteKey.Length == 0 ? tag : $"<{NoteKey}: {tag}>";
    private string ReplaceTag(string text, string tag) => NoteKey.Length == 0 ? tag : _tag.IsMatch(text)
        ? _tag.Replace(text, _ => Wrap(tag), 1) : text + (text.Length == 0 || text.EndsWith('\n') ? "" : "\n") + Wrap(tag);
    private void Notify(string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    private static string FirstComment(JsonArray list)
    {
        if (list.Count == 0 || list[0]?["code"]?.GetValue<int>() != 108) return "";
        var lines = new List<string> { list[0]?["parameters"]?[0]?.GetValue<string>() ?? "" };
        for (var i = 1; i < list.Count && list[i]?["code"]?.GetValue<int>() == 408; i++) lines.Add(list[i]?["parameters"]?[0]?.GetValue<string>() ?? "");
        return string.Join('\n', lines);
    }
    private static JsonObject Command(int code, JsonArray parameters) => new() { ["code"] = code, ["indent"] = 0, ["parameters"] = parameters };
    private static JsonObject CreateEvent(int id, string name, string note, int x, int y, int trigger, JsonArray list) => new()
    {
        ["id"] = id, ["name"] = name, ["note"] = note, ["x"] = x, ["y"] = y,
        ["pages"] = new JsonArray(new JsonObject
        {
            ["conditions"] = new JsonObject { ["actorId"] = 1, ["actorValid"] = false, ["itemId"] = 1, ["itemValid"] = false, ["selfSwitchCh"] = "A", ["selfSwitchValid"] = false, ["switch1Id"] = 1, ["switch1Valid"] = false, ["switch2Id"] = 1, ["switch2Valid"] = false, ["variableId"] = 1, ["variableValid"] = false, ["variableValue"] = 0 },
            ["directionFix"] = true, ["image"] = new JsonObject { ["tileId"] = 0, ["characterName"] = "", ["direction"] = 2, ["pattern"] = 1, ["characterIndex"] = 0 },
            ["list"] = list, ["moveFrequency"] = 3, ["moveRoute"] = new JsonObject { ["list"] = new JsonArray(new JsonObject { ["code"] = 0, ["parameters"] = new JsonArray() }), ["repeat"] = true, ["skippable"] = false, ["wait"] = false },
            ["moveSpeed"] = 3, ["moveType"] = 0, ["priorityType"] = 0, ["stepAnime"] = false, ["through"] = true, ["trigger"] = trigger, ["walkAnime"] = false
        })
    };
}
