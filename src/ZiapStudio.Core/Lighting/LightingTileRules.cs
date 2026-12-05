using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZiapStudio.Core.Lighting;

public sealed record LightingTileSettings(string TileType, string LightType, int Id, bool Enabled, string Color, int Radius);
public sealed record LightingTileRule(string Key, int EventId, string EventName, int PageIndex, int CommandIndex, int Indent, JsonObject Arguments, bool Managed, bool Legacy);
public sealed record LightingTileCell(int X, int Y);
public sealed record LightingRegionPaintResult(int Changed, int Protected);

public sealed partial class LightingMapSession
{
    private const string TileLightMarker = "ZIAP_TILE_LIGHT_V1";

    public IReadOnlyList<LightingTileRule> GetTileRules()
    {
        var result = new List<LightingTileRule>();
        if (WorkingState["events"] is not JsonArray events) return result;
        for (var ei = 1; ei < events.Count; ei++)
        {
            if (events[ei] is not JsonObject ev || ev["pages"] is not JsonArray pages) continue;
            for (var pi = 0; pi < pages.Count; pi++)
            {
                if (pages[pi]?["list"] is not JsonArray list) continue;
                for (var ci = 0; ci < list.Count; ci++)
                {
                    var c = list[ci]; var p = c?["parameters"] as JsonArray;
                    JsonObject? args = null; var legacy = false;
                    if (c?["code"]?.GetValue<int>() == 357 && p is { Count: >= 4 } && p[0]?.GetValue<string>() == "Community_Lighting_MZ" && p[1]?.GetValue<string>() == "tileLight") args = p[3] as JsonObject;
                    else if (c?["code"]?.GetValue<int>() == 356 && p is { Count: > 0 }) { args = ParseLegacyTile(p[0]?.GetValue<string>() ?? ""); legacy = args is not null; }
                    if (args is not null) result.Add(new($"{ei}:{pi}:{ci}", ev["id"]!.GetValue<int>(), ev["name"]?.GetValue<string>() ?? "", pi, ci, c?["indent"]?.GetValue<int>() ?? 0, (JsonObject)args.DeepClone(), IsManagedTileEvent(ev), legacy));
                }
            }
        }
        return result;
    }

    public string AddTileRule(LightingTileSettings settings, LightingTileCell? cell = null)
    {
        RequireEditable(); var args = TileArguments(settings);
        var width=WorkingState["width"]!.GetValue<int>();var height=WorkingState["height"]!.GetValue<int>();
        var regionIndex=cell is null?-1:(5*height+cell.Y)*width+cell.X;
        if(cell is not null&&(settings.TileType!="region"||cell.X<0||cell.Y<0||cell.X>=width||cell.Y>=height||WorkingState["data"] is not JsonArray data||data.Count<=regionIndex||(data[regionIndex]?.GetValue<int>()??0)!=0))
            throw new InvalidOperationException("La casella deve essere valida e senza Regione. Usa il pennello per sostituire una Regione già assegnata.");
        var events = (JsonArray)WorkingState["events"]!.DeepClone(); var id = events.Count;
        // The parallel interpreter applies the rule once per map entry, then waits in
        // a native loop. Keeping the zero-radius event alive enables tile-only maps
        // when the project's Light event required parameter is true.
        events.Add(CreateEvent(id, "ZIAP · Luce tile", Wrap("light 0 #000000"), 0, 0, 4, TileControllerList(args)));
        if(cell is null)Set("/events", events);else SetBatch(new Dictionary<string,JsonNode?>{["/events"]=events,[$"/data/{regionIndex}"]=JsonValue.Create(settings.Id)});
        return $"{id}:0:1";
    }

    public void SetTileRule(string key, LightingTileSettings settings, string? gesture = null)
    {
        RequireEditable(); var source = FindTileRule(key);
        if (source.Legacy) throw new InvalidOperationException("Converti prima il comando MV con il pulsante Converti in MZ.");
        var args = (JsonObject)source.Arguments.DeepClone();
        foreach (var (name, value) in TileArguments(settings)) if (name != "brightness" || !args.ContainsKey(name)) args[name] = value?.DeepClone();
        var parts = key.Split(':'); Set($"/events/{parts[0]}/pages/{parts[1]}/list/{parts[2]}/parameters/3", args, gesture);
    }

    public void RemoveTileRule(string key)
    {
        RequireEditable(); var source = FindTileRule(key);
        if (!source.Managed) throw new InvalidOperationException("Questa regola appartiene a un evento esistente. Usa Accesa per disattivarla senza eliminare l’evento.");
        Set($"/events/{key.Split(':')[0]}", null);
    }

