using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;

namespace ZiapStudio.Core.Fusion.Enemies;

/// <summary>
/// Costruisce l'elenco nemici dallo stato di lavoro della sessione: si può ricalcolare dopo ogni
/// modifica, così stato, collegamenti e problemi sono sempre quelli di ciò che si sta per salvare.
/// </summary>
public static partial class FusionEnemyRoster
{
    /// <summary>Titoli dell'elenco di RPG Maker: «--- Nemici», «--> Umbrexella (RA)», «-- Boss».</summary>
    [GeneratedRegex(@"^\s*-{2,}>?\s*(.*)$")]
    private static partial Regex HeaderRegex();

    public static IReadOnlyList<FusionEnemyRosterEntry> Build(
        FusionEnemyEditor editor,
        FusionEnemyWorkspaceDocument document)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(document);
        var session = editor.Session;
        var records = session.WorkingStateOf(FusionBossDataSource.Enemies) as JsonArray ?? [];
        var combat = session.WorkingStateOf(FusionBossDataSource.Combat) as JsonObject;
        var entities = combat?["enemies"] as JsonObject;
        var prefabs = FusionEnemyCreation.ReadPrefabs(
            session.WorkingStateOf(FusionBossDataSource.SpawnMap),
            document.SpawnMapId);
        var prefabsByEnemy = prefabs.ToLookup(prefab => prefab.EnemyId);
        var entitiesByEnemy = editor.Entities().ToLookup(entity => entity.EnemyId, entity => entity.EntityId);
        var bossesByEntity = (combat?["bosses"] as JsonObject ?? [])
            .Select(pair => (BossId: pair.Key, EntityId: FusionBossJson.AsString((pair.Value as JsonObject)?["enemy"]) ?? string.Empty))
            .ToLookup(pair => pair.EntityId, pair => pair.BossId, StringComparer.OrdinalIgnoreCase);
        var knownRecords = records.OfType<JsonObject>()
            .Where(record => !string.IsNullOrWhiteSpace(FusionBossJson.AsString(record["name"])))
            .Select(record => (int)(FusionBossJson.AsNumber(record["id"]) ?? 0))
            .ToHashSet();

