using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZiapStudio.Services.Traversal;

/// <summary>
/// Formato di data/fusion/traversal.json, letto nel gioco da FHD_TraversalMaps: x, y, w, h in caselle, quote in pixel
/// (48 = una casella). I campi sconosciuti vengono conservati.
/// </summary>
public static class TraversalFile
{
    public const string Schema = "fhd.traversal/v1";
    public const string RelativePath = "data/fusion/traversal.json";

    public static JsonObject Empty() => new() { ["schema"] = Schema, ["maps"] = new JsonObject() };

    public static JsonObject Parse(byte[] bytes)
    {
        var span = bytes.AsSpan();
        if (span.StartsWith(Encoding.UTF8.Preamble)) span = span[3..];
        var root = JsonNode.Parse(span) as JsonObject ?? throw new JsonException("traversal.json non è un oggetto.");
        if (root["schema"]?.GetValue<string>() != Schema) throw new JsonException($"traversal.json: schema diverso da {Schema}.");
        if (root["maps"] is not JsonObject) throw new JsonException("traversal.json: manca \"maps\".");
        return root;
    }

    public static void ValidateEntry(JsonObject entry, int width, int height)
    {
        static double Number(JsonObject o, string key, string where, double? fallback = null)
        {
            if (o[key] is null && fallback is { } value) return value;
            if (o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && double.TryParse(v.ToJsonString(),
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)) return n;
            throw new InvalidOperationException($"{where}: \"{key}\" deve essere un numero.");
        }
        void Rect(JsonObject o, string where)
        {
            var x = Number(o, "x", where); var y = Number(o, "y", where); var w = Number(o, "w", where); var h = Number(o, "h", where);
            if (w <= 0 || h <= 0) throw new InvalidOperationException($"{where}: larghezza e altezza devono essere positive.");
            if (x < 0 || y < 0 || x + w > width + 1e-6 || y + h > height + 1e-6) throw new InvalidOperationException($"{where}: esce dalla mappa.");
        }
        static IEnumerable<JsonObject> Objects(JsonObject entry, string key) => entry[key] switch
        {
            null => [],
            JsonArray a when a.All(n => n is JsonObject) && a.Count <= 2000 => a.Cast<JsonObject>(),
            _ => throw new InvalidOperationException($"\"{key}\" deve essere un elenco di oggetti (massimo 2000)."),
        };
        Number(entry, "fallLimitZ", "Mappa", -288);
        if (entry["surfaces"] is not JsonArray floors) throw new InvalidOperationException("Mappa: manca \"surfaces\".");
        // Solo vuoto, senza piattaforme né cadute che portino altrove: il gioco rifiuta la voce. Per tornare piani si tolgono le quote.
        if (floors.Count == 0 && (entry["platforms"] as JsonArray)?.Count is not > 0 && (entry["falls"] as JsonArray)?.Count is not > 0)
            throw new InvalidOperationException("Senza superfici tutta la mappa sarebbe vuoto: aggiungi il suolo oppure togli le quote della mappa (torna terreno piano).");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in Objects(entry, "surfaces"))
        {
            var id = s["id"]?.GetValue<string>() ?? "";
            if (id.Length == 0 || !ids.Add(id)) throw new InvalidOperationException($"Superficie \"{id}\": serve un nome unico.");
            var where = $"Superficie {id}";
            Number(s, "z", where, 0); Rect(s, where);
            if (s["ramp"] is JsonObject ramp)
            {
                if (ramp["axis"]?.GetValue<string>() is not ("x" or "y")) throw new InvalidOperationException($"{where}: la rampa sale lungo x o y.");
                if (Number(ramp, "from", where) == Number(ramp, "to", where)) throw new InvalidOperationException($"{where}: la rampa parte e arriva alla stessa quota.");
            }
            if (s["art"] is JsonObject art) Rect(art, where + " (disegno)");
        }
        // Superfici e piattaforme mobili dividono i nomi: nel gioco si sta «sopra» un nome.
        var names = new HashSet<string>(ids, StringComparer.Ordinal);
        foreach (var p in Objects(entry, "platforms"))
        {
            var id = p["id"]?.GetValue<string>() ?? "";
            if (id.Length == 0 || !names.Add(id)) throw new InvalidOperationException($"Piattaforma mobile \"{id}\": serve un nome unico, diverso anche dalle superfici.");
            var where = $"Piattaforma mobile {id}";
            var w = Number(p, "w", where); var h = Number(p, "h", where);
            if (w <= 0 || h <= 0) throw new InvalidOperationException($"{where}: larghezza e altezza devono essere positive.");
            if (Number(p, "speed", where, 1.5) <= 0 || Number(p, "lift", where, 1.5) <= 0) throw new InvalidOperationException($"{where}: la velocità deve essere positiva.");
            if (Number(p, "wait", where, 1.5) < 0) throw new InvalidOperationException($"{where}: la sosta non può essere negativa.");
            if (p["pingpong"] is { } back && back.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidOperationException($"{where}: \"pingpong\" è vero o falso.");
            if (p["when"] is { } condition)
            {
                // Condizioni di una pagina evento: interruttore e/o variabile (almeno "atLeast").
                if (condition is not JsonObject when) throw new InvalidOperationException($"{where}: \"when\" indica un interruttore o una variabile.");
                var lever = Number(when, "switch", where, 0); var variable = Number(when, "variable", where, 0);
                if (lever < 0 || variable < 0 || lever % 1 != 0 || variable % 1 != 0 || (lever == 0 && variable == 0))
                    throw new InvalidOperationException($"{where}: \"when\" indica un interruttore o una variabile.");
                Number(when, "atLeast", where, 1);
            }
            if (p["path"] is not JsonArray path || path.Count is < 2 or > 64 || path.Any(n => n is not JsonObject))
                throw new InvalidOperationException($"{where}: servono da 2 a 64 tappe.");
            foreach (var stop in path.Cast<JsonObject>())
            {
                var x = Number(stop, "x", where); var y = Number(stop, "y", where); Number(stop, "z", where, 0);
                if (Number(stop, "wait", where, 0) < 0) throw new InvalidOperationException($"{where}: la sosta non può essere negativa.");
                if (x < 0 || y < 0 || x + w > width + 1e-6 || y + h > height + 1e-6) throw new InvalidOperationException($"{where}: una tappa esce dalla mappa.");
            }
            if (p["art"] is JsonObject drawn) Rect(drawn, where + " (disegno)");
        }
        ids.Clear();
        foreach (var w in Objects(entry, "walls"))
        {
            var id = w["id"]?.GetValue<string>() ?? "";
            if (id.Length == 0 || !ids.Add(id)) throw new InvalidOperationException($"Parete \"{id}\": serve un nome unico.");
            var where = $"Parete {id}";
            Rect(w, where);
            if (Number(w, "maxZ", where) <= Number(w, "minZ", where, 0)) throw new InvalidOperationException($"{where}: la cima deve stare sopra la base.");
        }
        if (entry["recovery"] is { } safe)
        {
            var point = safe as JsonObject ?? throw new InvalidOperationException("Punto sicuro: servono x e y.");
            var x = Number(point, "x", "Punto sicuro"); var y = Number(point, "y", "Punto sicuro");
            if (x < 0 || y < 0 || x > width || y > height) throw new InvalidOperationException("Il punto sicuro esce dalla mappa.");
        }
        ids.Clear();
        foreach (var f in Objects(entry, "falls"))
        {
            var id = f["id"]?.GetValue<string>() ?? "";
            if (id.Length == 0 || !ids.Add(id)) throw new InvalidOperationException($"Caduta \"{id}\": serve un nome unico.");
            var where = $"Caduta {id}";
            Rect(f, where);
            if (f["theme"] is { } theme && theme.ToString() is not ("cielo" or "grotta" or "nebbia" or "abisso"))
                throw new InvalidOperationException($"{where}: sfondo sconosciuto.");
            if (f["image"] is { } image && (image.ToString().Length == 0 || image.ToString().IndexOfAny(['/', '\\', '.']) >= 0))
                throw new InvalidOperationException($"{where}: l'immagine è il solo nome di un file di img/parallaxes.");
            var to = f["to"] as JsonObject ?? throw new InvalidOperationException($"{where}: manca la destinazione.");
            var map = Number(to, "mapId", where);
            if (map < 1 || map != Math.Floor(map)) throw new InvalidOperationException($"{where}: mappa di destinazione non valida.");
            if (Number(to, "x", where) < 0 || Number(to, "y", where) < 0 || Number(to, "w", where) <= 0 || Number(to, "h", where) <= 0)
                throw new InvalidOperationException($"{where}: rettangolo d'arrivo non valido.");
            if (Number(to, "height", where, 420) < 0) throw new InvalidOperationException($"{where}: l'altezza di arrivo non può essere negativa.");
        }
        ids.Clear();
        foreach (var h in Objects(entry, "holes"))
        {
            var id = h["id"]?.GetValue<string>() ?? "";
            if (id.Length == 0 || !ids.Add(id)) throw new InvalidOperationException($"Buca \"{id}\": serve un nome unico.");
            var where = $"Buca {id}";
            Number(h, "z", where, 0);
            if (h["points"] is not JsonArray points || points.Count is < 3 or > 256 || points.Any(n => n is not JsonArray { Count: 2 }))
                throw new InvalidOperationException($"{where}: servono da 3 a 256 angoli [x, y].");
            foreach (var point in points.Cast<JsonArray>())
            {
                var pair = new JsonObject { ["x"] = point[0]?.DeepClone(), ["y"] = point[1]?.DeepClone() };
                var x = Number(pair, "x", where); var y = Number(pair, "y", where);
                if (x < 0 || y < 0 || x > width + 1e-6 || y > height + 1e-6) throw new InvalidOperationException($"{where}: la forma esce dalla mappa.");
            }
        }
        if (entry["events"] is null) return;
        var events = entry["events"] as JsonObject ?? throw new InvalidOperationException("\"events\" deve essere un oggetto.");
        foreach (var (key, node) in events)
        {
            if (!int.TryParse(key, out var id) || id < 1) throw new InvalidOperationException($"Evento \"{key}\": ID non valido.");
            Number(node as JsonObject ?? throw new InvalidOperationException($"Evento {key}: manca la quota."), "z", $"Evento {key}", 0);
        }
    }