    public void MigrateTileRule(string key)
    {
        RequireEditable(); var source = FindTileRule(key);
        if (!source.Legacy) throw new InvalidOperationException("La regola è già un comando MZ.");
        var parts = key.Split(':'); var command = TileCommand(source.Arguments); command["indent"] = source.Indent;
        Set($"/events/{parts[0]}/pages/{parts[1]}/list/{parts[2]}", command);
    }

    public LightingRegionPaintResult PaintRegions(int regionId, IReadOnlyList<LightingTileCell> cells, bool replaceExisting = false, int? eraseOnly = null)
    {
        RequireEditable();
        if (regionId is < 0 or > 255 || eraseOnly is < 1 or > 255) throw new InvalidOperationException("Regione non valida.");
        var width = WorkingState["width"]!.GetValue<int>(); var height = WorkingState["height"]!.GetValue<int>();
        if (WorkingState["data"] is not JsonArray data || data.Count < width * height * 6) throw new InvalidOperationException("Dati mappa incompleti.");
        var unique = cells.Distinct().ToArray();
        if (unique.Any(c => c.X < 0 || c.Y < 0 || c.X >= width || c.Y >= height)) throw new InvalidOperationException("Una casella è fuori dalla mappa.");
        var changes = new Dictionary<string, JsonNode?>(); var blocked = 0;
        foreach (var c in unique)
        {
            var index = (5 * height + c.Y) * width + c.X; var old = data[index]?.GetValue<int>() ?? 0;
            if (old == regionId) continue;
            if (eraseOnly is not null ? old != eraseOnly : !replaceExisting && old != 0) { blocked++; continue; }
            changes[$"/data/{index}"] = JsonValue.Create(regionId);
        }
        SetBatch(changes); return new(changes.Count, blocked);
    }

    private LightingTileRule FindTileRule(string key) => GetTileRules().SingleOrDefault(s => s.Key == key) ?? throw new InvalidOperationException("La regola tile non esiste più.");
    private static JsonObject TileArguments(LightingTileSettings s)
    {
        if (s.TileType is not ("terrain" or "region") || s.LightType is not ("light" or "fire" or "glow") || s.Id < 1 || s.Id > (s.TileType == "terrain" ? 7 : 255) || s.Radius is < 0 or > 999999 || !Regex.IsMatch(s.Color ?? "", "^#(?:[a-fA-F0-9]{3}){1,2}$")) throw new InvalidOperationException("Configurazione luce tile non valida.");
        return new() { ["tileType"] = s.TileType, ["lightType"] = s.LightType, ["id"] = s.Id.ToString(CultureInfo.InvariantCulture), ["enabled"] = s.Enabled ? "true" : "false", ["color"] = s.Color, ["radius"] = s.Radius.ToString(CultureInfo.InvariantCulture), ["brightness"] = "0" };
    }
    private static JsonObject TileCommand(JsonObject args) => Command(357, new JsonArray("Community_Lighting_MZ", "tileLight", "Tile-Based Lighting", args.DeepClone()));
    private static JsonArray TileControllerList(JsonObject args)
    {
        var wait=Command(230,new JsonArray(60));wait["indent"]=1;
        return new(Command(108,new JsonArray(TileLightMarker)),TileCommand(args),Command(112,[]),wait,Command(413,[]),Command(0,[]));
    }
    private bool IsManagedTileEvent(JsonObject ev) => IsDedicatedShape(ev) && HasOnlyStandardFields(ev) && ev["note"]?.GetValue<string>() == Wrap("light 0 #000000") && ev["pages"]![0]!["trigger"]?.GetValue<int>() == 4 && ev["pages"]![0]!["list"] is JsonArray { Count: 6 } list && list[1]?["parameters"] is JsonArray { Count: >= 4 } p && p[3] is JsonObject args && JsonNode.DeepEquals(list, TileControllerList(args));

    private static JsonObject? ParseLegacyTile(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var match = Regex.Match(parts.FirstOrDefault() ?? "", "^(tile|region)(light|fire|glow)$", RegexOptions.IgnoreCase);
        if (!match.Success || parts.Length < 5 || !int.TryParse(parts[1], out var id) || !int.TryParse(parts[4], out var radius)) return null;
        try { return TileArguments(new(match.Groups[1].Value.Equals("tile", StringComparison.OrdinalIgnoreCase) ? "terrain" : "region", match.Groups[2].Value.ToLowerInvariant(), id, parts[2].Equals("on", StringComparison.OrdinalIgnoreCase), parts[3], radius)); }
        catch (InvalidOperationException) { return null; }
    }
}
