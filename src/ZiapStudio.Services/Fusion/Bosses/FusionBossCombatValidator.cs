using System.Globalization;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;

namespace ZiapStudio.Services.Fusion.Bosses;

/// <summary>
/// Controlli sui dati di boss e nemici, gli stessi che il gioco applica quando carica
/// FusionCombat.json (ZDP_FusionCombat.validateDatabase) più i limiti di Enemies.json.
/// </summary>
public static class FusionBossCombatValidator
{
    public static IReadOnlyList<DocumentValidationIssue> Validate(JsonNode? combat, JsonNode? enemies)
    {
        var issues = new List<DocumentValidationIssue>();
        if (combat is JsonObject combatRoot)
        {
            ValidateCombat(combatRoot, enemies as JsonArray, issues);
        }
        if (enemies is JsonArray enemyRecords)
        {
            ValidateEnemies(enemyRecords, issues);
        }
        return issues;
    }

    /// <summary>
    /// I problemi che le modifiche hanno introdotto. Un difetto già presente nel file prima di
    /// toccarlo non blocca il salvataggio di altro: si segnalano solo i problemi nuovi.
    /// </summary>
    public static IReadOnlyList<DocumentValidationIssue> ValidateNewIssues(
        JsonNode? originalCombat,
        JsonNode? originalEnemies,
        JsonNode? workingCombat,
        JsonNode? workingEnemies)
    {
        var baseline = Validate(originalCombat, originalEnemies)
            .Select(issue => (issue.Code, issue.Target))
            .ToHashSet();
        return Validate(workingCombat, workingEnemies)
            .Where(issue => !baseline.Contains((issue.Code, issue.Target)))
            .ToArray();
    }

    // ---- FusionCombat.json ----------------------------------------------------------------------

    private static void ValidateCombat(JsonObject root, JsonArray? enemyRecords, List<DocumentValidationIssue> issues)
    {
        var entities = root["enemies"] as JsonObject;
        var bosses = root["bosses"] as JsonObject;
        var profiles = root["scalingProfiles"] as JsonObject;

        if (bosses is not null)
        {
            foreach (var (bossId, node) in bosses)
            {
                if (node is JsonObject boss)
                {
                    ValidateBoss(bossId, boss, entities, profiles, issues);
                }
            }
        }
        if (entities is null)
        {
            return;
        }

        var knownEnemyIds = enemyRecords is null
            ? null
            : enemyRecords.OfType<JsonObject>()
                .Select(record => FusionBossJson.AsNumber(record["id"]))
                .OfType<double>()
                .Select(id => (int)id)
                .ToHashSet();
        var usedEnemyIds = new Dictionary<int, string>();
        foreach (var (entityId, node) in entities)
        {
            if (node is not JsonObject entity)
            {
                issues.Add(Error("combat.entity-invalid", $"L'entità «{entityId}» non è un oggetto.", EntityPath(entityId)));
                continue;
            }
            ValidateEntity(entityId, entity, knownEnemyIds, usedEnemyIds, issues);
        }
    }

    private static void ValidateBoss(
        string bossId,
        JsonObject boss,
        JsonObject? entities,
        JsonObject? profiles,
        List<DocumentValidationIssue> issues)
    {
        var path = $"/bosses/{FusionBossEditSession.EscapePointerSegment(bossId)}";
        var entityId = FusionBossJson.AsString(boss["enemy"]);
        if (entities is not null && (string.IsNullOrWhiteSpace(entityId) || !entities.ContainsKey(entityId)))
        {
            issues.Add(Error(
                "combat.boss-entity-missing",
                $"Il boss «{bossId}» punta a un nemico che non esiste ({entityId ?? "vuoto"}).",
                $"{path}/enemy"));
        }

        if (boss["healthBars"] is JsonObject healthBars)
        {
            if (healthBars["count"] is { } count &&
                (!FusionBossJson.TryNumber(count, out var barCount) ||
                    !FusionBossJson.IsInteger(barCount) ||
                    barCount < 1 || barCount > FusionBossBarDefaults.MaximumBars))
            {
                issues.Add(Error(
                    "combat.health-bar-count",
                    $"Il boss «{bossId}» deve avere da 1 a {FusionBossBarDefaults.MaximumBars} barre di vita.",
                    $"{path}/healthBars/count"));
            }
            if (healthBars["colors"] is JsonArray colors)
            {
                for (var index = 0; index < colors.Count; index++)
                {
                    ValidateColor(colors[index]?["color1"], $"{path}/healthBars/colors/{index}/color1", bossId, issues);
                    ValidateColor(colors[index]?["color2"], $"{path}/healthBars/colors/{index}/color2", bossId, issues);
                }
            }
        }

        if (boss["shieldBar"] is JsonObject shieldBar && shieldBar["color"] is JsonObject shieldColor)
        {
            ValidateColor(shieldColor["color1"], $"{path}/shieldBar/color/color1", bossId, issues);
            ValidateColor(shieldColor["color2"], $"{path}/shieldBar/color/color2", bossId, issues);
        }

        if (boss["scaling"] is JsonObject scaling &&
            profiles is not null &&
            FusionBossJson.AsString(scaling["profile"]) is { Length: > 0 } profile &&
            !profiles.ContainsKey(profile))
        {
            issues.Add(Error(
                "combat.scaling-profile-missing",
                $"Il boss «{bossId}» usa il profilo di livello «{profile}», che non esiste.",
                $"{path}/scaling/profile"));
        }
    }

