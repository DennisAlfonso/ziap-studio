using System.Globalization;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;

namespace ZiapStudio.Core.Fusion.Enemies;

/// <summary>
/// Le modifiche a un nemico: la scheda di RPG Maker (Enemies.json), la voce Fusion
/// (FusionCombat.json) e le ricompense condivise. Scrive nella stessa sessione multi-file del
/// workspace Boss Battle, quindi ogni operazione è un solo passo di annulla anche quando tocca
/// più file. I metodi di scrittura restituiscono <c>null</c> se va bene, altrimenti il motivo
/// del rifiuto in italiano.
/// </summary>
public sealed class FusionEnemyEditor
{
    private const FusionBossDataSource Combat = FusionBossDataSource.Combat;
    private const FusionBossDataSource Enemies = FusionBossDataSource.Enemies;

    /// <summary>Codice del tratto «elemento d'attacco» in RPG Maker.</summary>
    public const int AttackElementTraitCode = 31;

    public const string GlobalRulePointer = "/rewardRules/global";

    private readonly FusionBossEditSession _session;

    public FusionEnemyEditor(FusionBossEditSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        Bosses = new FusionBossCombatEditor(session);
    }

    /// <summary>Statistiche, tassi, oggetti e tag: le stesse regole della sezione Boss.</summary>
    public FusionBossCombatEditor Bosses { get; }

    public FusionBossEditSession Session => _session;

    public bool HasCombat => _session.HasSource(Combat);

    public bool HasSpawnMap => _session.HasSource(FusionBossDataSource.SpawnMap);

    public static string EntityPointer(string entityId) => FusionBossCombatEditor.EntityPointer(entityId);

    public static string TagRulePointer(string tag) =>
        $"/rewardRules/tags/{FusionBossEditSession.EscapePointerSegment(tag)}";

    // ---- Scheda di RPG Maker --------------------------------------------------------------------

    public string? RecordPointer(int enemyId) => Bosses.EnemyRecordPointer(enemyId);

    public JsonObject? Record(int enemyId) =>
        RecordPointer(enemyId) is { } pointer ? _session.GetValue(Enemies, pointer) as JsonObject : null;

    public string ReadRecordText(int enemyId, string property) =>
        RecordPointer(enemyId) is { } pointer
            ? Bosses.ReadText(Enemies, $"{pointer}/{property}") ?? string.Empty
            : string.Empty;

    public double? ReadRecordNumber(int enemyId, string property) =>
        RecordPointer(enemyId) is { } pointer ? Bosses.ReadNumber(Enemies, $"{pointer}/{property}") : null;

