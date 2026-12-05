using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Core.Fusion.Enemies;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Localization;

namespace ZiapStudio.Services.Fusion.Enemies;

/// <summary>
/// Carica il workspace Nemici: Enemies.json, FusionCombat.json, la mappa dei prefab e tutto ciò
/// che serve a dire dove un nemico è usato. Legge soltanto; le modifiche passano dalla sessione.
/// </summary>
public sealed partial class FusionEnemyWorkspaceService
{
    public const string ResourceUri = "rpgmaker://database/enemies";

    private readonly FileSystemService _fileSystem;
    private readonly RpgMakerPluginRegistryService _pluginRegistry;
    private readonly CompositeLocalizationTextResolver? _textResolver;

    public FusionEnemyWorkspaceService(
        FileSystemService fileSystem,
        RpgMakerPluginRegistryService pluginRegistry,
        CompositeLocalizationTextResolver? textResolver = null)
    {
        _fileSystem = fileSystem;
        _pluginRegistry = pluginRegistry;
        _textResolver = textResolver;
    }

    /// <summary>I nomi del database possono essere chiavi di localizzazione («{db[1].items…}»): si mostrano tradotti.</summary>
    private async Task<IReadOnlyDictionary<int, string>> LocalizeAsync(
        string projectPath,
        IReadOnlyDictionary<int, string> names,
        CancellationToken cancellationToken)
    {
        if (_textResolver is null || !names.Values.Any(name => name.Contains('{')))
        {
            return names;
        }
        var result = new Dictionary<int, string>(names.Count);
        foreach (var (id, name) in names)
        {
            var display = name;
            if (name.Contains('{'))
            {
                try
                {
                    display = (await _textResolver.ResolveAsync(projectPath, name, cancellationToken: cancellationToken)).DisplayText;
                }
                catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
                {
                }
            }
            result[id] = display;
        }
        return result;
    }

