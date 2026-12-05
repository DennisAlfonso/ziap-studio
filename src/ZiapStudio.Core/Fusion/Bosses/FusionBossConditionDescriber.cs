using System.Globalization;
using System.Text.Json;

namespace ZiapStudio.Core.Fusion.Bosses;

/// <summary>
/// Traduce le condizioni dichiarative dei contratti (<c>["bossHpBelow", 7000]</c>,
/// <c>["any", …]</c>, <c>{"signal": "player:defeated"}</c>) in frasi italiane.
/// Il risultato è una proposizione al presente indicativo che può essere preceduta da
/// «Quando» o da «Attende il momento in cui», così lo stesso testo serve transizioni,
/// attese e tooltip senza dover conoscere il vocabolario del runtime.
/// </summary>
public static class FusionBossConditionDescriber
{
    private const int MaximumDepth = 6;

    /// <summary>
    /// Descrive la condizione come proposizione, ad esempio «il boss viene sconfitto».
    /// <paramref name="sequenceName"/> permette di mostrare il nome leggibile di una
    /// sequenza invece del suo identificatore.
    /// </summary>
    public static string Describe(JsonElement condition, Func<string, string>? sequenceName = null) =>
        Clause(condition, sequenceName, 0);

    /// <summary>Frase completa per una transizione di fase: «Quando il boss viene sconfitto».</summary>
    public static string DescribeTransition(
        JsonElement? condition,
        Func<string, string>? sequenceName = null)
    {
        if (condition is not { } value)
        {
            return "Sempre, appena la fase può terminare";
        }
        return Capitalize($"quando {Describe(value, sequenceName)}");
    }

    private static string Clause(JsonElement condition, Func<string, string>? names, int depth)
    {
        if (depth > MaximumDepth)
        {
            return "si verifica una condizione composta";
        }

        switch (condition.ValueKind)
        {
            case JsonValueKind.String:
                return Named(condition.GetString() ?? string.Empty, [], names, depth);
            case JsonValueKind.Array:
                var parts = condition.EnumerateArray().ToArray();
                if (parts.Length == 0)
                {
                    return "sempre";
                }
                return parts[0].ValueKind == JsonValueKind.String
                    ? Named(parts[0].GetString() ?? string.Empty, parts[1..], names, depth)
                    : $"si verifica {Raw(condition)}";
            case JsonValueKind.Object:
                return condition.TryGetProperty("signal", out var signal) &&
                    signal.ValueKind == JsonValueKind.String
                        ? Signal(signal.GetString() ?? string.Empty)
                        : $"si verifica {Raw(condition)}";
            case JsonValueKind.True:
                return "sempre";
            case JsonValueKind.False:
                return "mai";
            default:
                return Raw(condition);
        }
    }

    private static string Named(
        string name,
        JsonElement[] args,
        Func<string, string>? names,
        int depth)
    {
        switch (name)
        {
            case "bossDefeated":
                return "il boss viene sconfitto";
            case "bossHpBelow":
                return $"i punti vita del boss scendono sotto {Text(args, 0)}";
            case "signal":
                return Signal(Text(args, 0));
            case "switch":
                return $"l'interruttore #{Text(args, 0)} è " +
                    (args.Length > 1 && args[1].ValueKind == JsonValueKind.False ? "disattivo" : "attivo");
            case "sequenceCompleted":
                return $"la sequenza “{SequenceLabel(Text(args, 0), names)}” si conclude";
            case "sequenceFailed":
                return $"la sequenza “{SequenceLabel(Text(args, 0), names)}” fallisce";
            case "mechanicCompleted":
                return $"la meccanica “{Text(args, 0)}” viene completata";
            case "mechanicFailed":
                return $"la meccanica “{Text(args, 0)}” fallisce";
            case "mechanicReady":
                return $"la meccanica “{Text(args, 0)}” è pronta";
            case "mechanicResolved":
                return $"la meccanica “{Text(args, 0)}” viene risolta";
            case "mechanicActive":
                return $"la meccanica “{Text(args, 0)}” diventa attiva";
            case "puzzleCompleted":
                return $"il puzzle “{Text(args, 0)}” viene completato";
            case "waveComplete":
                return $"l'ondata “{Text(args, 0)}” è terminata";
            case "roleMovementComplete":
                return $"{Role(Text(args, 0))} ha finito di muoversi";
            case "resourceAtLeast":
                return $"la risorsa “{Text(args, 0)}” raggiunge almeno {Text(args, 1)}";
            case "resourceAtMost":
                return $"la risorsa “{Text(args, 0)}” scende a {Text(args, 1)} o meno";
            case "any":
                return Alternatives(args, names, depth);
            case "all":
                return JoinWith(args.Select(arg => Clause(arg, names, depth + 1)).ToArray(), "e");
            case "not":
                return Negation(args, names, depth);
            default:
                var humanized = FusionBossLanguage.Humanize(name).ToLowerInvariant();
                return args.Length == 0
                    ? $"si verifica «{humanized}»"
                    : $"si verifica «{humanized}» ({string.Join(", ", args.Select(Raw))})";
        }
    }

