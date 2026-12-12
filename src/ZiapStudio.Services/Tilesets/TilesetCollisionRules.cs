using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZiapStudio.Services.Tilesets;

public static class TilesetCollisionRules
{
    public const string DraftSchema = "ziap.tileset-collisions/v1", RuntimeSchema = "fusion.tileset-collisions/v1";
    public static readonly string[] Channels = ["movement", "projectiles", "vision"];
    public static int Slot(int id) => id is >= 0 and < 1024 ? 5 + id / 256 : id is >= 1536 and < 1664 ? 4 : id is >= 2048 and < 2816 ? 0 : id is >= 2816 and < 4352 ? 1 : id is >= 4352 and < 5888 ? 2 : id is >= 5888 and < 8192 ? 3 : -1;
    public static int VariantCount(int id)
    {
        if (id < 2048) return 1;
        var kind = (id - 2048) / 48;
        return id < 2816 && kind >= 4 && kind % 2 == 1 ? 4 : id >= 4352 && id < 5888 || id >= 5888 && kind / 8 % 2 == 1 ? 16 : 48;
    }
    public static bool ValidId(int id) => Slot(id) >= 0 && (id < 2048 || (id - 2048) % 48 < VariantCount(id));
    public static JsonArray SourceNames(JsonObject tileset) => tileset["tilesetNames"]!.DeepClone().AsArray();
    public static void ValidateProfile(JsonObject profile, int size)
    {
        foreach (var channel in Channels)
        {
            if (profile[channel] is null) continue;
            if (profile[channel] is not JsonObject rule) throw new JsonException("Comportamento Pixel-Free non valido.");
            var mode = rule["mode"]?.GetValue<string>();
            if (mode is not ("inherit" or "clear" or "shapes")) throw new JsonException("Comportamento Pixel-Free non valido.");
            if (rule["shapes"] is not JsonArray shapes || shapes.Count > 512 || mode != "shapes" && shapes.Count != 0 || mode == "shapes" && shapes.Count == 0)
                throw new JsonException("Le forme non corrispondono al comportamento scelto.");
            foreach (var node in shapes)
            {
                var s = node as JsonObject ?? throw new JsonException("Forma non valida.");
                int Number(string key) => s[key] is JsonValue v && v.TryGetValue<int>(out var n) ? n : throw new JsonException("Le coordinate richiedono pixel interi.");
                var type = s["type"]?.GetValue<string>(); var x = Number("x"); var y = Number("y");
                if (type == "rect")
                {
                    var w = Number("width"); var h = Number("height");
                    if (x < 0 || y < 0 || w < 1 || h < 1 || (long)x + w > size || (long)y + h > size) throw new JsonException("Forma fuori dal tile.");
                }
                else if (type == "circle")
                {
                    var r = Number("radius");
                    if (r < 1 || x - r < 0 || y - r < 0 || (long)x + r > size || (long)y + r > size) throw new JsonException("Cerchio fuori dal tile.");
                }
                else throw new JsonException("Forma non supportata.");
            }
        }
        if (!Channels.Any(c => profile[c] is JsonObject)) throw new JsonException("Definisci almeno un comportamento.");
    }
    public static void Validate(JsonObject root, int tileSize, bool runtime = false)
    {
        if (root["schema"]?.GetValue<string>() != (runtime ? RuntimeSchema : DraftSchema) || root["tileSize"]?.GetValue<int>() != tileSize ||
            tileSize is < 8 or > 256 || root["tilesets"] is not JsonObject sets || sets.Count > 10000) throw new JsonException("Database Pixel-Free non valido.");
        foreach (var (id, value) in sets)
        {
            if (!int.TryParse(id, out var setId) || setId < 1 || setId.ToString()!=id || value is not JsonObject set || set["sourceNames"] is not JsonArray { Count: 9 } names || names.Any(n => n is not JsonValue v || !v.TryGetValue<string>(out _)) || set["tiles"] is not JsonObject tiles || tiles.Count > 8192)
                throw new JsonException("Tileset Pixel-Free non valido.");
            foreach (var (key, profile) in tiles)
            {
                if (!int.TryParse(key, out var tileId) || tileId <= 0 || tileId.ToString()!=key || !ValidId(tileId) || profile is not JsonObject p) throw new JsonException("ID tile Pixel-Free non valido.");
                ValidateProfile(p, tileSize);
            }
        }
    }
}