    private static void ValidateColor(JsonNode? node, string path, string bossId, List<DocumentValidationIssue> issues)
    {
        if (node is null)
        {
            return;
        }
        if (!FusionBossColor.TryNormalize(FusionBossJson.AsString(node), out _))
        {
            issues.Add(Error(
                "combat.color-invalid",
                $"Il boss «{bossId}» ha un colore non valido: serve il formato #rrggbb.",
                path));
        }
    }

    private static void ValidateEntity(
        string entityId,
        JsonObject entity,
        HashSet<int>? knownEnemyIds,
        Dictionary<int, string> usedEnemyIds,
        List<DocumentValidationIssue> issues)
    {
        var path = EntityPath(entityId);
        var tags = (entity["identity"] as JsonObject)?["tags"] as JsonArray;
        if (tags is null || tags.Count == 0)
        {
            issues.Add(Error(
                "combat.entity-tags-missing",
                $"Il nemico «{entityId}» non ha tag: il gioco rifiuta le entità senza.",
                $"{path}/identity/tags"));
        }
        else if (tags.Any(tag => string.IsNullOrWhiteSpace(FusionBossJson.AsString(tag))))
        {
            issues.Add(Error(
                "combat.entity-tags-invalid",
                $"Il nemico «{entityId}» ha un tag vuoto.",
                $"{path}/identity/tags"));
        }

        ValidateRewards(entityId, entity["rewards"], $"{path}/rewards", issues);

        var absEnemyId = FusionBossJson.AsNumber((entity["abs"] as JsonObject)?["enemyId"]);
        if (absEnemyId is not { } rawId || !FusionBossJson.IsInteger(rawId) || rawId <= 0)
        {
            return;
        }
        var enemyId = (int)rawId;
        if (usedEnemyIds.TryGetValue(enemyId, out var otherEntity))
        {
            issues.Add(Error(
                "combat.enemy-id-duplicate",
                $"I nemici «{entityId}» e «{otherEntity}» usano lo stesso nemico del database (#{enemyId}).",
                $"{path}/abs/enemyId"));
        }
        else
        {
            usedEnemyIds[enemyId] = entityId;
        }
        if (knownEnemyIds is not null && !knownEnemyIds.Contains(enemyId))
        {
            issues.Add(Warning(
                "combat.enemy-record-missing",
                $"Il nemico «{entityId}» punta al nemico #{enemyId}, che non esiste in Enemies.json.",
                $"{path}/abs/enemyId"));
        }
    }

