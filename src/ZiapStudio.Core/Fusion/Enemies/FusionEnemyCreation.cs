using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;

namespace ZiapStudio.Core.Fusion.Enemies;

/// <summary>Cosa serve per creare un nemico a partire da uno esistente.</summary>
public sealed record FusionEnemyCreationDraft
{
    public string Name { get; init; } = string.Empty;

    /// <summary>La chiave in FusionCombat.json (es. <c>vermiglioCorazzato</c>).</summary>
    public string EntityId { get; init; } = string.Empty;

    /// <summary>Il nemico di Enemies.json da cui copiare statistiche, abilità e nota.</summary>
    public int ModelEnemyId { get; init; }

    /// <summary>Lo slot di Enemies.json da usare; 0 = il primo libero.</summary>
    public int EnemyId { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Crea anche il prefab sulla mappa di evocazione, copiando quello del modello.</summary>
    public bool CreatePrefab { get; init; } = true;
}

public sealed record FusionEnemyCreationResult
{
    public string? Error { get; init; }

    public int EnemyId { get; init; }

    public string EntityId { get; init; } = string.Empty;

    /// <summary>L'evento creato sulla mappa di evocazione; 0 se non è stato creato.</summary>
    public int PrefabEventId { get; init; }

    public bool Succeeded => Error is null;

    public static FusionEnemyCreationResult Fail(string error) => new() { Error = error };
}

/// <summary>
/// Crea un nemico completo in un solo passo di annulla: scheda in Enemies.json (in uno slot
/// libero), voce in FusionCombat.json e prefab sulla mappa di evocazione. Nulla viene scritto
/// su disco: tutto resta nella sessione finché non si salva.
/// </summary>
public static partial class FusionEnemyCreation
{
    public const string DefaultSpawnAdapter = "alphaABS";