    /// <summary>
    /// Cambia il nome. Se la voce Fusion aveva lo stesso nome della scheda, cambia anche quello:
    /// restano diversi solo quando lo erano per scelta.
    /// </summary>
    public string? SetName(int enemyId, string? name)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return "Il nome non può essere vuoto: RPG Maker tratta lo slot come libero.";
        }
        if (RecordPointer(enemyId) is not { } pointer)
        {
            return MissingRecord(enemyId);
        }
        var previous = ReadRecordText(enemyId, "name");
        var changes = new List<(FusionBossDataSource, string, JsonNode?)>
        {
            (Enemies, $"{pointer}/name", JsonValue.Create(value)),
        };
        if (EntityOf(enemyId) is { } entityId &&
            Bosses.ReadText(Combat, $"{EntityPointer(entityId)}/name") is { } entityName &&
            entityName == previous)
        {
            changes.Add((Combat, $"{EntityPointer(entityId)}/name", JsonValue.Create(value)));
        }
        return WriteAll(changes);
    }

    public string? SetNote(int enemyId, string? note) =>
        RecordPointer(enemyId) is { } pointer
            ? Write(Enemies, $"{pointer}/note", JsonValue.Create(note ?? string.Empty))
            : MissingRecord(enemyId);

    public string? SetRecordInteger(int enemyId, string property, double value, string label) =>
        RecordPointer(enemyId) is { } pointer
            ? Bosses.SetInteger(Enemies, $"{pointer}/{property}", value, 0, FusionBossStats.Maximum, label)
            : MissingRecord(enemyId);

    // ---- Blocco <ABS> e flag della nota ---------------------------------------------------------

    public string ReadAbs(int enemyId, string key) =>
        FusionEnemyNote.ReadAbsValue(ReadRecordText(enemyId, "note"), key) ?? string.Empty;

    public string? SetAbs(int enemyId, string key, string? value)
    {
        var text = (value ?? string.Empty).Trim();
        if (text.Contains('\n') || text.Contains('\r') || text.Contains('<') || text.Contains('>'))
        {
            return "Il valore non può contenere a capo né i caratteri < e >.";
        }
        var field = FusionEnemyAbsCatalog.Find(key);
        if (text.Length > 0 && field?.Kind == FusionEnemyAbsKind.Integer &&
            (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < 0))
        {
            // Alpha ABS accetta anche valori estesi (variabili, script) in molti campi numerici.
            if (!text.Contains('|') && !text.Contains('$'))
            {
                return $"{field.Label}: serve un numero intero non negativo.";
            }
        }
        if (text.Length > 0 && field?.Kind == FusionEnemyAbsKind.Toggle && text is not ("0" or "1"))
        {
            return $"{field.Label}: i valori ammessi sono 0 e 1.";
        }
        return SetNote(enemyId, FusionEnemyNote.SetAbsValue(ReadRecordText(enemyId, "note"), key, text));
    }

    public bool ReadFlag(int enemyId, string tag) => FusionEnemyNote.HasFlag(ReadRecordText(enemyId, "note"), tag);

    public string? SetFlag(int enemyId, string tag, bool enabled) =>
        SetNote(enemyId, FusionEnemyNote.SetFlag(ReadRecordText(enemyId, "note"), tag, enabled));

    // ---- Elemento d'attacco e abilità -----------------------------------------------------------

    public int? ReadAttackElement(int enemyId)
    {
        if (Record(enemyId)?["traits"] is not JsonArray traits)
        {
            return null;
        }
        return traits.OfType<JsonObject>()
            .Where(trait => (int)(FusionBossJson.AsNumber(trait["code"]) ?? -1) == AttackElementTraitCode)
            .Select(trait => (int?)(int)(FusionBossJson.AsNumber(trait["dataId"]) ?? 0))
            .FirstOrDefault();
    }

    public string? SetAttackElement(int enemyId, int elementId)
    {
        if (elementId < 0)
        {
            return "Scegli un elemento.";
        }
        if (RecordPointer(enemyId) is not { } pointer || Record(enemyId)?["traits"] is not JsonArray traits)
        {
            return MissingRecord(enemyId);
        }
        for (var index = 0; index < traits.Count; index++)
        {
            if (traits[index] is JsonObject trait &&
                (int)(FusionBossJson.AsNumber(trait["code"]) ?? -1) == AttackElementTraitCode)
            {
                return Write(Enemies, $"{pointer}/traits/{index}/dataId", JsonValue.Create(elementId));
            }
        }
        traits.Add(new JsonObject
        {
            ["code"] = AttackElementTraitCode,
            ["dataId"] = elementId,
            ["value"] = 0,
        });
        return Write(Enemies, $"{pointer}/traits", traits);
    }

    public IReadOnlyList<FusionEnemyAction> ReadActions(int enemyId) =>
        Record(enemyId)?["actions"] is JsonArray actions
            ? actions.OfType<JsonObject>()
                .Select(action => new FusionEnemyAction(
                    (int)(FusionBossJson.AsNumber(action["skillId"]) ?? 0),
                    (int)(FusionBossJson.AsNumber(action["rating"]) ?? 5)))
                .ToArray()
            : [];

    /// <summary>
    /// Riscrive l'elenco delle abilità. Le condizioni delle azioni già presenti restano; una
    /// nuova azione parte senza condizione («sempre»), come in RPG Maker.
    /// </summary>
    public string? SetActions(int enemyId, IReadOnlyList<FusionEnemyAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        if (RecordPointer(enemyId) is not { } pointer)
        {
            return MissingRecord(enemyId);
        }
        for (var index = 0; index < actions.Count; index++)
        {
            if (actions[index].SkillId <= 0)
            {
                return $"Abilità {index + 1}: scegli quale abilità usa.";
            }
            if (actions[index].Rating is < 1 or > 9)
            {
                return $"Abilità {index + 1}: la priorità va da 1 a 9.";
            }
        }
        var existing = Record(enemyId)?["actions"] as JsonArray ?? [];
        var result = new JsonArray();
        for (var index = 0; index < actions.Count; index++)
        {
            var action = index < existing.Count && existing[index] is JsonObject current
                ? (JsonObject)current.DeepClone()
                : new JsonObject
                {
                    ["conditionParam1"] = 0,
                    ["conditionParam2"] = 0,
                    ["conditionType"] = 0,
                    ["rating"] = 5,
                    ["skillId"] = 1,
                };
            action["skillId"] = actions[index].SkillId;
            action["rating"] = actions[index].Rating;
            result.Add(action);
        }
        return Write(Enemies, $"{pointer}/actions", result);
    }

    // ---- Voce Fusion ----------------------------------------------------------------------------

    /// <summary>Tutte le voci <c>enemies.*</c> di FusionCombat.json con il nemico di RPG Maker a cui puntano.</summary>
    public IReadOnlyList<(string EntityId, int EnemyId)> Entities()
    {
        if (_session.WorkingStateOf(Combat)?["enemies"] is not JsonObject entities)
        {
            return [];
        }
        return entities
            .Select(pair => (pair.Key, (int)(FusionBossJson.AsNumber((pair.Value as JsonObject)?["abs"]?["enemyId"]) ?? 0)))
            .ToArray();
    }

    /// <summary>La chiave Fusion collegata a un nemico di RPG Maker, se esiste.</summary>
    public string? EntityOf(int enemyId) =>
        enemyId <= 0
            ? null
            : Entities().Where(entity => entity.EnemyId == enemyId).Select(entity => entity.EntityId).FirstOrDefault();

    public string ReadEntityText(string entityId, string path) =>
        Bosses.ReadText(Combat, $"{EntityPointer(entityId)}/{path}") ?? string.Empty;

    public double? ReadEntityNumber(string entityId, string path) =>
        Bosses.ReadNumber(Combat, $"{EntityPointer(entityId)}/{path}");

    public string? SetEntityName(string entityId, string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? "Il nome Fusion non può essere vuoto."
            : WriteEntity(entityId, "name", JsonValue.Create(name.Trim()));

    public string? SetScalingProfile(string entityId, string profile)
    {
        if (_session.GetValue(Combat, $"/scalingProfiles/{FusionBossEditSession.EscapePointerSegment(profile)}") is not JsonObject)
        {
            return $"Il profilo di livello «{profile}» non esiste in FusionCombat.json.";
        }
        return WriteEntityChild(entityId, "scaling", "profile", JsonValue.Create(profile));
    }

    /// <summary>La voce dell'enciclopedia nemici a cui rimandare; 0 toglie il collegamento.</summary>
    public string? SetEncyclopediaEnemyId(string entityId, double value)
    {
        if (!FusionBossJson.IsInteger(value) || value < 0)
        {
            return "Enciclopedia: serve l'ID di un nemico (0 = nessuna voce).";
        }
        var pointer = $"{EntityPointer(entityId)}/integrations/encyclopediaEnemyId";
        if ((int)value == 0)
        {
            return _session.GetValue(Combat, pointer) is null
                ? null
                : Guard(() => _session.RemoveValue(Combat, pointer));
        }
        return WriteEntityChild(entityId, "integrations", "encyclopediaEnemyId", JsonValue.Create((int)value));
    }

    public string? SetStatisticsTag(string entityId, string? tag)
    {
        var value = (tag ?? string.Empty).Trim();
        return ValidateTag(value) ?? WriteEntityChild(entityId, "integrations", "statisticsTag", JsonValue.Create(value));
    }

    public IReadOnlyList<string> ReadQuestTags(string entityId) =>
        _session.GetValue(Combat, $"{EntityPointer(entityId)}/integrations/questTags") is JsonArray tags
            ? tags.Select(tag => FusionBossJson.AsString(tag)).OfType<string>().ToArray()
            : [];

    public string? SetQuestTags(string entityId, IReadOnlyList<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var array = new JsonArray();
        foreach (var tag in tags.Select(tag => tag.Trim()).Where(tag => tag.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (ValidateTag(tag) is { } error)
            {
                return error;
            }
            array.Add(tag);
        }
        return WriteEntityChild(entityId, "integrations", "questTags", array);
    }

    /// <summary>
    /// Tutti i tag con cui il gioco riconosce il nemico (<c>FusionCombat.enemyTags</c>): chiave,
    /// tag di identità, tag statistiche e tag missione, in minuscolo e senza doppioni.
    /// </summary>
    public IReadOnlyList<string> EffectiveTags(string entityId)
    {
        var values = new List<string?> { entityId, ReadEntityText(entityId, "identity/key") };
        values.AddRange(Bosses.ReadTags(entityId));
        values.Add(ReadEntityText(entityId, "integrations/statisticsTag"));
        values.AddRange(ReadQuestTags(entityId));
        return values
            .Select(value => (value ?? string.Empty).Trim().ToLowerInvariant())
            .Where(value => value.Length > 0)
            .Distinct()
            .ToArray();
    }

    /// <summary>
    /// Collega a Fusion un nemico che esiste solo in RPG Maker: crea la voce con i dati minimi
    /// che il gioco richiede. Esperienza e monete partono da quelle della scheda.
    /// </summary>
    public string? LinkToFusion(int enemyId, string entityId, IReadOnlyList<string> tags, FusionEnemyPrefab? prefab)
    {
        if (!HasCombat)
        {
            return "FusionCombat.json non è presente in questo progetto.";
        }
        if (Record(enemyId) is not { } record)
        {
            return MissingRecord(enemyId);
        }
        if (ValidateEntityId(entityId) is { } idError)
        {
            return idError;
        }
        if (EntityOf(enemyId) is { } existing)
        {
            return $"Questo nemico è già collegato alla voce Fusion «{existing}».";
        }
        if (_session.GetValue(Combat, "/enemies") is not JsonObject)
        {
            return "FusionCombat.json non ha il gruppo «enemies».";
        }
        var cleanTags = tags.Select(tag => tag.Trim()).Where(tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (cleanTags.Length == 0)
        {
            return "Serve almeno un tag: il gioco rifiuta le voci senza.";
        }
        if (cleanTags.Select(ValidateTag).FirstOrDefault(error => error is not null) is { } tagError)
        {
            return tagError;
        }
        var entity = FusionEnemyCreation.BuildEntity(
            FusionBossJson.AsString(record["name"]) ?? entityId,
            enemyId,
            cleanTags,
            (long)(FusionBossJson.AsNumber(record["exp"]) ?? 0),
            (long)(FusionBossJson.AsNumber(record["gold"]) ?? 0),
            entityId,
            prefab,
            ScalingProfiles().FirstOrDefault());
        return Write(Combat, EntityPointer(entityId), entity);
    }

    public IReadOnlyList<string> ScalingProfiles() =>
        _session.WorkingStateOf(Combat)?["scalingProfiles"] is JsonObject profiles
            ? profiles.Select(pair => pair.Key).ToArray()
            : [];

    public string? ValidateEntityId(string? entityId)
    {
        var value = entityId ?? string.Empty;
        if (value.Length == 0)
        {
            return "Scrivi la chiave Fusion del nemico.";
        }
        if (!char.IsLetter(value[0]) || !value.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
        {
            return "La chiave Fusion usa solo lettere, numeri e _ e comincia con una lettera (es. vermiglioCorazzato).";
        }
        if (Entities().Any(entity => entity.EntityId.Equals(value, StringComparison.OrdinalIgnoreCase)))
        {
            return $"La chiave «{value}» è già usata da un altro nemico.";
        }
        if (_session.WorkingStateOf(Combat)?["bosses"] is JsonObject bosses &&
            bosses.Any(pair => pair.Key.Equals(value, StringComparison.OrdinalIgnoreCase)))
        {
            return $"La chiave «{value}» è già il nome di un boss: usane una diversa per non confonderle.";
        }
        return null;
    }

    public static string? ValidateTag(string tag) =>
        tag.Length == 0
            ? "Il tag non può essere vuoto."
            : tag.All(character => char.IsLetterOrDigit(character) || character is '_' or '-' or '.' or ':')
                ? null
                : $"Il tag «{tag}» contiene caratteri non ammessi: usa lettere, numeri e _ - . :";

    // ---- Ricompense: nemico, tag e regola globale ----------------------------------------------

    /// <summary>
    /// Da dove arrivano le ricompense di un nemico, nello stesso ordine del gioco: regola
    /// globale, una regola per ogni tag posseduto, poi le ricompense personali. Si sommano.
    /// </summary>
    public IReadOnlyList<FusionEnemyRewardSource> RewardSources(string entityId)
    {
        var sources = new List<FusionEnemyRewardSource>();
        if (ReadRewards("global", "Tutti i nemici", GlobalRulePointer) is { } global)
        {
            sources.Add(global);
        }
        var owned = EffectiveTags(entityId);
        foreach (var tag in RuleTags())
        {
            if (owned.Contains(tag.ToLowerInvariant()) &&
                ReadRewards($"tag:{tag.ToLowerInvariant()}", $"Tag «{tag}»", TagRulePointer(tag)) is { } rule)
            {
                sources.Add(rule);
            }
        }
        if (ReadRewards($"enemy:{entityId}", "Solo questo nemico", $"{EntityPointer(entityId)}/rewards") is { } personal)
        {
            sources.Add(personal);
        }
        return sources;
    }

    public IReadOnlyList<string> RuleTags() =>
        _session.WorkingStateOf(Combat)?["rewardRules"]?["tags"] is JsonObject tags
            ? tags.Select(pair => pair.Key).ToArray()
            : [];

    /// <summary>Le voci Fusion a cui si applica una regola: tutte per la globale, quelle col tag per le altre.</summary>
    public IReadOnlyList<string> EntitiesAffectedBy(string rulePointer, string? tag)
    {
        var all = Entities().Select(entity => entity.EntityId);
        return tag is null || rulePointer == GlobalRulePointer
            ? all.ToArray()
            : all.Where(entityId => EffectiveTags(entityId).Contains(tag.ToLowerInvariant())).ToArray();
    }

    public FusionEnemyRewardSource? ReadRewards(string id, string label, string pointer)
    {
        if (_session.GetValue(Combat, pointer) is not JsonObject rewards)
        {
            return null;
        }
        return new FusionEnemyRewardSource
        {
            Id = id,
            Label = label,
            Pointer = pointer,
            Experience = FusionBossJson.AsNumber(rewards["exp"]) ?? 0,
            Gold = FusionBossJson.AsNumber(rewards["gold"]) ?? 0,
            Tp = FusionBossJson.AsNumber(rewards["tp"]) ?? 0,
            TpVariableId = (int)(FusionBossJson.AsNumber(rewards["tpVariableId"]) ?? 0),
            Drops = ReadDrops(rewards["drops"]),
            FlyingBonuses = ReadBonuses(rewards["flyingBonuses"]),
        };
    }

    public string? SetRuleAmount(string rulePointer, string property, double value, string label)
    {
        if (property is not ("exp" or "gold" or "tp" or "tpVariableId"))
        {
            throw new ArgumentOutOfRangeException(nameof(property));
        }
        if (_session.GetValue(Combat, rulePointer) is not JsonObject)
        {
            return "Questa regola non esiste più in FusionCombat.json.";
        }
        return Bosses.SetInteger(Combat, $"{rulePointer}/{property}", value, 0, FusionBossStats.Maximum, label);
    }

    public string? SetRuleDrops(string rulePointer, IReadOnlyList<FusionBossDrop> drops)
    {
        ArgumentNullException.ThrowIfNull(drops);
        if (_session.GetValue(Combat, rulePointer) is not JsonObject)
        {
            return "Questa regola non esiste più in FusionCombat.json.";
        }
        var array = new JsonArray();
        for (var index = 0; index < drops.Count; index++)
        {
            var drop = drops[index];
            if (!FusionBossDropTypes.All.Contains(drop.Type, StringComparer.OrdinalIgnoreCase) || drop.DataId <= 0)
            {
                return $"Ricompensa {index + 1}: scegli il tipo e cosa viene lasciato.";
            }
            if (drop.Quantity is < 1 or > 999)
            {
                return $"Ricompensa {index + 1}: la quantità deve essere tra 1 e 999.";
            }
            if (double.IsNaN(drop.Chance) || drop.Chance < 0 || drop.Chance > 1)
            {
                return $"Ricompensa {index + 1}: la probabilità deve essere tra 0% e 100%.";
            }
            array.Add(new JsonObject
            {
                ["type"] = drop.Type.ToLowerInvariant(),
                ["dataId"] = drop.DataId,
                ["quantity"] = drop.Quantity,
                ["chance"] = FusionBossJson.Fraction(drop.Chance),
            });
        }
        return Write(Combat, $"{rulePointer}/drops", array);
    }

    public string? SetRuleFlyingBonuses(string rulePointer, IReadOnlyList<FusionBossFlyingBonus> bonuses)
    {
        ArgumentNullException.ThrowIfNull(bonuses);
        if (_session.GetValue(Combat, rulePointer) is not JsonObject)
        {
            return "Questa regola non esiste più in FusionCombat.json.";
        }
        var array = new JsonArray();
        for (var index = 0; index < bonuses.Count; index++)
        {
            var bonus = bonuses[index];
            if (bonus.Id <= 0 || double.IsNaN(bonus.Chance) || bonus.Chance < 0 || bonus.Chance > 1)
            {
                return $"Sfera bonus {index + 1}: serve un ID maggiore di zero e una probabilità tra 0% e 100%.";
            }
            array.Add(new JsonObject
            {
                ["id"] = bonus.Id,
                ["chance"] = FusionBossJson.Fraction(bonus.Chance),
            });
        }
        return Write(Combat, $"{rulePointer}/flyingBonuses", array);
    }

    public string? AddTagRule(string tag)
    {
        var value = (tag ?? string.Empty).Trim();
        if (ValidateTag(value) is { } error)
        {
            return error;
        }
        if (_session.GetValue(Combat, "/rewardRules/tags") is not JsonObject)
        {
            return "FusionCombat.json non ha il gruppo «rewardRules.tags».";
        }
        if (RuleTags().Any(existing => existing.Equals(value, StringComparison.OrdinalIgnoreCase)))
        {
            return $"Esiste già una regola per il tag «{value}».";
        }
        return Write(Combat, TagRulePointer(value), new JsonObject { ["drops"] = new JsonArray() });
    }

    public string? RemoveTagRule(string tag) =>
        Guard(() => _session.RemoveValue(Combat, TagRulePointer(tag)));

    private static IReadOnlyList<FusionBossDrop> ReadDrops(JsonNode? node) =>
        node is JsonArray drops
            ? drops.OfType<JsonObject>()
                .Select(drop => new FusionBossDrop(
                    FusionBossJson.AsString(drop["type"])?.Trim().ToLowerInvariant() ?? FusionBossDropTypes.Item,
                    (int)(FusionBossJson.AsNumber(drop["dataId"]) ??
                        FusionBossJson.AsNumber(drop["itemId"]) ??
                        FusionBossJson.AsNumber(drop["weaponId"]) ??
                        FusionBossJson.AsNumber(drop["armorId"]) ?? 0),
                    (int)(FusionBossJson.AsNumber(drop["quantity"]) ?? 1),
                    FusionBossJson.AsNumber(drop["chance"]) ?? 0))
                .ToArray()
            : [];

    private static IReadOnlyList<FusionBossFlyingBonus> ReadBonuses(JsonNode? node)
    {
        if (node is not JsonArray bonuses)
        {
            return [];
        }
        var result = new List<FusionBossFlyingBonus>();
        foreach (var bonus in bonuses)
        {
            if (bonus is JsonObject entry)
            {
                result.Add(new((int)(FusionBossJson.AsNumber(entry["id"]) ?? 0), FusionBossJson.AsNumber(entry["chance"]) ?? 1));
            }
            else if (FusionBossJson.AsNumber(bonus) is { } id)
            {
                result.Add(new((int)id, 1));
            }
        }
        return result;
    }

    // ---- Supporto -------------------------------------------------------------------------------

    private string? WriteEntity(string entityId, string property, JsonNode value) =>
        Bosses.EntityExists(entityId)
            ? Write(Combat, $"{EntityPointer(entityId)}/{property}", value)
            : $"La voce Fusion «{entityId}» non esiste in FusionCombat.json.";

    /// <summary>Scrive <c>gruppo.proprietà</c> creando il gruppo se la voce non lo aveva.</summary>
    private string? WriteEntityChild(string entityId, string group, string property, JsonNode value)
    {
        if (!Bosses.EntityExists(entityId))
        {
            return $"La voce Fusion «{entityId}» non esiste in FusionCombat.json.";
        }
        var groupPointer = $"{EntityPointer(entityId)}/{group}";
        return _session.GetValue(Combat, groupPointer) is JsonObject
            ? Write(Combat, $"{groupPointer}/{property}", value)
            : Write(Combat, groupPointer, new JsonObject { [property] = value });
    }

    private static string MissingRecord(int enemyId) => $"Il nemico #{enemyId} non esiste in Enemies.json.";

    private string? Write(FusionBossDataSource source, string pointer, JsonNode? value) =>
        WriteAll([(source, pointer, value)]);

    internal string? WriteAll(IEnumerable<(FusionBossDataSource Source, string Pointer, JsonNode? Value)> changes) =>
        Guard(() => _session.SetValues(changes));

    private static string? Guard(Action write)
    {
        try
        {
            write();
            return null;
        }
        catch (InvalidOperationException)
        {
            return "Non riesco a scrivere questo dato: nel file manca la struttura che lo contiene.";
        }
    }

    private static string? Guard(Func<bool> write) => Guard(() => { write(); });
}