        var result = new List<FusionEnemyRosterEntry>();
        var group = string.Empty;
        foreach (var record in records.OfType<JsonObject>())
        {
            var enemyId = (int)(FusionBossJson.AsNumber(record["id"]) ?? 0);
            if (enemyId <= 0)
            {
                continue;
            }
            var name = FusionBossJson.AsString(record["name"]) ?? string.Empty;
            var entityIds = entitiesByEnemy[enemyId].ToArray();
            var entityId = entityIds.FirstOrDefault() ?? string.Empty;
            var entity = entityId.Length > 0 ? entities?[entityId] as JsonObject : null;
            var usages = new List<FusionEnemyUsage>();
            if (document.Usages.TryGetValue(enemyId, out var mapUsages))
            {
                usages.AddRange(mapUsages);
            }
            if (entityId.Length > 0 && document.EntityUsages.TryGetValue(entityId, out var entityUsages))
            {
                usages.AddRange(entityUsages);
            }
            var bossIds = entityId.Length > 0 ? bossesByEntity[entityId].ToArray() : [];
            usages.AddRange(bossIds.Select(bossId => new FusionEnemyUsage("Boss", bossId, "Boss in FusionCombat.json")));
            var referenced = entity is not null || prefabsByEnemy[enemyId].Any() || usages.Count > 0;

            if (name.Trim().Length == 0 && !referenced)
            {
                result.Add(new FusionEnemyRosterEntry
                {
                    EnemyId = enemyId,
                    State = FusionEnemyLinkState.EmptySlot,
                    Group = group,
                });
                continue;
            }
            var header = HeaderRegex().Match(name);
            if (header.Success)
            {
                // Il titolo apre un gruppo anche quando, per sbaglio, è usato come nemico in una mappa.
                group = header.Groups[1].Value.Trim();
            }
            if (!referenced && header.Success)
            {
                result.Add(new FusionEnemyRosterEntry
                {
                    EnemyId = enemyId,
                    Name = group,
                    State = FusionEnemyLinkState.Header,
                    Group = group,
                });
                continue;
            }

            var diagnostics = new List<FusionEnemyDiagnostic>();
            void Report(FusionEnemyDiagnosticSeverity severity, string code, string message) =>
                diagnostics.Add(new FusionEnemyDiagnostic
                {
                    Severity = severity,
                    Code = code,
                    Message = message,
                    EnemyId = enemyId,
                    EntityId = entityId,
                });

            if (name.Trim().Length == 0)
            {
                Report(FusionEnemyDiagnosticSeverity.Error, "enemy.name-missing",
                    "La scheda non ha nome: RPG Maker la tratta come slot libero, ma il progetto la usa.");
            }
            if (entityIds.Length > 1)
            {
                Report(FusionEnemyDiagnosticSeverity.Error, "enemy.entity-duplicate",
                    $"Più voci Fusion puntano a questo nemico: {string.Join(", ", entityIds)}. Il gioco ne accetta una sola.");
            }

            var note = FusionBossJson.AsString(record["note"]) ?? string.Empty;
            var prefab = SelectPrefab(entity, prefabsByEnemy[enemyId]);
            var state = FusionEnemyLinkState.RpgMakerOnly;
            if (entity is not null)
            {
                state = CheckSpawn(entity, enemyId, prefabs, document, Report)
                    ? FusionEnemyLinkState.Spawnable
                    : FusionEnemyLinkState.Linked;
                CheckEntity(entity, record, note, knownRecords, document, Report);
            }
            else if (document.HasCombat && document.Plugins.FusionCombat && (prefab is not null || usages.Count > 0))
            {
                Report(FusionEnemyDiagnosticSeverity.Info, "enemy.not-linked",
                    "Non è collegato a Fusion: non riceve le ricompense condivise e non conta per missioni e statistiche a tag.");
            }
            CheckRecord(record, note, document, Report);

            result.Add(new FusionEnemyRosterEntry
            {
                EnemyId = enemyId,
                Name = name,
                State = state,
                Group = group,
                EntityId = entityId,
                Tags = entityId.Length > 0 ? editor.Bosses.ReadTags(entityId) : [],
                BossIds = bossIds,
                Prefab = prefab,
                Usages = usages,
                Diagnostics = diagnostics,
            });
        }