    /// <summary>Un elemento per riga, come nel file scritto a mano: le differenze in git restano leggibili.</summary>
    public static byte[] Serialize(JsonObject root)
    {
        var options = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var text = new StringBuilder();
        void Write(JsonNode? node, int depth)
        {
            var indent = new string(' ', (depth + 1) * 2);
            if (depth < 4 && node is JsonObject o && o.Count > 0)
            {
                text.Append("{\n");
                var i = 0;
                foreach (var (key, value) in o)
                {
                    text.Append(indent).Append(JsonSerializer.Serialize(key, options)).Append(": ");
                    Write(value, depth + 1);
                    text.Append(++i < o.Count ? ",\n" : "\n");
                }
                text.Append(' ', depth * 2).Append('}');
            }
            else if (depth < 4 && node is JsonArray a && a.Count > 0)
            {
                text.Append("[\n");
                for (var i = 0; i < a.Count; i++)
                    text.Append(indent).Append(a[i]?.ToJsonString(options) ?? "null").Append(i + 1 < a.Count ? ",\n" : "\n");
                text.Append(' ', depth * 2).Append(']');
            }
            else text.Append(node?.ToJsonString(options) ?? "null");
        }
        Write(root, 0);
        return Encoding.UTF8.GetBytes(text.Append('\n').ToString());
    }
}
