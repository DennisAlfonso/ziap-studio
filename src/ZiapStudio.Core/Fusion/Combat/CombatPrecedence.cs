using System.Globalization;
using System.Text.Json;

namespace ZiapStudio.Core.Fusion.Combat;

/// <summary>Una sorgente della catena: <c>skill:TAG</c>, <c>state:TAG</c> o <c>state:maxTurns</c>.</summary>
public sealed record PrecedenceStep(string Source, string? Value, bool Wins);

public sealed record EffectiveValue(string Value, string Source, IReadOnlyList<PrecedenceStep> Steps);

/// <summary>
/// Risolve «quale valore vince» secondo le catene del contratto. Non calcola danni né cure: lo stesso
/// algoritmo è provato contro i plugin veri da tools/test_fhd_combat_authoring.js, sugli stessi casi.
/// </summary>
public static class CombatPrecedenceResolver
{
    public static EffectiveValue Resolve(
        CombatPrecedenceRule rule,
        Func<string, string?> skillTag,
        Func<string, string?> stateTag,
        int? maxTurns,
        int stateId)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var numeric = rule.Default.ValueKind == JsonValueKind.Number;
        var steps = new List<PrecedenceStep>();
        string? winner = null;
        var source = "default";
        foreach (var entry in rule.Chain)
        {
            var separator = entry.IndexOf(':');
            var from = entry[..separator];
            var name = entry[(separator + 1)..].Replace("{state}", stateId.ToString(CultureInfo.InvariantCulture));
            var raw = from == "skill" ? skillTag(name)
                : name == "maxTurns" ? maxTurns?.ToString(CultureInfo.InvariantCulture)
                : stateTag(name);
            var usable = numeric
                ? double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && (rule.ZeroWins || number > 0)
                : !string.IsNullOrWhiteSpace(raw);
            var wins = usable && winner is null;
            if (wins)
            {
                winner = numeric
                    ? double.Parse(raw!, CultureInfo.InvariantCulture).ToString("0.####", CultureInfo.InvariantCulture)
                    : raw!.Trim();
                source = $"{from}:{name}";
            }
            steps.Add(new PrecedenceStep($"{from}:{name}", raw, wins));
        }
        var fallback = numeric ? rule.Default.GetDouble().ToString("0.####", CultureInfo.InvariantCulture) : rule.Default.GetString() ?? string.Empty;
        steps.Add(new PrecedenceStep("default", fallback, winner is null));
        return new EffectiveValue(winner ?? fallback, source, steps);
    }
}
