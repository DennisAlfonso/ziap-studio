using System.Text.RegularExpressions;

namespace ZiapStudio.Core.Fusion.Enemies;

/// <summary>
/// Lettura e modifica della nota di un nemico. Ogni modifica tocca solo le righe interessate:
/// il testo libero, i tag sconosciuti e lo stile degli a capo restano come sono.
/// </summary>
public static partial class FusionEnemyNote
{
    /// <summary>I tag di livello di VisuMZ_3_EnemyLevels / YEP_EnemyLevels.</summary>
    [GeneratedRegex(@"<\s*((?:Minimum |Maximum )?Level(?: Bonus| Variance| Variable)?|Static Level Parameters|Show Level|Hide Level)\s*(?::\s*([^>]*))?>", RegexOptions.IgnoreCase)]
    private static partial Regex LevelTagRegex();

    [GeneratedRegex(@"^\s*<\s*ABS\s*>\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AbsOpenRegex();

    [GeneratedRegex(@"^\s*<\s*/\s*ABS\s*>\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AbsCloseRegex();

    /// <summary>Le coppie chiave/valore del blocco <c>&lt;ABS&gt;</c>, nell'ordine in cui sono scritte.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ReadAbs(string? note)
    {
        var lines = Split(note, out _);
        var (open, close) = FindAbs(lines);
        var result = new List<KeyValuePair<string, string>>();
        if (open < 0 || close < 0)
        {
            return result;
        }
        for (var index = open + 1; index < close; index++)
        {
            var separator = lines[index].IndexOf(':');
            if (separator > 0)
            {
                result.Add(new(lines[index][..separator].Trim(), lines[index][(separator + 1)..].Trim()));
            }
        }
        return result;
    }

    public static string? ReadAbsValue(string? note, string key) =>
        ReadAbs(note)
            .Where(pair => pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .Cast<string?>()
            .FirstOrDefault();

    /// <summary>Il nemico è marcato per Alpha ABS (ha il tag <c>&lt;ABS&gt;</c>, con o senza parametri).</summary>
    public static bool HasAbs(string? note) => FindAbs(Split(note, out _)).Open >= 0;

    /// <summary>
    /// Scrive una chiave del blocco <c>&lt;ABS&gt;</c>; un valore vuoto toglie la riga. Se la nota
    /// ha solo <c>&lt;ABS&gt;</c> senza chiusura, il blocco viene chiuso subito dopo i parametri.
    /// </summary>
    public static string SetAbsValue(string? note, string key, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var lines = Split(note, out var newline).ToList();
        var (open, close) = FindAbs(lines);
        var text = value?.Trim() ?? string.Empty;
        if (open < 0)
        {
            if (text.Length == 0)
            {
                return note ?? string.Empty;
            }
            if (lines.Count == 1 && lines[0].Length == 0)
            {
                lines.Clear();
            }
            lines.AddRange(["<ABS>", $"{key}:{text}", "</ABS>"]);
            return string.Join(newline, lines);
        }
        if (close < 0)
        {
            if (text.Length == 0)
            {
                return note ?? string.Empty;
            }
            lines.Insert(open + 1, $"{key}:{text}");
            lines.Insert(open + 2, "</ABS>");
            return string.Join(newline, lines);
        }
        var existing = -1;
        for (var index = open + 1; index < close; index++)
        {
            var separator = lines[index].IndexOf(':');
            if (separator > 0 && lines[index][..separator].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                existing = index;
                break;
            }
        }
        if (existing >= 0)
        {
            if (text.Length == 0)
            {
                lines.RemoveAt(existing);
            }
            else
            {
                var separator = lines[existing].IndexOf(':');
                lines[existing] = $"{lines[existing][..(separator + 1)]}{text}";
            }
        }
        else if (text.Length > 0)
        {
            lines.Insert(close, $"{key}:{text}");
        }
        return string.Join(newline, lines);
    }

    /// <summary>Un tag senza valore, ad esempio <c>&lt;fhdNoTelegraph&gt;</c>.</summary>
    public static bool HasFlag(string? note, string tag) => FlagRegex(tag).IsMatch(note ?? string.Empty);

    public static string SetFlag(string? note, string tag, bool enabled)
    {
        var current = note ?? string.Empty;
        if (HasFlag(current, tag) == enabled)
        {
            return current;
        }
        var lines = Split(current, out var newline).ToList();
        if (enabled)
        {
            if (lines.Count == 1 && lines[0].Length == 0)
            {
                lines.Clear();
            }
            // Si aggiunge dopo l'ultima riga con contenuto, lasciando in fondo le righe vuote già presenti.
            var insertAt = lines.Count;
            while (insertAt > 0 && lines[insertAt - 1].Trim().Length == 0)
            {
                insertAt--;
            }
            lines.Insert(insertAt, $"<{tag}>");
            return string.Join(newline, lines);
        }
        var regex = FlagRegex(tag);
        for (var index = lines.Count - 1; index >= 0; index--)
        {
            if (!regex.IsMatch(lines[index]))
            {
                continue;
            }
            var stripped = regex.Replace(lines[index], string.Empty);
            if (stripped.Trim().Length == 0)
            {
                lines.RemoveAt(index);
            }
            else
            {
                lines[index] = stripped;
            }
        }
        return string.Join(newline, lines);
    }

    /// <summary>I tag di livello presenti nella nota, come sono scritti.</summary>
    public static IReadOnlyList<string> ReadLevelTags(string? note) =>
        LevelTagRegex().Matches(note ?? string.Empty).Select(match => match.Value).ToArray();

    private static Regex FlagRegex(string tag) =>
        new($@"<\s*{Regex.Escape(tag)}\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string[] Split(string? note, out string newline)
    {
        var text = note ?? string.Empty;
        newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
    }

    private static (int Open, int Close) FindAbs(IReadOnlyList<string> lines)
    {
        var open = -1;
        for (var index = 0; index < lines.Count; index++)
        {
            if (open < 0 && AbsOpenRegex().IsMatch(lines[index]))
            {
                open = index;
            }
            else if (open >= 0 && AbsCloseRegex().IsMatch(lines[index]))
            {
                return (open, index);
            }
        }
        return (open, -1);
    }
}
