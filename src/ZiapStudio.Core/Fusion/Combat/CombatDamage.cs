using System.Globalization;
using System.Text.RegularExpressions;

namespace ZiapStudio.Core.Fusion.Combat;

public enum CombatDamageKind
{
    None,
    M0,
    B2,
    /// <summary>Il plugin calcola il danno: la formula di RPG Maker non è usata.</summary>
    Plugin,
    /// <summary>Formula che Studio non riconosce: mostrata com'è, mai eseguita.</summary>
    Formula,
}

/// <summary>Coefficiente letto da una formula M0: <c>Math.max(statistiche * k, minimo)</c>.</summary>
public sealed record M0Formula(double Coefficient, double Minimum, IReadOnlyList<string> Stats);

/// <summary>Riconosce per confronto di testo le forme di formula usate dalle abilità. Non esegue nulla.</summary>
public static partial class CombatDamageFormulas
{
    public static M0Formula? RecognizeM0(string? formula)
    {
        var text = (formula ?? string.Empty).Trim();
        if (SingleStat().Match(text) is { Success: true } single)
        {
            return Build(single, [single.Groups["stat"].Value]);
        }
        return HpPlusMastery().Match(text) is { Success: true } sum ? Build(sum, ["mhp", "msh"]) : null;
    }

    /// <summary>Sostituisce soltanto il coefficiente di una formula M0 riconosciuta, lasciando il resto com'è. Null se la forma non è riconosciuta.</summary>
    public static string? WithM0Coefficient(string? formula, double coefficient)
    {
        var text = (formula ?? string.Empty).Trim();
        var match = SingleStat().Match(text);
        if (!match.Success) match = HpPlusMastery().Match(text);
        if (!match.Success) return null;
        var group = match.Groups["k"];
        return text[..group.Index] + coefficient.ToString("0.####", CultureInfo.InvariantCulture) + text[(group.Index + group.Length)..];
    }

    public static string StatName(string stat) => stat.ToUpperInvariant() switch
    {
        "ATK" => "Potere",
        "MHP" => "PS massimi",
        "MSH" => "Maestria Hex",
        "DEF" => "Resistenza",
        "MAT" => "Numen",
        _ => stat,
    };

    private static M0Formula Build(Match match, IReadOnlyList<string> stats) => new(
        double.Parse(match.Groups["k"].Value, CultureInfo.InvariantCulture),
        double.Parse(match.Groups["min"].Value, CultureInfo.InvariantCulture),
        stats);

    [GeneratedRegex(@"^Math\.max\(\s*Number\(a\.(?<stat>atk|mhp|msh|def|mat) \|\| 0\) \* (?<k>\d+(\.\d+)?), (?<min>\d+(\.\d+)?)\)$")]
    private static partial Regex SingleStat();

    [GeneratedRegex(@"^Math\.max\(\(Number\(a\.mhp \|\| 0\) \+ Number\(a\.msh \|\| \(a\.customParam && a\.customParam\(1\)\) \|\| 0\)\) \* (?<k>\d+(\.\d+)?), (?<min>\d+(\.\d+)?)\)$")]
    private static partial Regex HpPlusMastery();
}
