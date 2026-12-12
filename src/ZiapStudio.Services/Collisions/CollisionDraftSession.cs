using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;

namespace ZiapStudio.Services.Collisions;

/// <summary>Map-local authoring, deliberately separate from effective game colliders.</summary>
public sealed class CollisionDraftSession(JsonObject root, string? contentHash, string tilesetsHash, string? identityError = null)
{
    public const string Schema = "ziap.collision-draft/v1";
    public const string RelativePath = ".ziap/collisions.draft.json";
    private JsonObject _saved = (JsonObject)root.DeepClone();
    private readonly Dictionary<int, Stack<JsonObject?>> _undo = [], _redo = [];
    public JsonObject Working { get; } = root;
    public string? ContentHash { get; private set; } = contentHash;
    public string TilesetsHash { get; private set; } = tilesetsHash;
    public string? IdentityError { get; private set; } = identityError;
    public string? RuntimeHash { get; private set; }
    public string? PublishedDraftHash { get; private set; }
    public bool IsPublished => ContentHash is not null && ContentHash == PublishedDraftHash && !IsDirty;
    public void TrackPublished(string? runtimeHash, string? draftHash) { RuntimeHash = runtimeHash; PublishedDraftHash = draftHash; }
    public int Revision { get; private set; }
    public bool IsSaving { get; private set; }
    public bool IsDirty => !JsonNode.DeepEquals(Working, _saved);
    public bool CanUndo(int mapId) => !IsSaving && _undo.GetValueOrDefault(mapId)?.Count > 0;
    public bool CanRedo(int mapId) => !IsSaving && _redo.GetValueOrDefault(mapId)?.Count > 0;
    public JsonObject? Map(int mapId) => Working["maps"]?[mapId.ToString()] as JsonObject;

    public void Apply(CollisionMapData map, int tilesetId, int tileWidth, int tileHeight, JsonObject variant, int revision)
    {
        RequireEditable(revision);
        ValidateVariant(variant, map.Map["width"]!.GetValue<int>(), map.Map["height"]!.GetValue<int>(), tileWidth, tileHeight);
        var old = Map(map.MapId);
        if (old is not null) ValidateIdentity(old, map);
        var next = old?.DeepClone().AsObject() ?? new JsonObject {
            ["sourceMapHash"] = map.SourceHash, ["width"] = map.Map["width"]!.DeepClone(),
            ["height"] = map.Map["height"]!.DeepClone(), ["tileWidth"] = tileWidth, ["tileHeight"] = tileHeight,
            ["variants"] = new JsonObject()
        };
        if (next["tileWidth"]!.GetValue<int>() != tileWidth || next["tileHeight"]!.GetValue<int>() != tileHeight)
            throw new InvalidOperationException("La misura dei tile è cambiata. Occorre rivalidare la bozza.");
        var variants = next["variants"]!.AsObject();
        if (variant["shapes"]!.AsArray().Count == 0 && variant["groundOverrides"]!.AsArray().Count == 0)
            variants.Remove(tilesetId.ToString());
        else variants[tilesetId.ToString()] = variant.DeepClone();
        JsonObject? value = variants.Count == 0 ? null : next;
        if (JsonNode.DeepEquals(old, value)) return;
        Push(_undo, map.MapId, old); _redo.Remove(map.MapId);
        SetMap(map.MapId, value); Revision++;
    }
    public bool Undo(int mapId) => Travel(mapId, _undo, _redo);
    public bool Redo(int mapId) => Travel(mapId, _redo, _undo);
    public void ApplyActor(int actorId, JsonObject? profile, int revision)
    {
        RequireEditable(revision);
        if (actorId < 1) throw new JsonException("Attore non valido.");
        if (profile is not null) ValidateActor(profile);
        var actors = Working["actors"] as JsonObject;
        if (JsonNode.DeepEquals(actors?[actorId.ToString()], profile)) return;
        if (actors is null) Working["actors"] = actors = new JsonObject();
        if (profile is null) actors.Remove(actorId.ToString()); else actors[actorId.ToString()] = profile.DeepClone();
        Revision++;
    }
    private bool Travel(int id, Dictionary<int, Stack<JsonObject?>> from, Dictionary<int, Stack<JsonObject?>> to)
    {
        if (IsSaving || from.GetValueOrDefault(id)?.Count is not > 0) return false;
        Push(to, id, Map(id)); SetMap(id, from[id].Pop()); Revision++; return true;
    }
    private static void Push(Dictionary<int, Stack<JsonObject?>> history, int id, JsonObject? map)
    {
        if (!history.TryGetValue(id, out var stack)) history[id] = stack = new();
        stack.Push(map?.DeepClone().AsObject());
        if (stack.Count > 50) history[id] = new Stack<JsonObject?>(stack.Take(50).Reverse());
    }
    private void SetMap(int id, JsonObject? map)
    {
        var maps = Working["maps"]!.AsObject();
        if (map is null) maps.Remove(id.ToString()); else maps[id.ToString()] = map.DeepClone();
    }
    private void RequireEditable(int revision)
    {
        if (IsSaving) throw new InvalidOperationException("Salvataggio in corso.");
        if (IdentityError is not null) throw new InvalidOperationException(IdentityError);
        if (Revision != revision) throw new InvalidOperationException("Bozza aggiornata: ripeti l’operazione sulla versione corrente.");
    }
    public void BeginSave() { if (IsSaving) throw new InvalidOperationException("Salvataggio già in corso."); IsSaving = true; }
    public void EndSave() => IsSaving = false;
    public void AcceptSaved(string hash) { ContentHash = hash; _saved = Working.DeepClone().AsObject(); }
    public void ReplaceRecovered(JsonObject value, string tilesetsHash, string? error)
    {
        ValidateRoot(value);
        Working.Clear(); foreach (var (key, node) in value) Working[key] = node?.DeepClone();
        TilesetsHash = tilesetsHash; IdentityError = error; _undo.Clear(); _redo.Clear(); Revision++;
    }