        // Voci Fusion che puntano a un nemico inesistente: restano visibili, altrimenti non si potrebbero correggere.
        foreach (var (entityId, enemyId) in editor.Entities())
        {
            if (result.Any(entry => entry.EnemyId == enemyId && entry.EntityId.Length > 0 && enemyId > 0))
            {
                continue;
            }
            result.Add(new FusionEnemyRosterEntry
            {
                EnemyId = enemyId,
                Name = FusionBossJson.AsString((entities?[entityId] as JsonObject)?["name"]) ?? entityId,
                State = FusionEnemyLinkState.Linked,
                Group = "Voci Fusion senza scheda",
                EntityId = entityId,
                Tags = editor.Bosses.ReadTags(entityId),
                BossIds = bossesByEntity[entityId].ToArray(),
                Diagnostics =
                [
                    new FusionEnemyDiagnostic
                    {
                        Severity = FusionEnemyDiagnosticSeverity.Error,
                        Code = "entity.record-missing",
                        Message = enemyId > 0
                            ? $"La voce Fusion «{entityId}» punta al nemico #{enemyId}, che non esiste in Enemies.json."
                            : $"La voce Fusion «{entityId}» non dichiara il nemico di RPG Maker (abs.enemyId).",
                        EnemyId = enemyId,
                        EntityId = entityId,
                    },
                ],
            });
        }
        return result;
    }

    private static FusionEnemyPrefab? SelectPrefab(JsonObject? entity, IEnumerable<FusionEnemyPrefab> candidates)
    {
        var list = candidates.ToArray();
        var declared = (int)(FusionBossJson.AsNumber(entity?["spawn"]?["prefabId"]) ??
            FusionBossJson.AsNumber(entity?["abs"]?["spawnPrefabId"]) ?? 0);
        return list.FirstOrDefault(prefab => prefab.EventId == declared) ?? list.FirstOrDefault();
    }

    /// <summary>Le stesse condizioni di <c>FusionCombat.isEnemySpawnable</c>, più il controllo del prefab reale.</summary>
    private static bool CheckSpawn(
        JsonObject entity,
        int enemyId,
        IReadOnlyList<FusionEnemyPrefab> prefabs,
        FusionEnemyWorkspaceDocument document,
        Action<FusionEnemyDiagnosticSeverity, string, string> report)
    {
        var spawn = entity["spawn"] as JsonObject;
        var abs = entity["abs"] as JsonObject;
        var legacyPrefabId = (int)(FusionBossJson.AsNumber(abs?["spawnPrefabId"]) ?? 0);
        if ((spawn is null || spawn.Count == 0) && legacyPrefabId <= 0)
        {
            report(FusionEnemyDiagnosticSeverity.Info, "spawn.none",
                "Non ha un prefab dichiarato: le ondate e le arene non possono evocarlo. Funziona solo come evento piazzato a mano sulla mappa.");
            return false;
        }
        var provider = FusionBossJson.AsString(spawn?["provider"]) ?? "mapPrefab";
        var sourceMapId = (int)(FusionBossJson.AsNumber(spawn?["sourceMapId"]) ?? 0);
        var prefabId = (int)(FusionBossJson.AsNumber(spawn?["prefabId"]) ?? legacyPrefabId);
        var adapter = FusionBossJson.AsString(spawn?["adapter"]) ?? FusionBossJson.AsString(abs?["spawnAdapter"]) ?? string.Empty;
        var valid = true;
        if (!provider.Equals("mapPrefab", StringComparison.Ordinal))
        {
            report(FusionEnemyDiagnosticSeverity.Error, "spawn.provider", $"Il tipo di evocazione «{provider}» non è supportato dal gioco: serve mapPrefab.");
            valid = false;
        }
        if (sourceMapId <= 0)
        {
            report(FusionEnemyDiagnosticSeverity.Error, "spawn.map-missing", "Manca la mappa da cui evocare il prefab (spawn.sourceMapId).");
            valid = false;
        }
        if (prefabId <= 0)
        {
            report(FusionEnemyDiagnosticSeverity.Error, "spawn.prefab-missing", "Manca l'evento prefab da evocare (spawn.prefabId).");
            valid = false;
        }
        if (adapter.Length == 0)
        {
            report(FusionEnemyDiagnosticSeverity.Error, "spawn.adapter-missing", "Manca l'adattatore di evocazione (di norma alphaABS).");
            valid = false;
        }
        if (legacyPrefabId > 0 && FusionBossJson.AsNumber(spawn?["prefabId"]) is { } declared && (int)declared != legacyPrefabId)
        {
            report(FusionEnemyDiagnosticSeverity.Error, "spawn.prefab-conflict",
                $"Il prefab è dichiarato due volte con valori diversi (spawn.prefabId {declared:0}, abs.spawnPrefabId {legacyPrefabId}): il gioco rifiuta la voce.");
            valid = false;
        }
        if (!valid)
        {
            return false;
        }
        if (!document.HasSpawnMap || sourceMapId != document.SpawnMapId)
        {
            report(FusionEnemyDiagnosticSeverity.Warning, "spawn.unverified",
                $"Il prefab sta sulla mappa {sourceMapId}, che Studio non ha potuto controllare.");
            return true;
        }
        var prefab = prefabs.FirstOrDefault(candidate => candidate.EventId == prefabId);
        if (prefab is null)
        {
            report(FusionEnemyDiagnosticSeverity.Error, "spawn.event-missing",
                $"L'evento {prefabId} della mappa {sourceMapId} non esiste o non ha il commento <ABS:{enemyId}>: l'evocazione fallirebbe.");
            return false;
        }
        if (prefab.EnemyId != enemyId)
        {
            report(FusionEnemyDiagnosticSeverity.Error, "spawn.event-mismatch",
                $"Il prefab {prefabId} evoca il nemico #{prefab.EnemyId} (commento <ABS:{prefab.EnemyId}>), non questo (#{enemyId}): Alpha ABS rifiuta l'evocazione.");
            return false;
        }
        return true;
    }

    private static void CheckEntity(
        JsonObject entity,
        JsonObject record,
        string note,
        HashSet<int> knownRecords,
        FusionEnemyWorkspaceDocument document,
        Action<FusionEnemyDiagnosticSeverity, string, string> report)
    {
        if ((entity["identity"] as JsonObject)?["tags"] is not JsonArray { Count: > 0 })
        {
            report(FusionEnemyDiagnosticSeverity.Error, "entity.tags-missing", "La voce Fusion non ha tag: il gioco la rifiuta.");
        }
        if (FusionBossJson.AsString(entity["scaling"]?["profile"]) is { Length: > 0 } profile &&
            !document.Lookups.ScalingProfiles.Contains(profile, StringComparer.Ordinal))
        {
            report(FusionEnemyDiagnosticSeverity.Error, "entity.scaling-missing", $"Il profilo di livello «{profile}» non esiste in FusionCombat.json.");
        }
        if (FusionBossJson.AsNumber(entity["integrations"]?["encyclopediaEnemyId"]) is { } encyclopediaId &&
            !knownRecords.Contains((int)encyclopediaId))
        {
            report(FusionEnemyDiagnosticSeverity.Warning, "entity.encyclopedia-missing", $"L'enciclopedia rimanda al nemico #{encyclopediaId:0}, che non esiste.");
        }
        var rewards = entity["rewards"] as JsonObject;
        foreach (var drop in (rewards?["drops"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var type = FusionBossJson.AsString(drop["type"])?.ToLowerInvariant() ?? "item";
            var dataId = (int)(FusionBossJson.AsNumber(drop["dataId"]) ?? 0);
            var names = document.Lookups.ForDrop(type);
            if (names.Count > 0 && (!names.TryGetValue(dataId, out var itemName) || string.IsNullOrWhiteSpace(itemName)))
            {
                report(FusionEnemyDiagnosticSeverity.Warning, "entity.drop-missing",
                    $"Tra gli oggetti lasciati c'è {FusionBossDropTypes.Label(type).ToLowerInvariant()} #{dataId}, che non esiste nel database.");
            }
        }
        foreach (var field in new[] { ("exp", "Esperienza"), ("gold", "Rod") })
        {
            var legacy = FusionBossJson.AsNumber(record[field.Item1]) ?? 0;
            var fusion = FusionBossJson.AsNumber(rewards?[field.Item1]) ?? 0;
            if (legacy > 0 && Math.Abs(legacy - fusion) > 0.5)
            {
                var condition = field.Item1 == "exp"
                    ? "Finché la scheda ha un valore, è Alpha ABS ad assegnarlo"
                    : "Con Extended Loot attivo e la scheda con un valore, è Alpha ABS a lasciarli";
                report(FusionEnemyDiagnosticSeverity.Warning, $"rewards.{field.Item1}-differs",
                    $"{field.Item2}: la scheda di RPG Maker dice {legacy:0}, Fusion dice {fusion:0}. {condition} e il gioco salta il valore personale di Fusion.");
            }
        }
        if (FusionEnemyNote.ReadAbsValue(note, "bonusOnDeadIds") is { Length: > 0 } bonusIds)
        {
            report(FusionEnemyDiagnosticSeverity.Info, "rewards.legacy-bonuses",
                $"La nota usa ancora «bonusOnDeadIds:{bonusIds}»: quelle sfere le crea Alpha ABS, e Fusion salta le stesse per non raddoppiarle.");
        }
    }

    private static void CheckRecord(
        JsonObject record,
        string note,
        FusionEnemyWorkspaceDocument document,
        Action<FusionEnemyDiagnosticSeverity, string, string> report)
    {
        foreach (var action in (record["actions"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var skillId = (int)(FusionBossJson.AsNumber(action["skillId"]) ?? 0);
            if (document.Lookups.Skills.Count > 0 &&
                (!document.Lookups.Skills.TryGetValue(skillId, out var skillName) || string.IsNullOrWhiteSpace(skillName)))
            {
                report(FusionEnemyDiagnosticSeverity.Warning, "enemy.skill-missing", $"Usa l'abilità #{skillId}, che non esiste o non ha nome.");
            }
        }
        if (!document.Plugins.EnemyLevels && FusionEnemyNote.ReadLevelTags(note) is { Count: > 0 } levelTags)
        {
            report(FusionEnemyDiagnosticSeverity.Info, "enemy.level-tags-inert",
                $"I tag di livello nella nota ({string.Join(" ", levelTags)}) non hanno effetto: nel gioco nessun plugin attivo li legge.");
        }
    }
}
