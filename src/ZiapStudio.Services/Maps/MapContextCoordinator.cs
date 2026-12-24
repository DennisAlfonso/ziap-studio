using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZiapStudio.Services.Maps;

/// <summary>Presentation context in tile units; isolated by project and map, independent of authoring drafts.</summary>
public sealed class MapContextCoordinator
{
    public static JsonObject AtPoint(JsonObject? previous,int mapId,int x,int y,double zoom,double? centerX=null,double? centerY=null)
    {
        if(x<0||y<0||x>9999||y>9999)throw new InvalidOperationException("Coordinate del punto non valide.");
        var context=previous?["mapId"]?.GetValue<int>()==mapId?previous.DeepClone().AsObject():new JsonObject();context["schema"]=Schema;context["mapId"]=mapId;context["centerX"]=centerX??x+.5;context["centerY"]=centerY??y+.5;context["focusX"]=x+.5;context["focusY"]=y+.5;context["zoom"]=zoom;
        context["selection"]=new JsonObject{["area"]=new JsonObject{["x"]=x,["y"]=y,["width"]=1,["height"]=1}};
        return Normalize(context);
    }
    public const string Schema = "ziap.map-context/v1";
    public static readonly IReadOnlyDictionary<string, string> Resources = new Dictionary<string, string>
    { ["drawing"] = "mapdrawing://workspace/", ["lighting"] = "lighting://workspace/", ["collisions"] = "collisions://workspace/", ["story"] = "fusionstory://workspace/", ["traversal"] = "traversal://workspace/" };
    private readonly Dictionary<string, Dictionary<int, JsonObject>> _maps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, JsonObject> _latest = new(StringComparer.OrdinalIgnoreCase);
    public JsonObject? Latest(string root) => _latest.GetValueOrDefault(Path.GetFullPath(root))?.DeepClone().AsObject();
    public JsonObject? ForMap(string root, int id) => _maps.GetValueOrDefault(Path.GetFullPath(root))?.GetValueOrDefault(id)?.DeepClone().AsObject();
    public JsonObject Publish(string root, JsonObject value)
    {
        var context = Normalize(value); var key = Path.GetFullPath(root); var id = context["mapId"]!.GetValue<int>();
        if (!_maps.TryGetValue(key, out var maps)) _maps[key] = maps = [];
        var scenario = maps.GetValueOrDefault(id)?["scenario"]?.DeepClone().AsObject() ?? new JsonObject();
        if (context["scenario"] is JsonObject incoming) foreach (var (name, data) in incoming) scenario[name] = data?.DeepClone();
        context["scenario"] = scenario; maps[id] = context.DeepClone().AsObject(); _latest[key] = context.DeepClone().AsObject(); return context;
    }
    public static double Number(JsonObject value, string key, double fallback = double.NaN) => value[key] is JsonValue n && n.GetValueKind() == JsonValueKind.Number &&
        double.TryParse(n.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : fallback;
    public static JsonObject Normalize(JsonObject value)
    {
        if (value.ToJsonString().Length > 256 * 1024 || value["schema"]?.GetValue<string>() != Schema) throw new InvalidOperationException("Contesto mappa non valido.");
        var mapId = Number(value, "mapId");
        if (mapId < 1 || mapId > 9999 || Math.Truncate(mapId) != mapId || !double.IsFinite(mapId)) throw new InvalidOperationException("Mappa del contesto non valida.");
        var result = new JsonObject { ["schema"] = Schema, ["mapId"] = (int)mapId };
        foreach (var key in new[] { "centerX", "centerY", "zoom", "focusX", "focusY" })
        {
            var number = Number(value, key);
            if (!double.IsFinite(number) || Math.Abs(number) > 1_000_000 || key == "zoom" && number is < .04 or > 24) throw new InvalidOperationException("Coordinate o zoom del contesto non validi.");
            result[key] = number;
        }
        if (value["selection"] is JsonObject selection)
        {
            var target = new JsonObject();
            foreach (var key in new[] { "eventId", "page", "commonEventId" })
                if (selection[key] is not null)
                { var n = Number(selection, key); if (!double.IsFinite(n) || n < 1 || n > 999999 || Math.Truncate(n) != n) throw new InvalidOperationException("Selezione del contesto non valida."); target[key] = (int)n; }
            if (selection["area"] is JsonObject area)
            {
                var rect = new JsonObject();
                foreach (var key in new[] { "x", "y", "width", "height" })
                { var n = Number(area, key); if (!double.IsFinite(n) || n < (key is "width" or "height" ? 1 : 0) || n > 9999 || Math.Truncate(n) != n) throw new InvalidOperationException("Area del contesto non valida."); rect[key] = (int)n; }
                target["area"] = rect;
            }
            result["selection"] = target;
        }
        if (value["scenario"] is JsonObject scenario)
        {
            var normalized = new JsonObject();
            foreach (var key in new[] { "switches", "variables", "selfSwitches", "lights" })
            {
                if (!scenario.ContainsKey(key)) continue;
                if (scenario[key] is not JsonObject dictionary || dictionary.Count > 2000) throw new InvalidOperationException("Scenario del contesto non valido.");
                var entries = new JsonObject();
                foreach (var (id, data) in dictionary)
                {
                    var target = id;
                    if (key == "selfSwitches")
                    {
                        var parts = id.Replace(':', ',').Split(',');
                        if (parts.Length == 3) { if (parts[0] != ((int)mapId).ToString(CultureInfo.InvariantCulture)) continue; parts = parts[1..]; }
                        target = string.Join(',', parts);
                        if (!Regex.IsMatch(target, "^[1-9][0-9]{0,5},[ABCD]$")) throw new InvalidOperationException("Self Switch del contesto non valido.");
                    }
                    else if (key != "lights" && (!int.TryParse(id, out var n) || n < 1 || n > 999999)) throw new InvalidOperationException("ID scenario non valido.");
                    else if (key == "lights" && id.Length is < 1 or > 100) throw new InvalidOperationException("ID luce non valido.");
                    if (data is not JsonValue scalar || (key == "variables" ? scalar.GetValueKind() is not (JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False) : !scalar.TryGetValue<bool>(out _))) throw new InvalidOperationException("Valore scenario non valido.");
                    if (scalar.GetValueKind() == JsonValueKind.Number && (!double.TryParse(scalar.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var numeric) || !double.IsFinite(numeric))) throw new InvalidOperationException("Variabile numerica del contesto non valida.");
                    entries[target] = data.DeepClone();
                }
                normalized[key] = entries;
            }
            foreach (var key in new[] { "hour", "playerX", "playerY", "actorId", "direction", "tilesetId", "skillId" })
                if (scenario.ContainsKey(key))
                {
                    if (scenario[key] is null) { normalized[key] = null; continue; }
                    var n = Number(scenario, key);
                    if (!double.IsFinite(n) || Math.Abs(n) > 1_000_000 || key == "hour" && n is < 0 or > 24 || key == "direction" && !new[] { 2d, 4d, 6d, 8d }.Contains(n) ||
                        key is "actorId" or "tilesetId" or "skillId" && (n < 1 || Math.Truncate(n) != n)) throw new InvalidOperationException("Valore scenario non valido: " + key);
                    normalized[key] = n;
                }
            if (scenario["enabled"] is JsonValue enabled && enabled.TryGetValue<bool>(out var active)) normalized["enabled"] = active;
            result["scenario"] = normalized;
        }
        return result;
    }
}