    public static void ValidateRoot(JsonObject root)
    {
        if (root["schema"]?.GetValue<string>() != Schema || root["maps"] is not JsonObject maps)
            throw new JsonException("Formato della bozza collisioni non supportato. Il file non sarà sovrascritto.");
        if (root["actors"] is { } actorNode)
        {
            if (actorNode is not JsonObject actors || actors.Count > 10_000) throw new JsonException("Profili attore non validi.");
            foreach (var (id, value) in actors) {
                if (!int.TryParse(id,out var actorId) || actorId < 1 || value is not JsonObject profile) throw new JsonException("Profilo attore non valido.");
                ValidateActor(profile);
            }
        }
        foreach (var (id, value) in maps)
        {
            if (!int.TryParse(id, out var number) || number <= 0 || value is not JsonObject map ||
                map["variants"] is not JsonObject variants || string.IsNullOrWhiteSpace(map["sourceMapHash"]?.GetValue<string>()))
                throw new JsonException("Identità mappa della bozza non valida.");
            var w = Integer(map, "width", 1, 4_000_000); var h = Integer(map, "height", 1, 4_000_000);
            if ((long)w * h > 4_000_000) throw new JsonException("Mappa troppo grande.");
            var tw = Integer(map, "tileWidth", 1, 1024); var th = Integer(map, "tileHeight", 1, 1024);
            foreach (var (ts, v) in variants)
            {
                if (!int.TryParse(ts, out var tileset) || tileset <= 0 || v is not JsonObject variant) throw new JsonException("Variante tileset non valida.");
                ValidateVariant(variant, w, h, tw, th);
            }
        }
    }
    public static void ValidateActor(JsonObject profile)
    {
        if (profile["body"] is not JsonObject body) throw new JsonException("Corpo attore mancante.");
        Integer(body,"dx",-1024,1024); Integer(body,"dy",-1024,1024);
        if (body["type"]?.GetValue<string>() == "c") Integer(body,"radius",1,512);
        else if (body["type"]?.GetValue<string>() == "b") { Integer(body,"width",1,1024); Integer(body,"height",1,1024); }
        else throw new JsonException("Forma del corpo non valida.");
    }
    public static void ValidateIdentity(JsonObject draft, CollisionMapData map)
    {
        if (draft["sourceMapHash"]?.GetValue<string>() != map.SourceHash ||
            !JsonNode.DeepEquals(draft["width"], map.Map["width"]) || !JsonNode.DeepEquals(draft["height"], map.Map["height"]))
            throw new InvalidOperationException($"Map{map.MapId:000}.json è cambiata rispetto alla bozza. La bozza resta conservata; rivalidala prima di editarla.");
    }
    public static void ValidateVariant(JsonObject value, int width, int height, int tw, int th)
    {
        if ((long)width * tw > int.MaxValue || (long)height * th > int.MaxValue) throw new JsonException("Dimensioni pixel della mappa non supportate.");
        if (value["shapes"] is not JsonArray shapes || shapes.Count > 10_000 ||
            value["groundOverrides"] is not JsonArray cells || cells.Count > Math.Min((long)width * height, 100_000))
            throw new JsonException("Numero di forme o celle non supportato (massimo 10.000 forme / 100.000 celle).");
        var ids = new HashSet<string>();
        foreach (var item in shapes)
        {
            if (item is not JsonObject s || s["id"]?.GetValue<string>() is not { Length: > 0 and <= 100 } id || !ids.Add(id) ||
                s["label"]?.GetValue<string>() is not { Length: <= 120 } || s["shape"] is not JsonObject g)
                throw new JsonException("Identità o geometria della forma non valida.");
            ValidateChannels(s);
            if (s["movementGroups"] is { } groupNode && (groupNode is not JsonArray groups || groups.Count is < 1 or > 5 ||
                groups.Select(n=>n?.GetValue<string>()).Distinct().Count()!=groups.Count || groups.Any(n=>n?.GetValue<string>() is not ("player" or "enemies" or "events" or "flying" or "vehicles"))))
                throw new JsonException("Categorie di movimento non valide.");
            if (s["condition"] is { } conditionNode)
            {
                if (conditionNode is not JsonObject condition || condition["value"] is not JsonValue boolValue || !boolValue.TryGetValue<bool>(out _)) throw new JsonException("Condizione collisione non valida.");
                Integer(condition,"switchId",1,999999);
            }
            var type = g["type"]?.GetValue<string>();
            var x = Integer(g, "x", 0, checked(width * tw)); var y = Integer(g, "y", 0, checked(height * th));
            if (type == "rect")
            {
                var w = Integer(g, "width", 1, checked(width * tw)); var h = Integer(g, "height", 1, checked(height * th));
                if ((long)x + w > (long)width * tw || (long)y + h > (long)height * th) throw new JsonException("Forma fuori dalla mappa.");
            }
            else if (type == "circle")
            {
                var r = Integer(g, "radius", 1, Math.Min(checked(width * tw), checked(height * th)) / 2);
                if (x - r < 0 || y - r < 0 || (long)x + r > (long)width * tw || (long)y + r > (long)height * th) throw new JsonException("Cerchio fuori dalla mappa.");
            }
            else throw new JsonException("Forma non supportata.");
        }
        var seen = new HashSet<(int, int)>();
        foreach (var item in cells)
        {
            if (item is not JsonObject c) throw new JsonException("Cella non valida.");
            var x = Integer(c, "x", 0, width - 1); var y = Integer(c, "y", 0, height - 1);
            if (!seen.Add((x, y))) throw new JsonException("Cella duplicata.");
            ValidateChannels(c);
        }
    }
    private static void ValidateChannels(JsonObject obj)
    {
        if (obj["channels"] is not JsonArray a || a.Count is < 1 or > 3 || a.Select(n => n?.GetValue<string>()).Distinct().Count() != a.Count ||
            a.Any(n => n?.GetValue<string>() is not ("movement" or "projectiles" or "vision"))) throw new JsonException("Canali collisione non validi.");
    }
    private static int Integer(JsonObject o, string key, int min, int max)
    {
        if (o[key] is not JsonValue v || !v.TryGetValue<int>(out var n) || n < min || n > max) throw new JsonException($"Valore {key} non valido.");
        return n;
    }
}
