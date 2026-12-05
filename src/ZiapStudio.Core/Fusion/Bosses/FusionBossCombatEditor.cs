using System.Globalization;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;

namespace ZiapStudio.Core.Fusion.Bosses;

/// <summary>
/// Le modifiche ai dati di un boss e dei suoi nemici, scritte nella sessione di modifica.
/// Ogni metodo di scrittura restituisce <c>null</c> se ha funzionato oppure il motivo, già
/// in italiano, per cui il valore è stato rifiutato: l'interfaccia lo mostra accanto al campo.
/// </summary>
public sealed class FusionBossCombatEditor
{
    private const FusionBossDataSource Combat = FusionBossDataSource.Combat;
    private const FusionBossDataSource Enemies = FusionBossDataSource.Enemies;

    private readonly FusionBossEditSession _session;

    public FusionBossCombatEditor(FusionBossEditSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    public bool HasCombat => _session.HasSource(Combat);

    public bool HasEnemyDatabase => _session.HasSource(Enemies);

    public static string BossPointer(string bossId) =>
        $"/bosses/{FusionBossEditSession.EscapePointerSegment(bossId)}";

    public static string EntityPointer(string entityId) =>
        $"/enemies/{FusionBossEditSession.EscapePointerSegment(entityId)}";

    // ---- Collegamenti tra i file ------------------------------------------------------------

    public bool BossExists(string bossId) => _session.GetValue(Combat, BossPointer(bossId)) is JsonObject;

    public bool EntityExists(string entityId) => _session.GetValue(Combat, EntityPointer(entityId)) is JsonObject;

    /// <summary>L'entità nemica a cui il boss è collegato.</summary>
    public string? EntityIdOfBoss(string bossId) => ReadText(Combat, $"{BossPointer(bossId)}/enemy");

    /// <summary>Il nemico di RPG Maker (Enemies.json) a cui l'entità è collegata.</summary>
    public int? DatabaseEnemyId(string entityId) =>
        ReadNumber(Combat, $"{EntityPointer(entityId)}/abs/enemyId") is { } number && FusionBossJson.IsInteger(number)
            ? (int)number
            : null;

    /// <summary>Il puntatore al record di Enemies.json con quell'ID, o null se non esiste.</summary>
    public string? EnemyRecordPointer(int enemyId)
    {
        if (_session.WorkingStateOf(Enemies) is not JsonArray records)
        {
            return null;
        }
        for (var index = 0; index < records.Count; index++)
        {
            if (records[index] is JsonObject record &&
                FusionBossJson.AsNumber(record["id"]) is { } id &&
                (int)id == enemyId)
            {
                return $"/{index}";
            }
        }
        return null;
    }

    // ---- Letture ------------------------------------------------------------------------------

    public string? ReadText(FusionBossDataSource source, string pointer) =>
        FusionBossJson.AsString(_session.GetValue(source, pointer));

    public double? ReadNumber(FusionBossDataSource source, string pointer) =>
        FusionBossJson.AsNumber(_session.GetValue(source, pointer));

    public bool? ReadBool(FusionBossDataSource source, string pointer) =>
        FusionBossJson.AsBool(_session.GetValue(source, pointer));

    // ---- Scritture generiche ------------------------------------------------------------------

    /// <summary>Scrive un testo. Un testo vuoto non crea una proprietà che prima non c'era.</summary>
    public string? SetText(FusionBossDataSource source, string pointer, string? text)
    {
        var value = text ?? string.Empty;
        if (value.Length == 0 && _session.GetValue(source, pointer) is null)
        {
            return null;
        }
        return Write(source, pointer, JsonValue.Create(value));
    }

    public string? SetInteger(
        FusionBossDataSource source,
        string pointer,
        double value,
        long minimum,
        long maximum,
        string label)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return $"{label}: inserisci un numero.";
        }
        if (!FusionBossJson.IsInteger(value))
        {
            return $"{label}: serve un numero intero.";
        }
        var rounded = (long)Math.Round(value);
        if (rounded < minimum || rounded > maximum)
        {
            return string.Create(
                CultureInfo.CurrentCulture,
                $"{label}: il valore deve essere tra {minimum:N0} e {maximum:N0}.");
        }
        return Write(source, pointer, FusionBossJson.Integer(rounded));
    }

    public string? SetBool(FusionBossDataSource source, string pointer, bool value) =>
        Write(source, pointer, JsonValue.Create(value));

    // ---- Statistiche (Enemies.json) -----------------------------------------------------------

    public double? ReadStat(int enemyId, int index) =>
        EnemyRecordPointer(enemyId) is { } record
            ? ReadNumber(Enemies, $"{record}/params/{index}")
            : null;

    public string? SetStat(int enemyId, int index, double value)
    {
        var definition = FusionBossStats.All.FirstOrDefault(stat => stat.Index == index);
        if (definition is null)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        if (EnemyRecordPointer(enemyId) is not { } record)
        {
            return $"Il nemico #{enemyId} non esiste in Enemies.json.";
        }
        if (_session.GetValue(Enemies, $"{record}/params/{index}") is null)
        {
            return $"{definition.Label}: il nemico #{enemyId} non ha questo parametro.";
        }
        return SetInteger(
            Enemies,
            $"{record}/params/{index}",
            value,
            definition.Minimum,
            FusionBossStats.Maximum,
            definition.Label);
    }

    /// <summary>Precisione o evasione in percentuale (95 = 95%); null se il nemico non la definisce.</summary>
    public double? ReadRate(int enemyId, int exParameterId)
    {
        if (EnemyRecordPointer(enemyId) is not { } record ||
            _session.GetValue(Enemies, $"{record}/traits") is not JsonArray traits ||
            FindRateTrait(traits, exParameterId) is not { } index)
        {
            return null;
        }
        return FusionBossJson.AsNumber(traits[index]?["value"]) is { } rate
            ? Math.Round(rate * 100, 2)
            : null;
    }

    public string? SetRate(int enemyId, int exParameterId, double percent)
    {
        var definition = FusionBossRates.All.FirstOrDefault(rate => rate.ExParameterId == exParameterId);
        if (definition is null)
        {
            throw new ArgumentOutOfRangeException(nameof(exParameterId));
        }
        if (double.IsNaN(percent) || double.IsInfinity(percent))
        {
            return $"{definition.Label}: inserisci un numero.";
        }
        if (percent < 0 || percent > 1000)
        {
            return $"{definition.Label}: il valore deve essere tra 0 e 1000%.";
        }
        if (EnemyRecordPointer(enemyId) is not { } record ||
            _session.GetValue(Enemies, $"{record}/traits") is not JsonArray traits)
        {
            return $"Il nemico #{enemyId} non esiste in Enemies.json.";
        }
        var rate = FusionBossJson.Fraction(percent / 100);
        if (FindRateTrait(traits, exParameterId) is { } index)
        {
            return Write(Enemies, $"{record}/traits/{index}/value", rate);
        }
        // Il nemico non aveva il tratto: lo si aggiunge senza toccare gli altri.
        traits.Add(new JsonObject
        {
            ["code"] = FusionBossRates.ExParameterTraitCode,
            ["dataId"] = exParameterId,
            ["value"] = rate,
        });
        return Write(Enemies, $"{record}/traits", traits);
    }

    private static int? FindRateTrait(JsonArray traits, int exParameterId)
    {
        for (var index = 0; index < traits.Count; index++)
        {
            if (traits[index] is JsonObject trait &&
                FusionBossJson.AsNumber(trait["code"]) is { } code &&
                (int)code == FusionBossRates.ExParameterTraitCode &&
                FusionBossJson.AsNumber(trait["dataId"]) is { } dataId &&
                (int)dataId == exParameterId)
            {
                return index;
            }
        }
        return null;
    }

    // ---- Ricompense ---------------------------------------------------------------------------

    public double? ReadReward(string entityId, string property) =>
        ReadNumber(Combat, $"{EntityPointer(entityId)}/rewards/{property}");

    public string? SetExperience(string entityId, double value) =>
        SetRewardAmount(entityId, "exp", value, "Esperienza");

    public string? SetGold(string entityId, double value) =>
        SetRewardAmount(entityId, "gold", value, "Monete");

    /// <summary>
    /// Esperienza e monete stanno in due posti: i ricavi di Fusion e il database di RPG Maker. Il
    /// gioco ne usa uno solo a seconda del prefab, quindi quando i due valori coincidono si
    /// aggiornano insieme (un solo passo di annulla); se differiscono per scelta si cambia solo
    /// quello di Fusion.
    /// </summary>
    private string? SetRewardAmount(string entityId, string property, double value, string label)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return $"{label}: inserisci un numero.";
        }
        if (!FusionBossJson.IsInteger(value) || value < 0 || value > FusionBossStats.Maximum)
        {
            return string.Create(
                CultureInfo.CurrentCulture,
                $"{label}: serve un numero intero tra 0 e {FusionBossStats.Maximum:N0}.");
        }
        if (!EntityExists(entityId))
        {
            return $"L'entità «{entityId}» non esiste in FusionCombat.json.";
        }
        var amount = FusionBossJson.Integer((long)Math.Round(value));
        var rewardsPointer = $"{EntityPointer(entityId)}/rewards";
        var changes = new List<(FusionBossDataSource, string, JsonNode?)>();
        double previous;
        if (_session.GetValue(Combat, rewardsPointer) is not JsonObject)
        {
            previous = 0;
            changes.Add((Combat, rewardsPointer, NewRewards(property, amount)));
        }
        else
        {
            previous = ReadNumber(Combat, $"{rewardsPointer}/{property}") ?? 0;
            changes.Add((Combat, $"{rewardsPointer}/{property}", amount));
        }

        if (DatabaseEnemyId(entityId) is { } enemyId &&
            EnemyRecordPointer(enemyId) is { } record &&
            ReadNumber(Enemies, $"{record}/{property}") is { } legacy &&
            legacy > 0 &&
            Math.Abs(legacy - previous) < 0.5)
        {
            changes.Add((Enemies, $"{record}/{property}", amount));
        }
        return WriteAll(changes);
    }

    private static JsonObject NewRewards(string property, JsonNode amount)
    {
        var rewards = new JsonObject
        {
            ["exp"] = 0,
            ["gold"] = 0,
            ["drops"] = new JsonArray(),
            ["flyingBonuses"] = new JsonArray(),
        };
        rewards[property] = amount.DeepClone();
        return rewards;
    }

    public IReadOnlyList<FusionBossDrop> ReadDrops(string entityId)
    {
        if (_session.GetValue(Combat, $"{EntityPointer(entityId)}/rewards/drops") is not JsonArray drops)
        {
            return [];
        }
        var result = new List<FusionBossDrop>();
        foreach (var node in drops)
        {
            if (node is not JsonObject drop)
            {
                continue;
            }
            var type = FusionBossJson.AsString(drop["type"])?.Trim().ToLowerInvariant() ?? FusionBossDropTypes.Item;
            var dataId = (int)(FusionBossJson.AsNumber(drop["dataId"]) ??
                FusionBossJson.AsNumber(drop["itemId"]) ??
                FusionBossJson.AsNumber(drop["weaponId"]) ??
                FusionBossJson.AsNumber(drop["armorId"]) ?? 0);
            var quantity = (int)(FusionBossJson.AsNumber(drop["quantity"]) ?? 1);
            var chance = FusionBossJson.AsNumber(drop["chance"]) ?? 0;
            result.Add(new FusionBossDrop(type, dataId, quantity, chance));
        }
        return result;
    }

    public string? SetDrops(string entityId, IReadOnlyList<FusionBossDrop> drops)
    {
        ArgumentNullException.ThrowIfNull(drops);
        for (var index = 0; index < drops.Count; index++)
        {
            if (ValidateDrop(drops[index], index + 1) is { } error)
            {
                return error;
            }
        }
        var array = new JsonArray();
        foreach (var drop in drops)
        {
            array.Add(new JsonObject
            {
                ["type"] = drop.Type.ToLowerInvariant(),
                ["dataId"] = drop.DataId,
                ["quantity"] = drop.Quantity,
                ["chance"] = FusionBossJson.Fraction(drop.Chance),
            });
        }
        return WriteReward(entityId, "drops", array);
    }

    private static string? ValidateDrop(FusionBossDrop drop, int position)
    {
        if (!FusionBossDropTypes.All.Contains(drop.Type, StringComparer.OrdinalIgnoreCase))
        {
            return $"Ricompensa {position}: il tipo deve essere oggetto, arma o armatura.";
        }
        if (drop.DataId <= 0)
        {
            return $"Ricompensa {position}: scegli cosa viene lasciato.";
        }
        if (drop.Quantity < 1 || drop.Quantity > 999)
        {
            return $"Ricompensa {position}: la quantità deve essere tra 1 e 999.";
        }
        if (double.IsNaN(drop.Chance) || drop.Chance < 0 || drop.Chance > 1)
        {
            return $"Ricompensa {position}: la probabilità deve essere tra 0% e 100%.";
        }
        return null;
    }

    public IReadOnlyList<FusionBossFlyingBonus> ReadFlyingBonuses(string entityId)
    {
        if (_session.GetValue(Combat, $"{EntityPointer(entityId)}/rewards/flyingBonuses") is not JsonArray bonuses)
        {
            return [];
        }
        var result = new List<FusionBossFlyingBonus>();
        foreach (var node in bonuses)
        {
            switch (node)
            {
                case JsonObject bonus:
                    result.Add(new FusionBossFlyingBonus(
                        (int)(FusionBossJson.AsNumber(bonus["id"]) ?? 0),
                        FusionBossJson.AsNumber(bonus["chance"]) ?? 1));
                    break;
                case JsonValue value when FusionBossJson.AsNumber(value) is { } id:
                    result.Add(new FusionBossFlyingBonus((int)id, 1));
                    break;
            }
        }
        return result;
    }

    public string? SetFlyingBonuses(string entityId, IReadOnlyList<FusionBossFlyingBonus> bonuses)
    {
        ArgumentNullException.ThrowIfNull(bonuses);
        for (var index = 0; index < bonuses.Count; index++)
        {
            var bonus = bonuses[index];
            if (bonus.Id <= 0)
            {
                return $"Sfera bonus {index + 1}: l'ID deve essere maggiore di zero.";
            }
            if (double.IsNaN(bonus.Chance) || bonus.Chance < 0 || bonus.Chance > 1)
            {
                return $"Sfera bonus {index + 1}: la probabilità deve essere tra 0% e 100%.";
            }
        }
        var array = new JsonArray();
        foreach (var bonus in bonuses)
        {
            array.Add(new JsonObject
            {
                ["id"] = bonus.Id,
                ["chance"] = FusionBossJson.Fraction(bonus.Chance),
            });
        }
        return WriteReward(entityId, "flyingBonuses", array);
    }

    private string? WriteReward(string entityId, string property, JsonArray array)
    {
        if (!EntityExists(entityId))
        {
            return $"L'entità «{entityId}» non esiste in FusionCombat.json.";
        }
        var rewardsPointer = $"{EntityPointer(entityId)}/rewards";
        if (_session.GetValue(Combat, rewardsPointer) is not JsonObject)
        {
            var rewards = NewRewards("exp", 0);
            rewards[property] = array;
            return Write(Combat, rewardsPointer, rewards);
        }
        return Write(Combat, $"{rewardsPointer}/{property}", array);
    }

    // ---- Tag di identità ----------------------------------------------------------------------

    public IReadOnlyList<string> ReadTags(string entityId) =>
        _session.GetValue(Combat, $"{EntityPointer(entityId)}/identity/tags") is JsonArray tags
            ? tags.Select(tag => FusionBossJson.AsString(tag)).OfType<string>().ToArray()
            : [];

    public string? SetTags(string entityId, IReadOnlyList<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var cleaned = new List<string>();
        foreach (var tag in tags.Select(tag => tag.Trim()).Where(tag => tag.Length > 0))
        {
            if (!tag.All(character => char.IsLetterOrDigit(character) || character is '_' or '-' or '.' or ':'))
            {
                return $"Il tag «{tag}» contiene caratteri non ammessi: usa lettere, numeri e _ - . :";
            }
            if (!cleaned.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                cleaned.Add(tag);
            }
        }
        if (cleaned.Count == 0)
        {
            return "Il nemico deve avere almeno un tag: il gioco non carica entità senza.";
        }
        if (!EntityExists(entityId))
        {
            return $"L'entità «{entityId}» non esiste in FusionCombat.json.";
        }
        var array = new JsonArray();
        foreach (var tag in cleaned)
        {
            array.Add(tag);
        }
        var identityPointer = $"{EntityPointer(entityId)}/identity";
        return _session.GetValue(Combat, identityPointer) is JsonObject
            ? Write(Combat, $"{identityPointer}/tags", array)
            : Write(Combat, identityPointer, new JsonObject { ["tags"] = array });
    }

    // ---- Barre di vita ------------------------------------------------------------------------

    /// <summary>Numero di livelli di vita, da 1 a 99 (1 se manca).</summary>
    public int ReadBarCount(string bossId)
    {
        var count = ReadNumber(Combat, $"{BossPointer(bossId)}/healthBars/count");
        return count is { } number
            ? Math.Clamp((int)Math.Floor(number), 1, FusionBossBarDefaults.MaximumBars)
            : 1;
    }

    /// <summary>I colori della barra <paramref name="index"/>; quelli mancanti sono i predefiniti della HUD.</summary>
    public (string First, string Second) ReadBarColors(string bossId, int index)
    {
        var defaults = FusionBossBarDefaults.For(ReadBarCount(bossId), index);
        var pointer = $"{BossPointer(bossId)}/healthBars/colors/{index}";
        return (
            ReadHex($"{pointer}/color1") ?? defaults.First,
            ReadHex($"{pointer}/color2") ?? defaults.Second);
    }

    public string? SetBarCount(string bossId, int count, IReadOnlyList<FusionBossBarPreset>? presets = null)
    {
        if (count < 1 || count > FusionBossBarDefaults.MaximumBars)
        {
            return $"Le barre di vita vanno da 1 a {FusionBossBarDefaults.MaximumBars}.";
        }
        if (!BossExists(bossId))
        {
            return $"Il boss «{bossId}» non esiste in FusionCombat.json.";
        }
        return WriteHealthBars(bossId, count, colors => { }, presets);
    }

    public string? SetBarColor(string bossId, int index, bool second, string hex)
    {
        var current = ReadBarColors(bossId, index);
        return SetBarColors(bossId, index, second ? current.First : hex, second ? hex : current.Second);
    }

    public string? SetBarColors(string bossId, int index, string first, string second)
    {
        if (!FusionBossColor.TryNormalize(first, out var color1) || !FusionBossColor.TryNormalize(second, out var color2))
        {
            return "Il colore deve essere nel formato #rrggbb, ad esempio #3f87f5.";
        }
        if (!BossExists(bossId))
        {
            return $"Il boss «{bossId}» non esiste in FusionCombat.json.";
        }
        var count = ReadBarCount(bossId);
        if (index < 0 || index >= count)
        {
            return "Questa barra non esiste: aumenta prima il numero di barre.";
        }
        return WriteHealthBars(bossId, count, colors =>
        {
            if (colors[index] is JsonObject entry)
            {
                entry["color1"] = color1;
                entry["color2"] = color2;
            }
        });
    }

    /// <summary>
    /// Riscrive <c>healthBars</c> in un colpo solo (un solo passo di annulla), tenendo ogni altra
    /// proprietà e completando con i colori predefiniti le barre che ne erano prive.
    /// </summary>
    private string? WriteHealthBars(string bossId, int count, Action<JsonArray> adjustColors, IReadOnlyList<FusionBossBarPreset>? presets = null)
    {
        var pointer = $"{BossPointer(bossId)}/healthBars";
        var healthBars = _session.GetValue(Combat, pointer) as JsonObject ?? new JsonObject();
        var existing = healthBars["colors"] as JsonArray ?? new JsonArray();
        var previousCount = ReadBarCount(bossId);
        var colors = new JsonArray();
        for (var index = 0; index < count; index++)
        {
            // Le barre sono salvate nell'ordine di consumo: cambiando quantità si
            // mantengono i livelli inferiori alla fine dell'array.
            var previousIndex = index + previousCount - count;
            var entry = previousIndex >= 0 && previousIndex < existing.Count && existing[previousIndex] is JsonObject current
                ? (JsonObject)current.DeepClone()
                : new JsonObject();
            var defaults = FusionBossBarDefaults.For(count, index);
            var preset = presets?.FirstOrDefault(item => item.Id == $"bar{Math.Clamp(count - index, 1, 3)}");
            if (preset is not null) defaults = (preset.Color1, preset.Color2);
            if (!entry.ContainsKey("id"))
            {
                var id = $"bar{count - index}";
                // Gli ID legacy erano numerati nell'ordine opposto: evita duplicati.
                if (existing.OfType<JsonObject>().Any(item => FusionBossJson.AsString(item["id"]) == id)) id = $"bar-{Guid.NewGuid():N}";
                entry["id"] = id;
            }
            if (FusionBossColor.TryNormalize(FusionBossJson.AsString(entry["color1"]), out _) == false)
            {
                entry["color1"] = defaults.First;
            }
            if (FusionBossColor.TryNormalize(FusionBossJson.AsString(entry["color2"]), out _) == false)
            {
                entry["color2"] = defaults.Second;
            }
            colors.Add(entry);
        }
        adjustColors(colors);
        healthBars["count"] = count;
        healthBars["colors"] = colors;
        return Write(Combat, pointer, healthBars);
    }

    // ---- Scudo --------------------------------------------------------------------------------

    public bool HasShield(string bossId) =>
        _session.GetValue(Combat, $"{BossPointer(bossId)}/shieldBar") is JsonObject;

    public (string First, string Second) ReadShieldColors(string bossId)
    {
        var pointer = $"{BossPointer(bossId)}/shieldBar/color";
        return (
            ReadHex($"{pointer}/color1") ?? FusionBossBarDefaults.ShieldColor1,
            ReadHex($"{pointer}/color2") ?? FusionBossBarDefaults.ShieldColor2);
    }

    public string? SetShieldColor(string bossId, bool second, string hex)
    {
        var current = ReadShieldColors(bossId);
        return SetShieldColors(bossId, second ? current.First : hex, second ? hex : current.Second);
    }

    public string? SetShieldColors(string bossId, string first, string second)
    {
        if (!FusionBossColor.TryNormalize(first, out var color1) || !FusionBossColor.TryNormalize(second, out var color2))
        {
            return "Il colore deve essere nel formato #rrggbb, ad esempio #c6d0d6.";
        }
        if (!HasShield(bossId))
        {
            return "Questo boss non ha una barra dello scudo.";
        }
        var colors = _session.GetValue(Combat, $"{BossPointer(bossId)}/shieldBar/color") as JsonObject
            ?? new JsonObject();
        colors["color1"] = color1;
        colors["color2"] = color2;
        return Write(Combat, $"{BossPointer(bossId)}/shieldBar/color", colors);
    }

    // ---- Supporto -----------------------------------------------------------------------------

    private string? ReadHex(string pointer) =>
        FusionBossColor.TryNormalize(ReadText(Combat, pointer), out var hex) ? hex : null;

    private const string MissingStructureMessage =
        "Non riesco a scrivere questo dato: nel file manca la struttura che lo contiene.";

    private string? Write(FusionBossDataSource source, string pointer, JsonNode? value) =>
        WriteAll([(source, pointer, value)]);

    private string? WriteAll(IEnumerable<(FusionBossDataSource Source, string Pointer, JsonNode? Value)> changes)
    {
        try
        {
            _session.SetValues(changes);
            return null;
        }
        catch (InvalidOperationException)
        {
            return MissingStructureMessage;
        }
    }
}
