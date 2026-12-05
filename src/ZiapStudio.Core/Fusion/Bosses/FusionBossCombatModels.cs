using System.Globalization;

namespace ZiapStudio.Core.Fusion.Bosses;

/// <summary>Che ruolo ha un nemico in uno scontro.</summary>
public enum FusionBossEntityRole
{
    /// <summary>Il boss: ha la barra di vita in alto.</summary>
    Boss,

    /// <summary>Lo scudo del boss, una risorsa separata dalla vita.</summary>
    Shield,

    /// <summary>Nemici che entrano nello scontro (ondate, aiutanti).</summary>
    Support,
}

/// <summary>Un nemico che partecipa a uno scontro, con il motivo per cui ne fa parte.</summary>
public sealed record FusionBossEncounterEntityLink
{
    public string EncounterId { get; init; } = string.Empty;

    public string EntityId { get; init; } = string.Empty;

    public FusionBossEntityRole Role { get; init; }

    /// <summary>Da dove nasce il collegamento, ad esempio «Arena Regina» o «Ondata broodQueenAdds».</summary>
    public string Origin { get; init; } = string.Empty;
}

/// <summary>Nomi del database di gioco, per mostrare «Pozione» invece di «#73».</summary>
public sealed record FusionBossLookups
{
    private static readonly IReadOnlyDictionary<int, string> NoNames = new Dictionary<int, string>();

    public static FusionBossLookups Empty { get; } = new();

    public IReadOnlyDictionary<int, string> Items { get; init; } = NoNames;

    public IReadOnlyDictionary<int, string> Weapons { get; init; } = NoNames;

    public IReadOnlyDictionary<int, string> Armors { get; init; } = NoNames;

    /// <summary>Nemici di Enemies.json (RPG Maker).</summary>
    public IReadOnlyDictionary<int, string> Enemies { get; init; } = NoNames;

    /// <summary>Gli ID e i nomi tra cui scegliere per un tipo di ricompensa.</summary>
    public IReadOnlyDictionary<int, string> For(string dropType) => dropType.ToLowerInvariant() switch
    {
        FusionBossDropTypes.Weapon => Weapons,
        FusionBossDropTypes.Armor => Armors,
        _ => Items,
    };

    public string NameOf(string dropType, int dataId) =>
        For(dropType).TryGetValue(dataId, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : string.Create(CultureInfo.InvariantCulture, $"#{dataId}");
}

public static class FusionBossDropTypes
{
    public const string Item = "item";
    public const string Weapon = "weapon";
    public const string Armor = "armor";

    public static IReadOnlyList<string> All { get; } = [Item, Weapon, Armor];

    public static string Label(string type) => type.ToLowerInvariant() switch
    {
        Weapon => "Arma",
        Armor => "Armatura",
        _ => "Oggetto",
    };
}

/// <summary>Un oggetto, un'arma o un'armatura che il nemico può lasciare.</summary>
public sealed record FusionBossDrop(string Type, int DataId, int Quantity, double Chance);

/// <summary>Una sfera bonus che il nemico può lasciare (vita, punti tecnica, …).</summary>
public sealed record FusionBossFlyingBonus(int Id, double Chance);

/// <summary>
/// Una statistica di Enemies.json: indice in <c>params</c>, nome nel gioco, sigla di RPG Maker e
/// spiegazione. I nomi sono quelli che il giocatore legge (Punti Salute, Potere, Recupero…).
/// </summary>
public sealed record FusionBossStatDefinition(int Index, string Label, string Code, string Hint, int Minimum);

public static class FusionBossStats
{
    /// <summary>Valore massimo accettato per una statistica: oltre non ha più senso come dato di gioco.</summary>
    public const int Maximum = 99_999_999;