    [GeneratedRegex(@"<\s*ABS\s*:\s*(\d+)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex AbsEventTagRegex();

    [GeneratedRegex(@"^Map(\d{3})\.json$", RegexOptions.IgnoreCase)]
    private static partial Regex MapFileRegex();

    public async Task<FusionEnemyWorkspaceDocument> LoadAsync(
        ZiapProject project,
        DocumentDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(descriptor);
        var data = Path.Combine(project.Path, "data");
        var diagnostics = new List<FusionEnemyDiagnostic>();

        var enemies = await LoadSourceAsync(Path.Combine(data, "Enemies.json"), cancellationToken);
        if (enemies is not { Root: JsonArray })
        {
            throw new JsonException("Enemies.json non contiene l'elenco dei nemici.");
        }

        var combat = await LoadSourceAsync(Path.Combine(data, "FusionCombat.json"), cancellationToken, diagnostics);
        if (combat is not null && combat.Root is not JsonObject)
        {
            diagnostics.Add(LoadWarning("combat.invalid-root", "FusionCombat.json non contiene un oggetto: le sezioni Fusion sono disattivate."));
            combat = null;
        }

        var spawnMapId = ResolveSpawnMapId(combat?.Root as JsonObject);
        Source? spawnMap = null;
        if (spawnMapId > 0)
        {
            spawnMap = await LoadSourceAsync(Path.Combine(data, MapFileName(spawnMapId)), cancellationToken, diagnostics);
            if (spawnMap is null || spawnMap.Root["events"] is not JsonArray)
            {
                diagnostics.Add(LoadWarning(
                    "spawn-map.unavailable",
                    $"La mappa dei prefab ({MapFileName(spawnMapId)}) non è leggibile: i prefab non si possono controllare né creare."));
                spawnMap = null;
            }
        }

        var mapNames = await LoadNamesAsync(Path.Combine(data, "MapInfos.json"), cancellationToken);
        var plugins = await LoadPluginsAsync(project, cancellationToken);
        return new FusionEnemyWorkspaceDocument
        {
            Descriptor = descriptor,
            ProjectPath = project.Path,
            EnemySourceRoot = enemies.Root,
            EnemySourceSnapshot = enemies.Snapshot,
            CombatSourceRoot = combat?.Root,
            CombatSourceSnapshot = combat?.Snapshot,
            SpawnMapSourceRoot = spawnMap?.Root,
            SpawnMapSourceSnapshot = spawnMap?.Snapshot,
            SpawnMapId = spawnMap is null ? 0 : spawnMapId,
            SpawnMapName = spawnMap is null
                ? string.Empty
                : mapNames.TryGetValue(spawnMapId, out var spawnMapName) && spawnMapName.Length > 0
                    ? $"{spawnMapName} (Map{spawnMapId:000})"
                    : $"Map{spawnMapId:000}",
            Lookups = new FusionEnemyLookups
            {
                Items = await LocalizeAsync(project.Path, await LoadNamesAsync(Path.Combine(data, "Items.json"), cancellationToken), cancellationToken),
                Weapons = await LocalizeAsync(project.Path, await LoadNamesAsync(Path.Combine(data, "Weapons.json"), cancellationToken), cancellationToken),
                Armors = await LocalizeAsync(project.Path, await LoadNamesAsync(Path.Combine(data, "Armors.json"), cancellationToken), cancellationToken),
                Skills = await LocalizeAsync(project.Path, await LoadNamesAsync(Path.Combine(data, "Skills.json"), cancellationToken), cancellationToken),
                Animations = await LoadNamesAsync(Path.Combine(data, "Animations.json"), cancellationToken),
                Elements = await LocalizeAsync(project.Path, await LoadElementsAsync(Path.Combine(data, "System.json"), cancellationToken), cancellationToken),
                FlyingBonuses = plugins.FlyingBonuses,
                ScalingProfiles = (combat?.Root["scalingProfiles"] as JsonObject)?.Select(pair => pair.Key).ToArray() ?? [],
            },
            Plugins = plugins.Facts,
            Usages = await ScanMapsAsync(data, spawnMap is null ? 0 : spawnMapId, mapNames, cancellationToken),
            EntityUsages = await ScanFusionUsagesAsync(data, cancellationToken),
            LoadDiagnostics = diagnostics,
        };
    }

    public static string MapFileName(int mapId) =>
        string.Create(CultureInfo.InvariantCulture, $"Map{mapId:000}.json");

    /// <summary>La mappa da cui Fusion evoca i prefab: quella dichiarata più spesso in <c>spawn.sourceMapId</c>.</summary>
    private static int ResolveSpawnMapId(JsonObject? combat) =>
        (combat?["enemies"] as JsonObject ?? [])
            .Select(pair => (int)(FusionBossJson.AsNumber(pair.Value?["spawn"]?["sourceMapId"]) ?? 0))
            .Where(mapId => mapId > 0)
            .GroupBy(mapId => mapId)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .Select(group => group.Key)
            .FirstOrDefault();

    private sealed record Source(JsonNode Root, DocumentSourceSnapshot Snapshot);

    private async Task<Source?> LoadSourceAsync(
        string path,
        CancellationToken cancellationToken,
        List<FusionEnemyDiagnostic>? diagnostics = null)
    {
        if (!_fileSystem.FileExists(path))
        {
            if (diagnostics is null)
            {
                throw new FileNotFoundException($"{Path.GetFileName(path)} non esiste nel progetto.", path);
            }
            return null;
        }
        var bytes = await _fileSystem.ReadAllBytesAsync(path, cancellationToken);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(bytes);
        }
        catch (JsonException) when (diagnostics is not null)
        {
            diagnostics.Add(LoadWarning("source.unreadable", $"{Path.GetFileName(path)} non è un JSON valido e non è stato caricato."));
            return null;
        }
        if (root is null)
        {
            return null;
        }
        return new Source(root, new DocumentSourceSnapshot
        {
            SourcePath = path,
            LoadedAtUtc = DateTimeOffset.UtcNow,
            LastWriteTimeUtc = _fileSystem.GetLastWriteTimeUtc(path),
            Length = bytes.LongLength,
            ContentHash = Convert.ToHexString(SHA256.HashData(bytes)),
        });
    }

    private async Task<IReadOnlyDictionary<int, string>> LoadNamesAsync(string path, CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, string>();
        if (!_fileSystem.FileExists(path))
        {
            return result;
        }
        try
        {
            using var document = JsonDocument.Parse(await _fileSystem.ReadAllBytesAsync(path, cancellationToken));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return result;
            }
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("id", out var id) && id.TryGetInt32(out var value) && value > 0)
                {
                    result[value] = item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                        ? name.GetString() ?? string.Empty
                        : string.Empty;
                }
            }
        }
        catch (JsonException)
        {
            // Un database illeggibile toglie solo i nomi: gli ID restano visibili come «#n».
        }
        return result;
    }

    private async Task<IReadOnlyDictionary<int, string>> LoadElementsAsync(string path, CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, string>();
        if (!_fileSystem.FileExists(path))
        {
            return result;
        }
        try
        {
            using var document = JsonDocument.Parse(await _fileSystem.ReadAllBytesAsync(path, cancellationToken));
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("elements", out var elements) &&
                elements.ValueKind == JsonValueKind.Array)
            {
                var index = 0;
                foreach (var element in elements.EnumerateArray())
                {
                    if (index > 0 && element.ValueKind == JsonValueKind.String && element.GetString() is { Length: > 0 } name)
                    {
                        result[index] = name;
                    }
                    index++;
                }
            }
        }
        catch (JsonException)
        {
        }
        return result;
    }

    private async Task<(FusionEnemyPluginFacts Facts, IReadOnlyDictionary<int, string> FlyingBonuses)> LoadPluginsAsync(
        ZiapProject project,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<RpgMakerPluginRegistration> registrations;
        try
        {
            registrations = await _pluginRegistry.LoadAsync(project, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            registrations = [];
        }
        bool Active(string name) => registrations.Any(plugin =>
            plugin.IsActive && RpgMakerPluginRegistryService.PluginNameEquals(plugin.Name, name));
        var facts = new FusionEnemyPluginFacts
        {
            FusionCombat = Active("ZDP_FusionCombat"),
            AlphaAbs = Active("Alpha_ABSZ"),
            FlyingBonuses = Active("Alpha_ABSZ_Ext_FlyingBonuses"),
            ExtendedLoot = Active("PKD_ExtendedLoot"),
            EnemyLevels = Active("VisuMZ_3_EnemyLevels") || Active("YEP_EnemyLevels"),
            AttackTelegraph = Active("FHD_EnemyAttackTelegraph"),
            Encyclopedia = Active("CGMZ_Encyclopedia"),
        };
        var bonuses = new Dictionary<int, string>();
        var bonusPlugin = registrations.FirstOrDefault(plugin =>
            RpgMakerPluginRegistryService.PluginNameEquals(plugin.Name, "Alpha_ABSZ_Ext_FlyingBonuses"));
        if (bonusPlugin is not null &&
            bonusPlugin.Parameters.TryGetValue("enemies_afterDeathBonuses:structA", out var raw))
        {
            try
            {
                var list = JsonNode.Parse(raw) as JsonArray ?? [];
                for (var index = 0; index < list.Count; index++)
                {
                    var entry = FusionBossJson.AsString(list[index]) is { } text ? JsonNode.Parse(text) as JsonObject : null;
                    bonuses[index + 1] = DescribeBonus(entry);
                }
            }
            catch (JsonException)
            {
            }
        }
        return (facts, bonuses);
    }

    /// <summary>«BonusGreen · vita 32|V»: l'immagine e ciò che la sfera dà quando viene raccolta.</summary>
    private static string DescribeBonus(JsonObject? entry)
    {
        if (entry is null)
        {
            return string.Empty;
        }
        string Value(string key) => FusionBossJson.AsString(entry[key])?.Trim() ?? string.Empty;
        var parts = new List<string>();
        foreach (var (key, label) in new[] { ("hpGainE", "vita"), ("mpGainE", "tecnica"), ("expGainE", "esperienza"), ("goldGainE", "Rod") })
        {
            if (Value(key) is { Length: > 0 } amount && amount != "0")
            {
                parts.Add($"{label} {amount}");
            }
        }
        if (Value("actionSA:str") is { Length: > 0 } action)
        {
            parts.Add($"azione {action}");
        }
        var image = Value("image:str");
        return parts.Count == 0 ? image : $"{image} · {string.Join(", ", parts)}";
    }

    /// <summary>Gli eventi delle mappe che piazzano un nemico a mano (commento <c>&lt;ABS:n&gt;</c>).</summary>
    private async Task<IReadOnlyDictionary<int, IReadOnlyList<FusionEnemyUsage>>> ScanMapsAsync(
        string dataPath,
        int spawnMapId,
        IReadOnlyDictionary<int, string> mapNames,
        CancellationToken cancellationToken)
    {
        var usages = new Dictionary<int, List<FusionEnemyUsage>>();
        if (!_fileSystem.DirectoryExists(dataPath))
        {
            return new Dictionary<int, IReadOnlyList<FusionEnemyUsage>>();
        }
        foreach (var path in _fileSystem.EnumerateFiles(dataPath, "Map*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            var match = MapFileRegex().Match(Path.GetFileName(path));
            if (!match.Success)
            {
                continue;
            }
            var mapId = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if (mapId == spawnMapId)
            {
                continue;
            }
            var bytes = await _fileSystem.ReadAllBytesAsync(path, cancellationToken);
            // Quasi tutte le mappe non hanno nemici: si evita di analizzarle se il tag non compare.
            if (bytes.AsSpan().IndexOf("<ABS:"u8) < 0)
            {
                continue;
            }
            Dictionary<int, int> counts;
            try
            {
                counts = CountPlacements(bytes);
            }
            catch (JsonException)
            {
                continue;
            }
            var mapLabel = mapNames.TryGetValue(mapId, out var mapName) && mapName.Length > 0
                ? $"{mapName} (Map{mapId:000})"
                : $"Map{mapId:000}";
            foreach (var (enemyId, count) in counts)
            {
                if (!usages.TryGetValue(enemyId, out var list))
                {
                    usages[enemyId] = list = [];
                }
                list.Add(new FusionEnemyUsage("Mappa", mapLabel, count == 1 ? "1 evento" : $"{count} eventi"));
            }
        }
        return usages.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<FusionEnemyUsage>)pair.Value);
    }

    private static Dictionary<int, int> CountPlacements(byte[] mapBytes)
    {
        var counts = new Dictionary<int, int>();
        using var document = JsonDocument.Parse(mapBytes);
        if (!document.RootElement.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array)
        {
            return counts;
        }
        foreach (var mapEvent in events.EnumerateArray())
        {
            if (mapEvent.ValueKind != JsonValueKind.Object ||
                !mapEvent.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            var seen = new HashSet<int>();
            foreach (var page in pages.EnumerateArray())
            {
                if (page.ValueKind != JsonValueKind.Object ||
                    !page.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                foreach (var command in list.EnumerateArray())
                {
                    if (command.ValueKind != JsonValueKind.Object ||
                        !command.TryGetProperty("code", out var code) || !code.TryGetInt32(out var value) || value is not (108 or 408) ||
                        !command.TryGetProperty("parameters", out var parameters) || parameters.ValueKind != JsonValueKind.Array ||
                        parameters.GetArrayLength() == 0 || parameters[0].ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }
                    foreach (Match tag in AbsEventTagRegex().Matches(parameters[0].GetString() ?? string.Empty))
                    {
                        seen.Add(int.Parse(tag.Groups[1].Value, CultureInfo.InvariantCulture));
                    }
                }
            }
            foreach (var enemyId in seen)
            {
                counts[enemyId] = counts.GetValueOrDefault(enemyId) + 1;
            }
        }
        return counts;
    }

    /// <summary>Dove una chiave Fusion è richiamata: ondate e azioni degli scontri, ruoli delle arene.</summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlyList<FusionEnemyUsage>>> ScanFusionUsagesAsync(
        string dataPath,
        CancellationToken cancellationToken)
    {
        var usages = new Dictionary<string, List<FusionEnemyUsage>>(StringComparer.OrdinalIgnoreCase);
        void Add(string entityId, FusionEnemyUsage usage)
        {
            if (!usages.TryGetValue(entityId, out var list))
            {
                usages[entityId] = list = [];
            }
            if (!list.Contains(usage))
            {
                list.Add(usage);
            }
        }

        foreach (var (fileName, collection, kind) in new[]
                 {
                     ("FusionEncounters.json", "encounters", "Scontro"),
                     ("FusionArenas.json", "arenas", "Arena"),
                 })
        {
            var path = Path.Combine(dataPath, fileName);
            if (!_fileSystem.FileExists(path))
            {
                continue;
            }
            try
            {
                using var document = JsonDocument.Parse(await _fileSystem.ReadAllBytesAsync(path, cancellationToken));
                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    !document.RootElement.TryGetProperty(collection, out var records) ||
                    records.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                foreach (var record in records.EnumerateObject())
                {
                    var label = record.Value.ValueKind == JsonValueKind.Object &&
                        record.Value.TryGetProperty("displayName", out var displayName) &&
                        displayName.ValueKind == JsonValueKind.String &&
                        displayName.GetString() is { Length: > 0 } text
                            ? $"{text} ({record.Name})"
                            : record.Name;
                    CollectEntityReferences(record.Value, null, (entityId, detail) =>
                        Add(entityId, new FusionEnemyUsage(kind, label, detail)));
                }
            }
            catch (JsonException)
            {
            }
        }
        return usages.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<FusionEnemyUsage>)pair.Value,
            StringComparer.OrdinalIgnoreCase);
    }

    private static void CollectEntityReferences(JsonElement element, string? context, Action<string, string> report)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String && property.Name is "enemyId" or "entityId")
                    {
                        if (property.Value.GetString() is { Length: > 0 } entityId)
                        {
                            report(entityId, context ?? "Richiamato direttamente");
                        }
                    }
                    else if (property.Name is "waveProfiles" or "bindings" && property.Value.ValueKind == JsonValueKind.Object)
                    {
                        var prefix = property.Name == "waveProfiles" ? "Ondata" : "Ruolo";
                        foreach (var child in property.Value.EnumerateObject())
                        {
                            CollectEntityReferences(child.Value, $"{prefix} «{child.Name}»", report);
                        }
                    }
                    else
                    {
                        CollectEntityReferences(property.Value, context, report);
                    }
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectEntityReferences(item, context, report);
                }
                break;
        }
    }

    private static FusionEnemyDiagnostic LoadWarning(string code, string message) => new()
    {
        Severity = FusionEnemyDiagnosticSeverity.Warning,
        Code = code,
        Message = message,
    };
}