    private static void ValidateRewards(string entityId, JsonNode? node, string path, List<DocumentValidationIssue> issues)
    {
        if (node is not JsonObject rewards)
        {
            issues.Add(Error(
                "combat.rewards-missing",
                $"Il nemico «{entityId}» non ha le ricompense.",
                path));
            return;
        }
        foreach (var field in new[] { "exp", "gold", "tp" })
        {
            if (rewards[field] is { } value &&
                (!FusionBossJson.TryNumber(value, out var number) || number < 0))
            {
                issues.Add(Error(
                    "combat.reward-amount",
                    $"Il nemico «{entityId}» ha un valore non valido in {field}: serve un numero non negativo.",
                    $"{path}/{field}"));
            }
        }

        if (rewards["drops"] is not JsonArray drops)
        {
            issues.Add(Error("combat.drops-missing", $"Il nemico «{entityId}» non ha l'elenco degli oggetti lasciati.", $"{path}/drops"));
        }
        else
        {
            for (var index = 0; index < drops.Count; index++)
            {
                var drop = drops[index] as JsonObject;
                var type = FusionBossJson.AsString(drop?["type"])?.Trim().ToLowerInvariant();
                var dataId = FusionBossJson.AsNumber(drop?["dataId"]) ??
                    FusionBossJson.AsNumber(drop?["itemId"]) ??
                    FusionBossJson.AsNumber(drop?["weaponId"]) ??
                    FusionBossJson.AsNumber(drop?["armorId"]) ?? 0;
                if (type is null || !FusionBossDropTypes.All.Contains(type) || dataId < 1)
                {
                    issues.Add(Error(
                        "combat.drop-invalid",
                        $"La ricompensa {index + 1} di «{entityId}» non è valida: serve un tipo e un oggetto.",
                        $"{path}/drops/{index}"));
                }
                if (!FusionBossJson.TryNumber(drop?["chance"], out var chance) || chance < 0 || chance > 1)
                {
                    issues.Add(Error(
                        "combat.drop-chance",
                        $"La ricompensa {index + 1} di «{entityId}» ha una probabilità fuori da 0%–100%.",
                        $"{path}/drops/{index}/chance"));
                }
            }
        }

        if (rewards["flyingBonuses"] is not JsonArray bonuses)
        {
            issues.Add(Error("combat.bonuses-missing", $"Il nemico «{entityId}» non ha l'elenco delle sfere bonus.", $"{path}/flyingBonuses"));
            return;
        }
        for (var index = 0; index < bonuses.Count; index++)
        {
            var bonus = bonuses[index];
            var id = bonus is JsonObject bonusObject
                ? FusionBossJson.AsNumber(bonusObject["id"])
                : FusionBossJson.AsNumber(bonus);
            var chance = bonus is JsonObject chanceObject && chanceObject["chance"] is { } chanceNode
                ? FusionBossJson.AsNumber(chanceNode)
                : 1;
            if (id is null or < 1 || chance is null or < 0 or > 1)
            {
                issues.Add(Error(
                    "combat.bonus-invalid",
                    $"La sfera bonus {index + 1} di «{entityId}» non è valida.",
                    $"{path}/flyingBonuses/{index}"));
            }
        }
    }

    private static string EntityPath(string entityId) =>
        $"/enemies/{FusionBossEditSession.EscapePointerSegment(entityId)}";

    // ---- Enemies.json ---------------------------------------------------------------------------

    private static void ValidateEnemies(JsonArray records, List<DocumentValidationIssue> issues)
    {
        for (var index = 0; index < records.Count; index++)
        {
            if (records[index] is not JsonObject record)
            {
                continue;
            }
            var label = FusionBossJson.AsString(record["name"]) is { Length: > 0 } name
                ? $"«{name}» (#{index})"
                : $"#{index}";
            if (record["params"] is JsonArray parameters)
            {
                for (var parameter = 0; parameter < parameters.Count && parameter < FusionBossStats.All.Count; parameter++)
                {
                    var definition = FusionBossStats.All[parameter];
                    if (!FusionBossJson.TryNumber(parameters[parameter], out var value) ||
                        !FusionBossJson.IsInteger(value) ||
                        value < definition.Minimum ||
                        value > FusionBossStats.Maximum)
                    {
                        issues.Add(Error(
                            "enemies.param-invalid",
                            string.Create(
                                CultureInfo.CurrentCulture,
                                $"Il nemico {label} ha un valore non valido in {definition.Label}: serve un intero tra {definition.Minimum:N0} e {FusionBossStats.Maximum:N0}."),
                            $"/{index}/params/{parameter}"));
                    }
                }
            }
            foreach (var field in new[] { "exp", "gold" })
            {
                if (record[field] is { } value &&
                    (!FusionBossJson.TryNumber(value, out var number) || !FusionBossJson.IsInteger(number) || number < 0))
                {
                    issues.Add(Error(
                        "enemies.reward-invalid",
                        $"Il nemico {label} ha un valore non valido in {field}: serve un intero non negativo.",
                        $"/{index}/{field}"));
                }
            }
        }
    }

    private static DocumentValidationIssue Error(string code, string message, string target) => new()
    {
        Severity = DocumentValidationSeverity.Error,
        Code = code,
        Message = message,
        Target = target,
    };

    private static DocumentValidationIssue Warning(string code, string message, string target) => new()
    {
        Severity = DocumentValidationSeverity.Warning,
        Code = code,
        Message = message,
        Target = target,
    };
}