    public static IReadOnlyList<FusionBossStatDefinition> All { get; } =
    [
        new(0, "Punti Salute", "PS · MHP", "Quanti danni regge prima di essere sconfitto.", 1),
        new(1, "Punti Tecnica", "PT · MMP", "La riserva usata dalle sue abilità.", 0),
        new(2, "Potere", "ATK", "Potenza dei colpi fisici.", 0),
        new(3, "Resistenza", "DEF", "Riduce i danni fisici che subisce.", 0),
        new(4, "Attacco magico", "MAT", "Potenza dei colpi magici.", 0),
        new(5, "Difesa magica", "MDF", "Riduce i danni magici che subisce.", 0),
        new(6, "Agilità", "AGI", "Rapidità d'azione.", 0),
        new(7, "Recupero", "LUK", "Nel gioco la Fortuna si chiama Recupero.", 0),
    ];
}

/// <summary>Un tratto di RPG Maker presentato in modo semplice (tasso di colpo, evasione).</summary>
public sealed record FusionBossRateDefinition(int ExParameterId, string Label, string Code, string Hint);

public static class FusionBossRates
{
    /// <summary>Codice del tratto «parametro extra» (xparam) in RPG Maker.</summary>
    public const int ExParameterTraitCode = 22;

    public static IReadOnlyList<FusionBossRateDefinition> All { get; } =
    [
        new(0, "Tasso di Colpo", "HIT", "Probabilità di colpire il bersaglio."),
        new(1, "Evasione", "EVA", "Probabilità di schivare un colpo."),
    ];
}

/// <summary>Colori «#rrggbb» delle barre del boss.</summary>
public static class FusionBossColor
{
    /// <summary>Accetta «#abc», «#aabbcc» o le stesse senza «#» e restituisce «#aabbcc» minuscolo.</summary>
    public static bool TryNormalize(string? text, out string hex)
    {
        hex = string.Empty;
        var value = (text ?? string.Empty).Trim().TrimStart('#');
        if (value.Length == 3)
        {
            value = string.Concat(value.Select(character => new string(character, 2)));
        }
        if (value.Length != 6 || !value.All(Uri.IsHexDigit))
        {
            return false;
        }
        hex = "#" + value.ToLowerInvariant();
        return true;
    }

    public static bool TryParse(string? text, out byte red, out byte green, out byte blue)
    {
        red = green = blue = 0;
        if (!TryNormalize(text, out var hex))
        {
            return false;
        }
        red = byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        green = byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        blue = byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return true;
    }

    public static string ToHex(byte red, byte green, byte blue) =>
        string.Create(CultureInfo.InvariantCulture, $"#{red:x2}{green:x2}{blue:x2}");
}

public sealed record FusionBossBarPreset(string Id, string Name, string Color1, string Color2, string Note = "");

/// <summary>Configurazioni iniziali del catalogo universale. Il livello 1 si consuma per ultimo.</summary>
public static class FusionBossBarDefaults
{
    public const int MaximumBars = 99;

    public const string ShieldColor1 = "#5f6972";
    public const string ShieldColor2 = "#c6d0d6";

    public static IReadOnlyList<FusionBossBarPreset> Presets { get; } =
    [
        new("bar1", "Barra 1", "#8f1327", "#f04b55", "Ultimo livello di vita: si svuota quando il boss è quasi sconfitto."),
        new("bar2", "Barra 2", "#a84b0f", "#ff9f35", "Livello sopra la barra 1."),
        new("bar3", "Barra 3", "#123e96", "#3f87f5", "Livello sopra la barra 2. Colore iniziale anche per i livelli superiori."),
        new("shield", "Barra scudo", ShieldColor1, ShieldColor2, "Risorsa separata dai punti salute del boss."),
    ];

    /// <summary>
    /// Colori predefiniti della barra <paramref name="index"/> (0 = la prima a svuotarsi) quando
    /// il boss ne ha <paramref name="count"/>: la progressione finisce sempre sul rosso.
    /// </summary>
    public static (string First, string Second) For(int count, int index)
    {
        var preset = Presets[Math.Clamp(count - index - 1, 0, 2)];
        return (preset.Color1, preset.Color2);
    }
}
