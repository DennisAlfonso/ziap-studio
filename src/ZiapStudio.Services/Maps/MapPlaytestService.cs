using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

public sealed record MapPlaytestScene(int MapId, JsonObject Map, JsonObject? Maps = null, JsonObject? Collisions = null, JsonObject? Lighting = null);

/// <summary>Shared map playtests: project-local presets, process-local map and database overrides.</summary>
public sealed class MapPlaytestService(ProjectWriteCoordinator? writes = null)
{
    public const string RelativePath = ".ziap/map-playtest.json";
    private const string Schema = "ziap.map-playtest/v1";
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, JsonObject> LastChoices = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim PresetWrites = new(1, 1);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static async Task<JsonNode> Read(string root, string path) => JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, path)))!;
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public async Task<JsonObject> LoadAsync(string root)
    {
        var path = Path.Combine(root, RelativePath);
        var bytes = File.Exists(path) ? await File.ReadAllBytesAsync(path) : null;
        if (bytes?.Length > 1024 * 1024) throw new InvalidOperationException("File dei preset troppo grande.");
        var saved = bytes is null ? new JsonObject { ["schema"] = Schema, ["presets"] = new JsonArray() } : JsonNode.Parse(bytes)!.AsObject();
        if (saved["schema"]?.GetValue<string>() != Schema || saved["presets"] is not JsonArray { Count: <= 100 } presets)
            throw new InvalidOperationException("File dei preset di prova non valido.");
        var system = await Read(root, "data/System.json");
        var actors = (await Read(root, "data/Actors.json")).AsArray();
        var result = saved.DeepClone().AsObject();
        result["hash"] = bytes is null ? null : Hash(bytes);
        result["actors"] = new JsonArray(actors.OfType<JsonObject>().Select(a => (JsonNode)new JsonObject { ["id"] = a["id"]!.DeepClone(), ["name"] = a["name"]!.DeepClone() }).ToArray());
        result["defaultActorId"] = system["partyMembers"] is JsonArray { Count: > 0 } party ? party[0]?.DeepClone() : result["actors"]!.AsArray().FirstOrDefault()?["id"]?.DeepClone();
        result["switchNames"] = system["switches"]!.DeepClone(); result["variableNames"] = system["variables"]!.DeepClone();
        result["last"] = LastChoices.GetValueOrDefault(Path.GetFullPath(root))?.DeepClone();
        return result;
    }

    public async Task<JsonObject> SavePresetAsync(string root, JsonObject request, bool remove = false)
    {
        await PresetWrites.WaitAsync();
        try { return await SavePresetCoreAsync(root, request, remove); }
        finally { PresetWrites.Release(); }
    }
    private async Task<JsonObject> SavePresetCoreAsync(string root, JsonObject request, bool remove)
    {
        var current = await LoadAsync(root);
        if (current["hash"]?.GetValue<string>() != request["hash"]?.GetValue<string>())
            throw new InvalidOperationException("Preset cambiati in un altro editor. Riapri Prova da qui per ricaricarli.");
        var entries = current["presets"]!.AsArray(); var id = request["id"]?.GetValue<string>();
        var old = entries.OfType<JsonObject>().FirstOrDefault(p => p["id"]?.GetValue<string>() == id);
        if (!string.IsNullOrEmpty(id) && old is null) throw new InvalidOperationException("Preset non trovato. Ricarica l’elenco.");
        if (remove) { if (old is null) throw new InvalidOperationException("Preset non trovato."); entries.Remove(old); }
        else
        {
            var name = request["name"]?.GetValue<string>()?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 100) throw new InvalidOperationException("Assegna un nome al preset (massimo 100 caratteri).");
            if (entries.OfType<JsonObject>().Any(p => p != old && string.Equals(p["name"]?.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Esiste già un preset con questo nome.");
            ValidateState(request, current);
            if (old is null && entries.Count >= 100) throw new InvalidOperationException("Limite di 100 preset raggiunto.");
            var preset = new JsonObject { ["id"] = old?["id"]?.DeepClone() ?? JsonValue.Create(Guid.NewGuid().ToString("N")), ["name"] = name,
                ["switches"] = request["switches"]?.DeepClone() ?? new JsonObject(), ["variables"] = request["variables"]?.DeepClone() ?? new JsonObject() };
            if (old is null) entries.Add(preset); else entries[entries.IndexOf(old)] = preset;
        }
        var data = new JsonObject { ["schema"] = Schema, ["presets"] = entries.DeepClone() };
        var path = Path.Combine(root, RelativePath); var bytes = JsonSerializer.SerializeToUtf8Bytes(data, Options);
        if (bytes.Length > 1024 * 1024) throw new InvalidOperationException("Limite di spazio dei preset raggiunto.");
        var coordinator = writes ?? new ProjectWriteCoordinator(new FileSystemService());
        if (writes is null) coordinator.OpenProject(root);
        await coordinator.WriteAsync(new() { ProjectRoot = root, TargetPath = path, Contents = bytes, ValidateJson = true,
            ExpectedContentHash = current["hash"]?.GetValue<string>(), Operation = current["hash"] is null ? ProjectWriteOperation.CreateNew : ProjectWriteOperation.ReplaceExisting });
        return await LoadAsync(root);
    }

    private static void ValidateState(JsonObject request, JsonObject catalog)
    {
        foreach (var (key, names) in new[] { ("switches", "switchNames"), ("variables", "variableNames") })
        {
            if (request[key] is null) continue;
            if (request[key] is not JsonObject values || values.Count > 500) throw new InvalidOperationException("Troppi valori nel preset.");
            foreach (var (id, value) in values)
            {
                if (!int.TryParse(id, out var n) || n < 1 || n >= catalog[names]!.AsArray().Count || id != n.ToString()) throw new InvalidOperationException($"ID {key} non valido: {id}.");
                if (key == "switches" ? value is not JsonValue b || !b.TryGetValue<bool>(out _) : value is not JsonValue v || v.GetValueKind() != JsonValueKind.Number || !double.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) || Math.Truncate(number) != number || Math.Abs(number) > 9007199254740991)
                    throw new InvalidOperationException($"Valore {key} #{id} non valido.");
            }
        }
    }

    public async Task<string> PrepareAsync(string root, JsonObject request, MapPlaytestScene scene, string assetsRoot, string? storageRoot = null)
    {
        var catalog = await LoadAsync(root); ValidateState(request, catalog);
        var x = request["x"]!.GetValue<int>(); var y = request["y"]!.GetValue<int>(); var direction = request["direction"]!.GetValue<int>(); var actorId = request["actorId"]!.GetValue<int>();
        if (request["mapId"]?.GetValue<int>() != scene.MapId || x < 0 || y < 0 || x >= scene.Map["width"]!.GetValue<int>() || y >= scene.Map["height"]!.GetValue<int>() || !new[] { 2, 4, 6, 8 }.Contains(direction))
            throw new InvalidOperationException("Posizione di partenza non valida per la mappa corrente.");
        if (!catalog["actors"]!.AsArray().Any(a => a!["id"]!.GetValue<int>() == actorId)) throw new InvalidOperationException("Personaggio non disponibile.");
        var bridge = Path.Combine(root, "js/plugins/zenkaiDevPlugins/ZDP_ZiapArenaPlaytest.js");
        if (!File.Exists(bridge) || !(await File.ReadAllTextAsync(bridge)).Contains("ZIAP_MAP_PLAYTEST_V1", StringComparison.Ordinal)) throw new InvalidOperationException("Aggiorna il bootstrap ZDP_ZiapArenaPlaytest del progetto per usare Prova da qui.");
        var registry = new RpgMakerPluginRegistryService(new FileSystemService());
        var project = new ZiapStudio.Core.Models.ZiapProject { Id = "map-playtest", Name = "Map playtest", ProjectType = "rpgmaker-mz", Path = root };
        if (!await registry.IsActiveAsync(project, "ZDP_ZiapArenaPlaytest")) throw new InvalidOperationException("Attiva ZDP_ZiapArenaPlaytest nel progetto.");
        if (scene.Collisions is not null && !await registry.IsActiveAsync(project, "ZDP_FusionCollisions")) throw new InvalidOperationException("Attiva il bridge Fusion Collisioni per provare questa bozza.");
        if (scene.Lighting is { } light && (light["schemaVersion"]?.GetValue<int>() != 1 || light["mapId"]?.GetValue<int>() != scene.MapId)) throw new InvalidOperationException("Snapshot luci non valido.");
        var id = Guid.NewGuid().ToString("N");
        var folder = Path.Combine(storageRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zenkaiverse", "ZIAP Studio", "map-playtest"), id);
        Directory.CreateDirectory(folder);
        var preview = new JsonObject { ["runtimePath"] = Path.Combine(assetsRoot, "EditorUi/map-playtest-runtime.js"), ["actorId"] = actorId,
            ["switches"] = request["switches"]?.DeepClone() ?? new JsonObject(), ["variables"] = request["variables"]?.DeepClone() ?? new JsonObject() };
        if (request["psychic"] is JsonObject psychic)
        {
            var test = new JsonObject { ["grant"] = psychic["grant"]?.GetValue<bool>() == true, ["open"] = psychic["open"]?.GetValue<bool>() == true };
            if (psychic["puzzle"] is JsonObject draft)
            {
                var puzzle = draft.DeepClone().AsObject();
                if (string.IsNullOrEmpty(puzzle["id"]?.GetValue<string>())) { puzzle["id"] = "rp-draft"; puzzle["titleKey"] = "rpDraftTitle"; puzzle["order"] = 9999; }
                var title = psychic["title"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(title)) title = "Bozza";
                var (errors, _) = PsychicResonanceCatalogService.Check(puzzle, title);
                if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
                test["puzzle"] = puzzle; test["title"] = title;
            }
            preview["psychic"] = test;
        }
        async Task Write(string name, JsonObject value) { var path = Path.Combine(folder, name + ".json"); await File.WriteAllTextAsync(path, value.ToJsonString(Options)); preview[name + "Path"] = path; }
        await Write("map", scene.Map);
        if (scene.Maps is not null) { await Write("maps", scene.Maps); preview["mapsRuntimePath"] = Path.Combine(assetsRoot, "MapRuntime/ZDP_FusionMaps.js"); }
        if (scene.Collisions is not null) await Write("collisions", scene.Collisions);
        var session = new JsonObject { ["schemaVersion"] = 1, ["sessionId"] = id, ["expiresAt"] = DateTimeOffset.UtcNow.AddMinutes(15), ["arenaId"] = "map-preview", ["mode"] = "mapOnly",
            ["mapId"] = scene.MapId, ["playerX"] = x, ["playerY"] = y, ["direction"] = direction, ["mapPreview"] = preview };
        if (scene.Lighting is { } lighting)
        {
            var snapshot = lighting.DeepClone().AsObject();
            var scenario = snapshot["previewScenario"] as JsonObject ?? new JsonObject();
            scenario["switches"] = preview["switches"]!.DeepClone(); scenario["variables"] = preview["variables"]!.DeepClone();
            snapshot["previewScenario"] = scenario.DeepClone(); snapshot["freeze"] = false;
            var statePath = Path.Combine(folder, "lighting.state.json"); await File.WriteAllTextAsync(statePath, snapshot.ToJsonString(Options));
            session["lightingPreview"] = new JsonObject { ["mapPath"] = preview["mapPath"]!.DeepClone(), ["statePath"] = statePath, ["outputPath"] = folder, ["freeze"] = false };
        }
        var sessionPath = Path.Combine(folder, "session.json"); await File.WriteAllTextAsync(sessionPath, session.ToJsonString(Options)); return sessionPath;
    }

    public async Task<string> LaunchAsync(string root, JsonObject request, MapPlaytestScene scene, string assetsRoot)
    {
        var arena = new FusionArenaPlaytestService(); var settings = await arena.LoadSettingsAsync(root);
        var executable = File.Exists(settings.RuntimeExecutable) ? settings.RuntimeExecutable : arena.DiscoverRuntimeExecutables().FirstOrDefault();
        if (executable is null) throw new FileNotFoundException("Configura nw.exe nel playtest Arena di Studio.");
        var path = await PrepareAsync(root, request, scene, assetsRoot);
        var start = arena.CreateStartInfo(executable, root, path); start.Environment.Remove(FusionArenaPlaytestService.SessionPayloadEnvironmentVariable);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Avvio del runtime non riuscito.");
        var choice = new JsonObject(); foreach (var key in new[] { "mapId", "x", "y", "direction", "actorId", "switches", "variables" }) choice[key] = request[key]?.DeepClone();
        LastChoices[Path.GetFullPath(root)] = choice;
        return Path.GetDirectoryName(path)!;
    }
}
