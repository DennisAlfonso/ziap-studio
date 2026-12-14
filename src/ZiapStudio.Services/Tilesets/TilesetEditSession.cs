using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;

namespace ZiapStudio.Services.Tilesets;

public sealed class TilesetEditSession(JsonArray native, byte[] nativeBytes, JsonObject pixel, string? draftHash, string? runtimeHash, int tileSize, string? publishedPixel = null)
{
    public JsonArray Native { get; private set; } = native;
    public JsonObject Pixel { get; private set; } = pixel;
    public byte[] NativeBytes { get; set; } = nativeBytes;
    public string NativeHash { get; set; } = TilesetWorkspaceService.Hash(nativeBytes);
    public string? DraftHash { get; set; } = draftHash;
    public string? RuntimeHash { get; set; } = runtimeHash;
    public int TileSize { get; } = tileSize;
    public string? PublishedPixel {get;set;}=publishedPixel;
    public bool PixelPublished=>PublishedPixel is not null&&PublishedPixel==Pixel["tilesets"]!.ToJsonString();
    public int Revision { get; private set; }
    public bool Saving { get; set; }
    private JsonArray _savedNative = native.DeepClone().AsArray();
    private string _savedPixel = pixel.ToJsonString();
    private readonly Dictionary<string, History> _history = new() { ["native"] = new(), ["pixel"] = new() };
    private readonly HashSet<(int Set, int Tile)> _touched = [];
    private readonly HashSet<(int Set, string Property)> _properties = [];
    public bool NativeDirty => Native.Count != _savedNative.Count ||
        _properties.Any(k => !JsonNode.DeepEquals(Property(Native, k.Set, k.Property), Property(_savedNative, k.Set, k.Property))) ||
        _touched.Any(k => Flag(Native, k.Set, k.Tile) != Flag(_savedNative, k.Set, k.Tile));
    public bool PixelDirty => Pixel.ToJsonString() != _savedPixel;
    public bool CanUndo(string mode) => !Saving && _history[Mode(mode)].Cursor > 0;
    public bool CanRedo(string mode) { var h = _history[Mode(mode)]; return !Saving && h.Cursor < h.Operations.Count; }
    public static string Mode(string value) => value is "native" or "pixel" ? value : throw new InvalidOperationException("Modalità non valida.");
    public static int Flag(JsonArray database, int set, int tile) => set >= 0 && set < database.Count && database[set]?["flags"] is JsonArray flags && tile >= 0 && tile < flags.Count ? flags[tile]?.GetValue<int>() ?? 0 : 0;
    private static JsonNode? Property(JsonArray database, int id, string property) => id < database.Count ? property == "$set" ? database[id] : database[id]?[property] : null;
    public JsonObject Set(int id) => id > 0 && id < Native.Count && Native[id] is JsonObject set ? set : throw new InvalidOperationException("Tileset non disponibile.");
    private void Check(int revision) { if (Saving || revision != Revision) throw new InvalidOperationException("La sessione è cambiata. Ripeti l'operazione."); }
    public int AddTileset(int revision)
    {
        Check(revision);
        if (Native.Count == 0) throw new JsonException("Tilesets.json deve contenere l'elemento iniziale null.");
        var id = Native.Count;
        if (id > 9999) throw new InvalidOperationException("Raggiunto il limite di 9999 tileset.");
        var flags = new JsonArray(Enumerable.Range(0, 8192).Select(i => (JsonNode?)JsonValue.Create(i == 0 ? 16 : 0)).ToArray());
        var set = new JsonObject { ["id"] = id, ["name"] = "", ["mode"] = 1, ["note"] = "", ["flags"] = flags,
            ["tilesetNames"] = new JsonArray(Enumerable.Repeat("", 9).Select(n => (JsonNode?)JsonValue.Create(n)).ToArray()) };
        var key = id + ":$set";
        Commit("native", new() { [key] = null }, new() { [key] = set });
        return id;
    }
    public static bool ValidImageName(string name) => name.Length <= 512 && !name.Contains('\\') && !name.Contains(':') &&
        !name.Any(char.IsControl) && (name.Length == 0 || name.Split('/').All(p => p.Length > 0 && p is not ("." or "..")));
    public void UpdateTileset(int tilesetId, JsonObject changes, int revision)
    {
        Check(revision); var set = Set(tilesetId);
        var before = new Dictionary<string, JsonNode?>(); var after = new Dictionary<string, JsonNode?>();
        foreach (var (property, value) in changes)
        {
            var valid = property switch
            {
                "name" or "note" => value is JsonValue text && text.TryGetValue<string>(out var s) && s.Length <= (property == "name" ? 256 : 65536),
                "mode" => value is JsonValue number && number.TryGetValue<int>(out var mode) && mode is 0 or 1,
                "tilesetNames" => value is JsonArray { Count: 9 } names && names.All(n => n is JsonValue v && v.TryGetValue<string>(out var name) && ValidImageName(name)),
                _ => false
            };
            if (!valid) throw new JsonException("Proprietà del tileset non valida: " + property);
            var key = tilesetId + ":" + property;
            before[key] = set[property]?.DeepClone(); after[key] = value!.DeepClone();
        }
        Commit("native", before, after);
    }
    public void ApplyFlags(IReadOnlyList<TilesetFlagEdit> changes, int revision)
    {
        Check(revision); if (changes.Count > 32768) throw new InvalidOperationException("Tratto troppo grande.");
        var before = new Dictionary<string, JsonNode?>(); var after = new Dictionary<string, JsonNode?>();
        foreach (var edit in changes)
        {
            Set(edit.TilesetId);
            if (!TilesetCollisionRules.ValidId(edit.TileId) || edit.Mask is not (0x1f or 1 or 2 or 4 or 8 or 0x20 or 0x40 or 0x80 or 0x100 or 0xf000) || edit.Value < 0 || (edit.Value & ~edit.Mask) != 0)
                throw new JsonException("Modifica dei flag non valida.");
            if (edit.TileId == 0 && (edit.Mask & 0x1f) != 0 && edit.Value != 0x10) continue;
            var key = edit.TilesetId + ":" + edit.TileId;
            var old = after.TryGetValue(key, out var staged) ? staged!.GetValue<int>() : Flag(Native, edit.TilesetId, edit.TileId);
            var next = (old & ~edit.Mask) | edit.Value;
            before.TryAdd(key, JsonValue.Create(Flag(Native, edit.TilesetId, edit.TileId))); after[key] = JsonValue.Create(next);
        }
        Commit("native", before, after);
    }
    public void ApplyPixel(int tilesetId, JsonObject changes, int revision)
    {
        Check(revision); var set = Set(tilesetId);
        if (changes.Count > 8192) throw new JsonException("Troppi tile in un'operazione.");
        var existing = Pixel["tilesets"]?[tilesetId.ToString()];
        if (existing is not null && !JsonNode.DeepEquals(existing["sourceNames"], set["tilesetNames"])) throw new InvalidOperationException("La grafica del tileset è cambiata: riallinea il profilo prima di modificarlo.");
        var before = new Dictionary<string, JsonNode?>(); var after = new Dictionary<string, JsonNode?>();
        foreach (var (key, value) in changes)
        {
            if (!int.TryParse(key, out var id) || id <= 0 || !TilesetCollisionRules.ValidId(id) || string.IsNullOrEmpty(set["tilesetNames"]![TilesetCollisionRules.Slot(id)]?.GetValue<string>())) throw new JsonException("Tile non assegnato al tileset.");
            if (value is not null) TilesetCollisionRules.ValidateProfile(value.AsObject(), TileSize);
            var compound = tilesetId + ":" + id;
            before[compound] = existing?["tiles"]?[key]?.DeepClone(); after[compound] = value?.DeepClone();
        }
        Commit("pixel", before, after);
    }
    private void Commit(string mode, Dictionary<string, JsonNode?> before, Dictionary<string, JsonNode?> after)
    {
        foreach (var key in after.Keys.ToArray()) if (JsonNode.DeepEquals(before[key], after[key])) { before.Remove(key); after.Remove(key); }
        if (after.Count == 0) return;
        ApplyValues(mode, after); var h = _history[mode]; h.Operations.RemoveRange(h.Cursor, h.Operations.Count - h.Cursor);
        h.Operations.Add(new(before, after)); h.Cursor++;
        while (h.Operations.Count > 100) { h.Operations.RemoveAt(0); h.Cursor--; }
        Revision++;
    }
    private void ApplyValues(string mode, Dictionary<string, JsonNode?> values)
    {
        foreach (var (key, value) in values)
        {
            var parts = key.Split(':'); var setId = int.Parse(parts[0]);
            if (mode == "native")
            {
                if (parts[1] == "$set")
                {
                    if (value is null) Native.RemoveAt(setId);
                    else if (setId == Native.Count) Native.Add(value.DeepClone());
                    else Native[setId] = value.DeepClone();
                    _properties.Add((setId, "$set"));
                }
                else if (int.TryParse(parts[1], out var tileId))
                {
                    var flags = Set(setId)["flags"]!.AsArray(); while (flags.Count <= tileId) flags.Add(0);
                    flags[tileId] = value!.DeepClone(); _touched.Add((setId, tileId));
                }
                else { Set(setId)[parts[1]] = value?.DeepClone(); _properties.Add((setId, parts[1])); }
            }
            else
            {
                var id = int.Parse(parts[1]);
                var sets = Pixel["tilesets"]!.AsObject(); var setKey = setId.ToString();
                if (value is null) { sets[setKey]?["tiles"]?.AsObject().Remove(id.ToString()); if (sets[setKey]?["tiles"] is JsonObject { Count: 0 }) sets.Remove(setKey); }
                else { sets[setKey] ??= new JsonObject { ["sourceNames"] = TilesetCollisionRules.SourceNames(Set(setId)), ["tiles"] = new JsonObject() }; sets[setKey]!["tiles"]![id.ToString()] = value.DeepClone(); }
            }
        }
    }
    public bool MoveHistory(string mode, bool redo)
    {
        mode = Mode(mode); if (!(redo ? CanRedo(mode) : CanUndo(mode))) return false;
        var h = _history[mode]; var op = h.Operations[redo ? h.Cursor++ : --h.Cursor]; ApplyValues(mode, redo ? op.After : op.Before); Revision++; return true;
    }
    public void AcceptNative(byte[] bytes) { NativeBytes = bytes; NativeHash = TilesetWorkspaceService.Hash(bytes); _savedNative = Native.DeepClone().AsArray(); _touched.Clear(); _properties.Clear(); }
    public void AcceptPixel(string hash) { DraftHash = hash; _savedPixel = Pixel.ToJsonString(); }
    public void RebasePixel(int tilesetId) { var set = Set(tilesetId); if (Pixel["tilesets"]?[tilesetId.ToString()] is not JsonObject profile) return; profile["sourceNames"] = TilesetCollisionRules.SourceNames(set); _history["pixel"] = new(); Revision++; }
    private sealed class History { public List<Operation> Operations { get; } = []; public int Cursor; }
    private sealed record Operation(Dictionary<string, JsonNode?> Before, Dictionary<string, JsonNode?> After);
}