    [GeneratedRegex(@"<\s*ABS\s*:\s*(\d+)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex AbsEventTagRegex();

    [GeneratedRegex(@"<\s*FusionPrefab\s*:\s*[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex FusionPrefabTagRegex();

    [GeneratedRegex(@"^<\s*(\w+)\s*:[^>]*>$")]
    private static partial Regex EventParameterRegex();

    /// <summary>I prefab di una mappa: gli eventi con un commento <c>&lt;ABS:n&gt;</c>.</summary>
    public static IReadOnlyList<FusionEnemyPrefab> ReadPrefabs(JsonNode? map, int mapId)
    {
        if (map?["events"] is not JsonArray events)
        {
            return [];
        }
        var result = new List<FusionEnemyPrefab>();
        foreach (var node in events)
        {
            if (node is not JsonObject mapEvent || mapEvent["pages"] is not JsonArray pages)
            {
                continue;
            }
            var comments = pages.OfType<JsonObject>()
                .SelectMany(page => page["list"] as JsonArray ?? [])
                .OfType<JsonObject>()
                .Where(command => FusionBossJson.AsNumber(command["code"]) is 108 or 408)
                .Select(command => FusionBossJson.AsString((command["parameters"] as JsonArray)?.FirstOrDefault()) ?? string.Empty)
                .ToArray();
            var match = comments.Select(comment => AbsEventTagRegex().Match(comment)).FirstOrDefault(candidate => candidate.Success);
            if (match is null)
            {
                continue;
            }
            var image = (pages.FirstOrDefault() as JsonObject)?["image"] as JsonObject;
            result.Add(new FusionEnemyPrefab
            {
                MapId = mapId,
                EventId = (int)(FusionBossJson.AsNumber(mapEvent["id"]) ?? 0),
                Name = FusionBossJson.AsString(mapEvent["name"]) ?? string.Empty,
                EnemyId = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                CharacterName = FusionBossJson.AsString(image?["characterName"]) ?? string.Empty,
                CharacterIndex = (int)(FusionBossJson.AsNumber(image?["characterIndex"]) ?? 0),
                Direction = (int)(FusionBossJson.AsNumber(image?["direction"]) ?? 2),
                Pattern = (int)(FusionBossJson.AsNumber(image?["pattern"]) ?? 1),
                Overrides = comments
                    .Select(comment => comment.Trim())
                    .Where(comment => EventParameterRegex().Match(comment) is { Success: true } parameter &&
                        !parameter.Groups[1].Value.Equals("ABS", StringComparison.OrdinalIgnoreCase))
                    .ToArray(),
            });
        }
        return result;
    }

    /// <summary>
    /// Gli slot di Enemies.json utilizzabili: nome vuoto, nessuna voce Fusion, nessun prefab e
    /// nessun uso nelle mappe (<paramref name="reservedEnemyIds"/>).
    /// </summary>
    public static IReadOnlyList<int> FreeSlots(
        FusionEnemyEditor editor,
        IReadOnlySet<int> reservedEnemyIds)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(reservedEnemyIds);
        if (editor.Session.WorkingStateOf(FusionBossDataSource.Enemies) is not JsonArray records)
        {
            return [];
        }
        var linked = editor.Entities().Select(entity => entity.EnemyId).ToHashSet();
        return records.OfType<JsonObject>()
            .Where(record => string.IsNullOrWhiteSpace(FusionBossJson.AsString(record["name"])))
            .Select(record => (int)(FusionBossJson.AsNumber(record["id"]) ?? 0))
            .Where(id => id > 0 && !linked.Contains(id) && !reservedEnemyIds.Contains(id))
            .Order()
            .ToArray();
    }

    public static FusionEnemyCreationResult Create(
        FusionEnemyEditor editor,
        FusionEnemyCreationDraft draft,
        int spawnMapId,
        IReadOnlySet<int> reservedEnemyIds)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(draft);
        var session = editor.Session;
        var name = draft.Name.Trim();
        if (name.Length == 0)
        {
            return FusionEnemyCreationResult.Fail("Scrivi il nome del nemico.");
        }
        if (editor.Record(draft.ModelEnemyId) is not { } model ||
            string.IsNullOrWhiteSpace(FusionBossJson.AsString(model["name"])))
        {
            return FusionEnemyCreationResult.Fail("Scegli il nemico da cui partire.");
        }
        var entityId = draft.EntityId.Trim();
        var tags = draft.Tags.Select(tag => tag.Trim()).Where(tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (editor.HasCombat)
        {
            if (editor.ValidateEntityId(entityId) is { } idError)
            {
                return FusionEnemyCreationResult.Fail(idError);
            }
            if (tags.Length == 0)
            {
                return FusionEnemyCreationResult.Fail("Serve almeno un tag: il gioco rifiuta le voci senza.");
            }
            if (tags.Select(FusionEnemyEditor.ValidateTag).FirstOrDefault(error => error is not null) is { } tagError)
            {
                return FusionEnemyCreationResult.Fail(tagError);
            }
        }

        var freeSlots = FreeSlots(editor, reservedEnemyIds);
        var enemyId = draft.EnemyId > 0 ? draft.EnemyId : freeSlots.FirstOrDefault();
        if (enemyId <= 0)
        {
            return FusionEnemyCreationResult.Fail(
                "Enemies.json non ha slot liberi. Aumenta il massimo nel database di RPG Maker e riapri il progetto.");
        }
        if (!freeSlots.Contains(enemyId) || editor.RecordPointer(enemyId) is not { } slotPointer ||
            editor.Record(enemyId) is not { } slot)
        {
            return FusionEnemyCreationResult.Fail($"Lo slot #{enemyId} non è libero.");
        }
        if (!slot.Select(pair => pair.Key).Order(StringComparer.Ordinal)
                .SequenceEqual(model.Select(pair => pair.Key).Order(StringComparer.Ordinal)))
        {
            return FusionEnemyCreationResult.Fail(
                $"Lo slot #{enemyId} non ha la stessa struttura del modello: sceglierne un altro o crearlo in RPG Maker.");
        }

        var changes = new List<(FusionBossDataSource, string, JsonNode?)>();

        // 1. Prefab: per ultimo nel file, primo nel piano perché il resto ne usa l'ID.
        var prefabEventId = 0;
        FusionEnemyPrefab? prefab = null;
        if (draft.CreatePrefab)
        {
            if (session.WorkingStateOf(FusionBossDataSource.SpawnMap) is not JsonObject map ||
                map["events"] is not JsonArray events)
            {
                return FusionEnemyCreationResult.Fail("La mappa dei prefab non è disponibile: crea il nemico senza prefab.");
            }
            var modelPrefab = ReadPrefabs(map, spawnMapId).FirstOrDefault(candidate => candidate.EnemyId == draft.ModelEnemyId);
            if (modelPrefab is null ||
                events.OfType<JsonObject>().FirstOrDefault(candidate =>
                    (int)(FusionBossJson.AsNumber(candidate["id"]) ?? 0) == modelPrefab.EventId) is not { } modelEvent)
            {
                return FusionEnemyCreationResult.Fail(
                    "Il nemico scelto come modello non ha un prefab sulla mappa di evocazione: scegline un altro o crea senza prefab.");
            }
            prefabEventId = events.Count;
            if (FindFreeTile(map, events) is not { } tile)
            {
                return FusionEnemyCreationResult.Fail("La mappa dei prefab non ha caselle libere.");
            }
            var newEvents = (JsonArray)events.DeepClone();
            newEvents.Add(BuildPrefabEvent(modelEvent, prefabEventId, name, enemyId, draft.ModelEnemyId, entityId, tile));
            changes.Add((FusionBossDataSource.SpawnMap, "/events", newEvents));
            prefab = modelPrefab with { EventId = prefabEventId, EnemyId = enemyId, Name = name };
        }

        // 2. Scheda di RPG Maker: copia del modello nello slot libero.
        var record = (JsonObject)model.DeepClone();
        record["id"] = enemyId;
        record["name"] = name;
        changes.Add((FusionBossDataSource.Enemies, slotPointer, record));

        // 3. Voce Fusion.
        if (editor.HasCombat)
        {
            if (session.GetValue(FusionBossDataSource.Combat, "/enemies") is not JsonObject)
            {
                return FusionEnemyCreationResult.Fail("FusionCombat.json non ha il gruppo «enemies».");
            }
            var modelEntityId = editor.EntityOf(draft.ModelEnemyId);
            var entity = modelEntityId is not null &&
                session.GetValue(FusionBossDataSource.Combat, FusionEnemyEditor.EntityPointer(modelEntityId)) is JsonObject modelEntity
                    ? CloneEntity(modelEntity, name, enemyId, tags, entityId, prefab)
                    : BuildEntity(
                        name,
                        enemyId,
                        tags,
                        (long)(FusionBossJson.AsNumber(model["exp"]) ?? 0),
                        (long)(FusionBossJson.AsNumber(model["gold"]) ?? 0),
                        entityId,
                        prefab,
                        editor.ScalingProfiles().FirstOrDefault());
            changes.Add((FusionBossDataSource.Combat, FusionEnemyEditor.EntityPointer(entityId), entity));
        }

        if (editor.WriteAll(changes) is { } writeError)
        {
            return FusionEnemyCreationResult.Fail(writeError);
        }
        return new FusionEnemyCreationResult
        {
            EnemyId = enemyId,
            EntityId = editor.HasCombat ? entityId : string.Empty,
            PrefabEventId = prefabEventId,
        };
    }

    /// <summary>Una voce Fusion minima e valida per il gioco.</summary>
    public static JsonObject BuildEntity(
        string name,
        int enemyId,
        IReadOnlyList<string> tags,
        long experience,
        long gold,
        string entityId,
        FusionEnemyPrefab? prefab,
        string? scalingProfile)
    {
        var tagArray = new JsonArray();
        foreach (var tag in tags)
        {
            tagArray.Add(tag);
        }
        var abs = new JsonObject { ["enemyId"] = enemyId };
        var entity = new JsonObject
        {
            ["name"] = name,
            ["identity"] = new JsonObject { ["tags"] = tagArray },
            ["rewards"] = new JsonObject
            {
                ["exp"] = experience,
                ["gold"] = gold,
                ["drops"] = new JsonArray(),
                ["flyingBonuses"] = new JsonArray(),
            },
            ["abs"] = abs,
        };
        if (prefab is not null)
        {
            abs["spawnPrefabId"] = prefab.EventId;
            abs["spawnAdapter"] = DefaultSpawnAdapter;
            entity["visual"] = Visual(prefab);
        }
        if (!string.IsNullOrWhiteSpace(scalingProfile))
        {
            entity["scaling"] = new JsonObject { ["profile"] = scalingProfile };
        }
        entity["integrations"] = new JsonObject
        {
            ["statisticsTag"] = entityId,
            ["questTags"] = new JsonArray(),
        };
        if (prefab is not null)
        {
            entity["spawn"] = Spawn(prefab);
        }
        return entity;
    }

    private static JsonObject CloneEntity(
        JsonObject modelEntity,
        string name,
        int enemyId,
        IReadOnlyList<string> tags,
        string entityId,
        FusionEnemyPrefab? prefab)
    {
        var entity = (JsonObject)modelEntity.DeepClone();
        entity["name"] = name;
        var tagArray = new JsonArray();
        foreach (var tag in tags)
        {
            tagArray.Add(tag);
        }
        if (entity["identity"] is not JsonObject identity)
        {
            identity = new JsonObject();
            entity["identity"] = identity;
        }
        identity.Remove("key");
        identity["tags"] = tagArray;

        if (entity["abs"] is not JsonObject abs)
        {
            abs = new JsonObject();
            entity["abs"] = abs;
        }
        abs["enemyId"] = enemyId;
        if (prefab is not null)
        {
            abs["spawnPrefabId"] = prefab.EventId;
            abs["spawnAdapter"] = FusionBossJson.AsString(abs["spawnAdapter"]) ?? DefaultSpawnAdapter;
            entity["spawn"] = Spawn(prefab, FusionBossJson.AsString(entity["spawn"]?["adapter"]));
        }
        else
        {
            // Senza prefab proprio il nuovo nemico non deve evocare quello del modello.
            abs.Remove("spawnPrefabId");
            abs.Remove("spawnAdapter");
            entity.Remove("spawn");
        }

        if (entity["integrations"] is JsonObject integrations)
        {
            // L'enciclopedia del modello descrive il modello: il nuovo nemico parte senza voce.
            integrations.Remove("encyclopediaEnemyId");
            integrations["statisticsTag"] = entityId;
        }
        else
        {
            entity["integrations"] = new JsonObject
            {
                ["statisticsTag"] = entityId,
                ["questTags"] = new JsonArray(),
            };
        }
        return entity;
    }

    private static JsonObject Visual(FusionEnemyPrefab prefab) => new()
    {
        ["characterName"] = prefab.CharacterName,
        ["characterIndex"] = prefab.CharacterIndex,
        ["direction"] = prefab.Direction,
        ["pattern"] = prefab.Pattern,
    };

    private static JsonObject Spawn(FusionEnemyPrefab prefab, string? adapter = null) => new()
    {
        ["provider"] = "mapPrefab",
        ["sourceMapId"] = prefab.MapId,
        ["prefabId"] = prefab.EventId,
        ["adapter"] = string.IsNullOrWhiteSpace(adapter) ? DefaultSpawnAdapter : adapter,
    };

    private static JsonObject BuildPrefabEvent(
        JsonObject modelEvent,
        int eventId,
        string name,
        int enemyId,
        int modelEnemyId,
        string entityId,
        (int X, int Y) tile)
    {
        var copy = (JsonObject)modelEvent.DeepClone();
        copy["id"] = eventId;
        copy["name"] = name;
        copy["x"] = tile.X;
        copy["y"] = tile.Y;
        if (FusionBossJson.AsString(copy["note"]) is { Length: > 0 } note && FusionPrefabTagRegex().IsMatch(note))
        {
            copy["note"] = entityId.Length > 0
                ? FusionPrefabTagRegex().Replace(note, $"<FusionPrefab:{entityId}>")
                : FusionPrefabTagRegex().Replace(note, string.Empty).Trim();
        }
        foreach (var command in (copy["pages"] as JsonArray ?? [])
                     .OfType<JsonObject>()
                     .SelectMany(page => page["list"] as JsonArray ?? [])
                     .OfType<JsonObject>())
        {
            if (FusionBossJson.AsNumber(command["code"]) is not (108 or 408) ||
                command["parameters"] is not JsonArray { Count: > 0 } parameters ||
                FusionBossJson.AsString(parameters[0]) is not { } text)
            {
                continue;
            }
            var replaced = AbsEventTagRegex().Replace(text, match =>
                int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) == modelEnemyId
                    ? $"<ABS:{enemyId.ToString(CultureInfo.InvariantCulture)}>"
                    : match.Value);
            if (replaced != text)
            {
                parameters[0] = replaced;
            }
        }
        return copy;
    }

    private static (int X, int Y)? FindFreeTile(JsonObject map, JsonArray events)
    {
        var width = (int)(FusionBossJson.AsNumber(map["width"]) ?? 0);
        var height = (int)(FusionBossJson.AsNumber(map["height"]) ?? 0);
        var used = events.OfType<JsonObject>()
            .Select(mapEvent => (
                (int)(FusionBossJson.AsNumber(mapEvent["x"]) ?? -1),
                (int)(FusionBossJson.AsNumber(mapEvent["y"]) ?? -1)))
            .ToHashSet();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (!used.Contains((x, y)))
                {
                    return (x, y);
                }
            }
        }
        return null;
    }
}
