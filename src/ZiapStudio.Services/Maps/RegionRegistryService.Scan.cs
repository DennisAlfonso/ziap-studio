using System.Text.Json;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Integrations;

namespace ZiapStudio.Services.Maps;

public sealed partial class RegionRegistryService
{
    private sealed record Consumer(string System, string Source, int? MapId = null, bool Enabled = true);
    private sealed record MapUsage(int MapId, string Name, int Cells, int X, int Y);
    private sealed class Usage
    {
        public Dictionary<int, List<Consumer>> Consumers { get; } = [];
        public Dictionary<int, List<MapUsage>> Maps { get; } = [];
        public void Add(int id, string system, string source, int? mapId = null, bool enabled = true)
        {
            if (id is < 1 or > 255) return;
            if (!Consumers.TryGetValue(id, out var list)) Consumers[id] = list = [];
            var value = new Consumer(system, source, mapId, enabled); if (!list.Contains(value)) list.Add(value);
        }
    }
    private async Task<Usage> ScanAsync(string root, List<string> warnings)
    {
        var result = new Usage();
        var plugins = Array.Empty<RpgMakerPluginRegistration>();
        try { plugins = (await new RpgMakerPluginRegistryService(files).LoadAsync(new ZiapProject { Id = "region-registry", Name = "Regioni", ProjectType = KnownProjectTypes.RpgMakerMz, Path = root })).ToArray(); }
        catch (Exception e) when (e is JsonException or IOException) { warnings.Add("Plugin non analizzati: " + e.Message); }
        foreach (var plugin in plugins)
        {
            foreach (var (key, value) in plugin.Parameters)
            {
                try { using var parsed = JsonDocument.Parse(value); Parameters(parsed.RootElement, key, key); }
                catch (JsonException) { if (IsRegionParameter(key)) foreach (var id in Ids(value)) result.Add(id, plugin.Name, "js/plugins.js · " + key, enabled: plugin.IsActive); }
            }
            if (plugin.Name.EndsWith("OcRam_Core", StringComparison.OrdinalIgnoreCase) && plugin.Parameters.GetValueOrDefault("Region passabilities") == "true")
                foreach (var key in new[] { "Allow ALL", "Allow player", "Allow events", "Block ALL", "Block player", "Block events" })
                    foreach (var id in Ids(plugin.Parameters.GetValueOrDefault(key, ""))) result.Add(id, plugin.Name, "js/plugins.js · " + key, enabled: plugin.IsActive);
            void Parameters(JsonElement value, string key, string path, int depth = 0)
            {
                if (depth > 10) return;
                if (value.ValueKind == JsonValueKind.Object)
                    foreach (var p in value.EnumerateObject()) Parameters(p.Value, p.Name, path + " / " + p.Name, depth + 1);
                else if (IsRegionParameter(key))
                    foreach (var id in Ids(value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText())) result.Add(id, plugin.Name, "js/plugins.js · " + path, enabled: plugin.IsActive);
                else if (value.ValueKind == JsonValueKind.Array)
                    foreach (var element in value.EnumerateArray()) Parameters(element, key, path, depth + 1);
                else if (value.ValueKind == JsonValueKind.String && value.GetString() is { } text && (text.StartsWith('{') || text.StartsWith('[')))
                    try { using var nested = JsonDocument.Parse(text); Parameters(nested.RootElement, key, path, depth + 1); } catch (JsonException) { }
            }
        }
        var dataRoot = Path.Combine(root, "data");
        var mapNames = new Dictionary<int,string>();
        await Read(Path.Combine(dataRoot,"MapInfos.json"), array =>
        {
            if(array.ValueKind==JsonValueKind.Array)foreach(var entry in array.EnumerateArray().Where(e=>e.ValueKind==JsonValueKind.Object))mapNames[Int(entry,"id")]=String(entry,"name");
        });
        if (files.DirectoryExists(dataRoot))
            foreach (var path in files.EnumerateFiles(dataRoot, "Map*.json").Where(p => Regex.IsMatch(Path.GetFileName(p), "^Map[0-9]+\\.json$", RegexOptions.IgnoreCase)).Order())
            {
                var name = Path.GetFileName(path);
                if (!int.TryParse(name.AsSpan(3, name.Length - 8), out var id)) { warnings.Add(name + ": ID mappa non valido."); continue; }
                await Read(path, map =>
                {
                    var width = Int(map, "width"); var height = Int(map, "height"); var count = (long)width * height;
                    if (width > 0 && height > 0 && count <= int.MaxValue / 6 && map.TryGetProperty("data", out var cells) && cells.ValueKind == JsonValueKind.Array && cells.GetArrayLength() >= count * 6)
                    {
                        var grouped = new Dictionary<int, (int Count, int First)>(); var i = 0;
                        foreach (var cell in cells.EnumerateArray())
                        {
                            if (i >= count * 5 && i < count * 6 && cell.TryGetInt32(out var region) && region is >= 1 and <= 255)
                            { var old = grouped.GetValueOrDefault(region, (0, i - (int)count * 5)); grouped[region] = (old.Item1 + 1, old.Item2); }
                            i++;
                        }
                        foreach (var (region, tally) in grouped)
                        {
                            if (!result.Maps.TryGetValue(region, out var list)) result.Maps[region] = list = [];
                            list.Add(new(id, mapNames.GetValueOrDefault(id, String(map, "displayName") is { Length: > 0 } display ? display : name), tally.Count, tally.First % width, tally.First / width));
                        }
                    }
                    else warnings.Add(name + ": layer Regioni incompleto; conteggio non disponibile.");
                    if (map.TryGetProperty("encounterList", out var encounters) && encounters.ValueKind == JsonValueKind.Array)
                        foreach (var encounter in encounters.EnumerateArray())
                            if (encounter.TryGetProperty("regionSet", out var ids)) foreach (var region in Ids(ids.GetRawText())) result.Add(region, "Incontri RPG Maker MZ", name + " · truppa " + Int(encounter, "troopId"), id);
                    if (map.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array)
                        foreach (var ev in events.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object))
                            if (ev.TryGetProperty("pages", out var pages) && pages.ValueKind == JsonValueKind.Array)
                            { var page = 0; foreach (var p in pages.EnumerateArray()) { page++; Commands(p, name + $" · EV{Int(ev, "id"):000} · pagina {page}", id); } }
                });
            }
        await Read(Path.Combine(dataRoot, "CommonEvents.json"), array =>
        {
            if (array.ValueKind == JsonValueKind.Array)
                foreach (var ev in array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)) Commands(ev, "CommonEvents.json · CE" + Int(ev, "id"), null);
        });
        await Read(Path.Combine(dataRoot, "Skills.json"), array =>
        {
            if (array.ValueKind != JsonValueKind.Array) return;
            var enabled = plugins.Any(p => p.IsActive && p.Name.Contains("Alpha_ABSZ", StringComparison.OrdinalIgnoreCase));
            foreach (var skill in array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object))
                foreach (Match m in Regex.Matches(String(skill, "note"), @"^\s*noPassRegions\s*:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                    foreach (var region in Ids(m.Groups[1].Value)) result.Add(region, "Alpha ABS · proiettili abilità", $"Skills.json · #{Int(skill, "id")} {String(skill, "name")}", enabled: enabled);
        });
        await Read(Path.Combine(dataRoot, "FusionArenas.json"), value => RegionReferences(value, "FusionArenas.json", "Fusion Arena · posizionamento", "ZDP_FusionArena"));
        await Read(Path.Combine(dataRoot, "FusionEncounters.json"), value => RegionReferences(value, "FusionEncounters.json", "Fusion Encounters · posizionamento", "ZDP_FusionMechanics"));
        return result;

        async Task Read(string path, Action<JsonElement> action)
        {
            if (!files.FileExists(path)) return;
            try
            {
                if (files.GetFileLength(path) > 64 * 1024 * 1024) throw new JsonException("File troppo grande.");
                using var document = JsonDocument.Parse(await files.ReadAllBytesAsync(path)); action(document.RootElement);
            }
            catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or FormatException) { warnings.Add(Path.GetFileName(path) + " non analizzato completamente: " + e.Message); }
        }
        void Commands(JsonElement page, string source, int? mapId)
        {
            if (!page.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array) return;
            var index = 0;
            var enabled = plugins.Any(p => p.IsActive && p.Name.EndsWith("Community_Lighting_MZ", StringComparison.OrdinalIgnoreCase));
            foreach (var command in list.EnumerateArray())
            {
                index++;
                if (!command.TryGetProperty("parameters", out var p) || p.ValueKind != JsonValueKind.Array) continue;
                if (Int(command, "code") == 357 && p.GetArrayLength() >= 4 && p[0].GetString() == "Community_Lighting_MZ" && p[1].GetString() == "tileLight" && p[3].ValueKind == JsonValueKind.Object && String(p[3], "tileType") == "region")
                    foreach (var id in Ids(String(p[3], "id"))) result.Add(id, "Community Lighting · luce Regione (condizionale)", source + " · comando " + index, mapId, enabled);
                if (Int(command, "code") == 356 && p.GetArrayLength() > 0)
                {
                    var match = Regex.Match(p[0].GetString() ?? "", @"^region(?:light|fire|glow)\s+(\d+)\b", RegexOptions.IgnoreCase);
                    if (match.Success) result.Add(int.Parse(match.Groups[1].Value), "Community Lighting · comando MV legacy", source + " · comando " + index, mapId, false);
                }
            }
        }
        void RegionReferences(JsonElement value, string path, string system, string pluginName, int depth = 0)
        {
            if (depth > 20) return;
            if (value.ValueKind == JsonValueKind.Array) { var i = 0; foreach (var item in value.EnumerateArray()) RegionReferences(item, path + $"/{i++}", system, pluginName, depth + 1); }
            if (value.ValueKind != JsonValueKind.Object) return;
            foreach (var p in value.EnumerateObject())
                if (p.NameEquals("regionId") && p.Value.TryGetInt32(out var id)) result.Add(id, system, path + "/regionId", enabled: plugins.Any(p => p.IsActive && p.Name.EndsWith(pluginName, StringComparison.OrdinalIgnoreCase)));
                else if (p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) RegionReferences(p.Value, path + "/" + p.Name, system, pluginName, depth + 1);
        }
    }
    private static bool IsRegionParameter(string name) => Regex.IsMatch(name, @"regions?(?:ids?)?(?::[^:]*)?$", RegexOptions.IgnoreCase) || name.Equals("enemies_noPassVision:intA", StringComparison.OrdinalIgnoreCase);
    private static IEnumerable<int> Ids(string text)
    {
        text = text.Trim();
        try
        {
            using var parsed = JsonDocument.Parse(text);
            if (parsed.RootElement.ValueKind == JsonValueKind.String) text = parsed.RootElement.GetString()!;
            else if (parsed.RootElement.ValueKind == JsonValueKind.Array) text = string.Join(',', parsed.RootElement.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.GetRawText()));
        }
        catch (JsonException) { }
        var values = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return values.All(v => int.TryParse(v, out var n) && n is >= 0 and <= 255) ? values.Select(int.Parse).Where(n=>n>0).Distinct() : [];
    }
    private static int Int(JsonElement value, string name) => value.TryGetProperty(name, out var p) && p.TryGetInt32(out var n) ? n : 0;
    private static string String(JsonElement value, string name) => value.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
}
