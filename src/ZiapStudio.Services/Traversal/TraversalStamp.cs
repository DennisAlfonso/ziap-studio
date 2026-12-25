using System.Globalization;
using System.Text.Json.Nodes;

namespace ZiapStudio.Services.Traversal;

public sealed record TraversalPlacement(JsonArray Surfaces, JsonArray Walls, int Skipped)
{
    public int Count => Surfaces.Count + Walls.Count;
}

/// <summary>Le quote che viaggiano con uno stampo di Disegno: superfici e pareti, con x e y relative all'area.</summary>
public static class TraversalStamp
{
    private const double Edge = 1e-6;
    private static double Number(JsonNode? node) => double.Parse(node!.ToJsonString(), CultureInfo.InvariantCulture);
    private static JsonNode Value(double n) => n == Math.Floor(n) ? JsonValue.Create((long)n) : JsonValue.Create(n);
    private static bool Inside(JsonObject r, double x, double y, double width, double height) =>
        Number(r["x"]) >= x - Edge && Number(r["y"]) >= y - Edge &&
        Number(r["x"]) + Number(r["w"]) <= x + width + Edge && Number(r["y"]) + Number(r["h"]) <= y + height + Edge;
    private static IEnumerable<JsonObject> Objects(JsonObject? node, string key) => (node?[key] as JsonArray)?.OfType<JsonObject>() ?? [];
    private static JsonObject Moved(JsonObject source, double dx, double dy)
    {
        var copy = source.DeepClone().AsObject();
        foreach (var rect in new[] { copy, copy["art"] as JsonObject })
            if (rect is not null) { rect["x"] = Value(Number(rect["x"]) + dx); rect["y"] = Value(Number(rect["y"]) + dy); }
        return copy;
    }

    /// <summary>Ciò che sta per intero nell'area. Il terreno più grande dell'area non ne fa parte.</summary>
    public static JsonObject? Extract(JsonObject? entry, int x, int y, int width, int height)
    {
        JsonArray Take(string key)
        {
            var list = new JsonArray();
            foreach (var item in Objects(entry, key).Where(o => Inside(o, x, y, width, height)))
            {
                var copy = Moved(item, -x, -y);
                if (copy["art"] is JsonObject art && !Inside(art, 0, 0, width, height)) copy.Remove("art");
                list.Add(copy);
            }
            return list;
        }
        var surfaces = Take("surfaces"); var walls = Take("walls");
        return surfaces.Count + walls.Count == 0 ? null : new() { ["surfaces"] = surfaces, ["walls"] = walls };
    }

    /// <summary>Scrive (o toglie, con null) il piano di un evento. Una mappa senza quote riceve il terreno.</summary>
    public static JsonObject? SetPlane(JsonObject? entry, int eventId, JsonNode? plane, bool existed, int width, int height)
    {
        if (entry is null && plane is null) return null;
        var next = entry?.DeepClone().AsObject() ?? Default(width, height);
        var events = next["events"] as JsonObject; if (events is null) next["events"] = events = [];
        if (plane is null) events.Remove(eventId.ToString()); else events[eventId.ToString()] = plane.DeepClone();
        return !existed && plane is null && JsonNode.DeepEquals(next, Default(width, height)) ? null : next;
    }

    private static JsonObject Default(int width, int height) => new()
    {
        ["tileCollision"] = false, ["fallLimitZ"] = -288,
        ["surfaces"] = new JsonArray(new JsonObject { ["id"] = "suolo", ["z"] = 0, ["x"] = 0, ["y"] = 0, ["w"] = width, ["h"] = height }),
        ["walls"] = new JsonArray(), ["events"] = new JsonObject()
    };

    /// <summary>Che cosa posare in (x, y), con nomi liberi: salta ciò che uscirebbe dalla mappa e ciò che c'è già identico.</summary>
    public static TraversalPlacement Plan(JsonObject? entry, JsonObject quotes, int x, int y, int width, int height)
    {
        var current = entry ?? Default(width, height);
        var added = new Dictionary<string, JsonArray> { ["surfaces"] = [], ["walls"] = [] };
        var names = new Dictionary<string, string>();
        var skipped = 0;
        foreach (var key in new[] { "surfaces", "walls" })
        {
            var existing = Objects(current, key).ToList();
            var used = existing.Select(o => o["id"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            foreach (var source in Objects(quotes, key))
            {
                var copy = Moved(source, x, y);
                if (!Inside(copy, 0, 0, width, height)) { skipped++; continue; }
                if (copy["art"] is JsonObject art && !Inside(art, 0, 0, width, height)) copy.Remove("art");
                if (existing.Any(o => Same(o, copy))) continue;
                // La parete «nome-sotto» segue il nuovo nome della sua piattaforma.
                var id = source["id"]!.GetValue<string>();
                if (key == "walls" && id.EndsWith("-sotto", StringComparison.Ordinal) && names.TryGetValue(id[..^6], out var renamed)) id = renamed + "-sotto";
                var free = id;
                var stem = System.Text.RegularExpressions.Regex.Replace(id, @"-\d+$", "");
                for (var n = 2; used.Contains(free); n++) free = $"{stem}-{n}";
                if (key == "surfaces") names[source["id"]!.GetValue<string>()] = free;
                copy["id"] = free; used.Add(free); added[key].Add((JsonNode)copy);
            }
        }
        return new(added["surfaces"], added["walls"], skipped);
    }

    private static bool Same(JsonObject a, JsonObject b)
    {
        var left = a.DeepClone().AsObject(); var right = b.DeepClone().AsObject(); left.Remove("id"); right.Remove("id");
        return JsonNode.DeepEquals(left, right);
    }

    /// <summary>Aggiunge ciò che è stato pianificato; le altre quote della mappa restano come sono.</summary>
    public static JsonObject? Add(JsonObject? entry, TraversalPlacement plan, int width, int height)
    {
        if (plan.Count == 0) return entry;
        var next = entry?.DeepClone().AsObject() ?? Default(width, height);
        foreach (var (key, items) in new[] { ("surfaces", plan.Surfaces), ("walls", plan.Walls) })
        {
            var list = next[key] as JsonArray; if (list is null) next[key] = list = [];
            foreach (var item in items.OfType<JsonObject>())
                if (!list.OfType<JsonObject>().Any(o => o["id"]!.GetValue<string>() == item["id"]!.GetValue<string>())) list.Add(item.DeepClone());
        }
        return next;
    }

    /// <summary>Annulla una posa: toglie per nome; se la mappa non aveva quote torna a non averne.</summary>
    public static JsonObject? Remove(JsonObject? entry, TraversalPlacement plan, bool existed, int width, int height)
    {
        if (entry is null) return null;
        var next = entry.DeepClone().AsObject();
        foreach (var (key, items) in new[] { ("surfaces", plan.Surfaces), ("walls", plan.Walls) })
        {
            var ids = items.OfType<JsonObject>().Select(o => o["id"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            if (next[key] is JsonArray list)
                foreach (var item in list.OfType<JsonObject>().Where(o => ids.Contains(o["id"]!.GetValue<string>())).ToList()) list.Remove(item);
        }
        return !existed && JsonNode.DeepEquals(next, Default(width, height)) ? null : next;
    }
}