    private static string Alternatives(JsonElement[] args, Func<string, string>? names, int depth)
    {
        // «una delle sequenze “A”, “B” o “C” fallisce» è molto più chiaro di tre clausole.
        foreach (var (key, verb) in new[]
        {
            ("sequenceFailed", "fallisce"),
            ("sequenceCompleted", "si conclude"),
        })
        {
            var sequenceIds = args
                .Where(arg => arg.ValueKind == JsonValueKind.Array &&
                    arg.GetArrayLength() == 2 &&
                    arg[0].ValueKind == JsonValueKind.String &&
                    arg[0].GetString() == key &&
                    arg[1].ValueKind == JsonValueKind.String)
                .Select(arg => SequenceLabel(arg[1].GetString() ?? string.Empty, names))
                .ToArray();
            if (sequenceIds.Length > 1 && sequenceIds.Length == args.Length)
            {
                var quoted = sequenceIds.Select(id => $"“{id}”").ToArray();
                return $"una delle sequenze {JoinWith(quoted, "o")} {verb}";
            }
        }

        return JoinWith(args.Select(arg => Clause(arg, names, depth + 1)).ToArray(), "oppure");
    }

    private static string Negation(JsonElement[] args, Func<string, string>? names, int depth)
    {
        if (args.Length == 0)
        {
            return "non succede nulla";
        }
        var inner = args[0];
        if (inner.ValueKind == JsonValueKind.Array &&
            inner.GetArrayLength() > 0 &&
            inner[0].ValueKind == JsonValueKind.String)
        {
            var innerName = inner[0].GetString();
            var innerArgs = inner.EnumerateArray().Skip(1).ToArray();
            if (innerName == "waveComplete")
            {
                return $"l'ondata “{Text(innerArgs, 0)}” non è ancora terminata";
            }
            if (innerName == "bossDefeated")
            {
                return "il boss non è ancora stato sconfitto";
            }
        }
        return $"non è vero che {Clause(inner, names, depth + 1)}";
    }

    private static string Signal(string signal) => signal switch
    {
        "player:defeated" => "il giocatore viene sconfitto",
        "" => "arriva un segnale",
        _ => $"arriva il segnale “{signal}”",
    };

    private static string Role(string role) => role.ToLowerInvariant() switch
    {
        "boss" => "il boss",
        "" => "il ruolo",
        _ => $"il ruolo “{role}”",
    };

    private static string SequenceLabel(string id, Func<string, string>? names) =>
        names?.Invoke(id) is { Length: > 0 } label ? label : id;

    private static string JoinWith(string[] items, string conjunction) => items.Length switch
    {
        0 => string.Empty,
        1 => items[0],
        2 => $"{items[0]} {conjunction} {items[1]}",
        _ => $"{string.Join(", ", items[..^1])} {conjunction} {items[^1]}",
    };

    private static string Text(JsonElement[] args, int index) =>
        index < args.Length ? Raw(args[index]) : "?";

    private static string Raw(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Number => value.TryGetDouble(out var number)
            ? number.ToString("0.##", CultureInfo.InvariantCulture)
            : value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "nessun valore",
        _ => value.GetRawText(),
    };

    private static string Capitalize(string value) =>
        string.IsNullOrEmpty(value) ? value : char.ToUpperInvariant(value[0]) + value[1..];
}
