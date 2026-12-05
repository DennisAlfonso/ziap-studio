using System.Globalization;
using System.Text.RegularExpressions;

namespace ZiapStudio.Core.Fusion.Bosses;

/// <summary>
/// Linguaggio comune del workspace Boss Battle per chi non conosce i contratti JSON:
/// trasforma identificatori tecnici e frame in testo leggibile. Ogni metodo è una
/// funzione pura, quindi la stessa formulazione vale per UI, tooltip e test.
/// </summary>
public static class FusionBossLanguage
{
    /// <summary>RPG Maker MZ esegue la logica di gioco a 60 frame al secondo.</summary>
    public const double FramesPerSecond = 60d;

    private static readonly Regex SeparatorPattern = new(@"[_\-.:/\s]+", RegexOptions.Compiled);
    private static readonly Regex CamelBoundary = new(@"([a-z0-9])([A-Z])", RegexOptions.Compiled);
    private static readonly Regex AcronymBoundary = new(@"([A-Z]+)([A-Z][a-z])", RegexOptions.Compiled);

    private static readonly IReadOnlyDictionary<string, string> KnownPhaseNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["intro"] = "Introduzione",
            ["combat"] = "Combattimento",
            ["victory"] = "Vittoria",
            ["failure"] = "Sconfitta",
            ["defeat"] = "Sconfitta",
        };

    /// <summary>
    /// Rende leggibile un identificatore: <c>darkRayTopPulse</c> diventa
    /// <c>Dark ray top pulse</c>. Le sigle in maiuscolo (HP, UI) restano intatte.
    /// </summary>
    public static string Humanize(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
        {
            return string.Empty;
        }

        var spaced = SeparatorPattern.Replace(identifier.Trim(), " ");
        spaced = AcronymBoundary.Replace(spaced, "$1 $2");
        spaced = CamelBoundary.Replace(spaced, "$1 $2");
        var words = spaced.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return string.Empty;
        }

        for (var index = 0; index < words.Length; index++)
        {
            var word = words[index];
            var isAcronym = word.Length > 1 && word.All(char.IsUpper);
            words[index] = isAcronym ? word : word.ToLowerInvariant();
        }
        var first = words[0];
        words[0] = char.ToUpperInvariant(first[0]) + first[1..];
        return string.Join(' ', words);
    }

    /// <summary>
    /// Nome mostrato per una fase quando l'autore non ne ha scritto uno: gli
    /// identificatori più comuni (intro, victory, failure…) hanno una traduzione fissa.
    /// </summary>
    public static string PhaseFallbackName(string phaseId) =>
        KnownPhaseNames.TryGetValue(phaseId, out var known) ? known : Humanize(phaseId);

    /// <summary>Vero per gli ID che hanno già una traduzione fissa (intro, victory, failure…).</summary>
    public static bool HasKnownPhaseName(string phaseId) => KnownPhaseNames.ContainsKey(phaseId);

    /// <summary>Converte i frame di gioco in secondi leggibili: <c>90</c> → <c>1,5 s</c>.</summary>
    public static string FormatSeconds(double frames, IFormatProvider? provider = null)
    {
        provider ??= CultureInfo.CurrentCulture;
        var seconds = Math.Max(0, frames) / FramesPerSecond;
        if (seconds >= 60)
        {
            var minutes = (int)(seconds / 60);
            var rest = (int)Math.Round(seconds - minutes * 60);
            if (rest == 60)
            {
                minutes++;
                rest = 0;
            }
            return rest == 0 ? $"{minutes} min" : $"{minutes} min {rest:00} s";
        }

        var format = seconds < 1 ? "0.##" : seconds < 10 ? "0.#" : "0";
        return $"{seconds.ToString(format, provider)} s";
    }

    /// <summary>
    /// Variante per istanti che dipendono dal runtime: i tempi non esatti sono
    /// preceduti da «dopo almeno» invece del simbolo tecnico ≥.
    /// </summary>
    public static string FormatStart(double frames, bool isExact, IFormatProvider? provider = null)
    {
        var text = FormatSeconds(frames, provider);
        return isExact ? text : $"≥ {text}";
    }

    /// <summary>Durata complessiva di una sequenza in parole semplici.</summary>
    public static string FormatSequenceDuration(
        int minimumFrames,
        bool hasDynamicTiming,
        IFormatProvider? provider = null)
    {
        if (minimumFrames <= 0)
        {
            return hasDynamicTiming ? "dipende dal gioco" : "istantanea";
        }
        var text = FormatSeconds(minimumFrames, provider);
        return hasDynamicTiming ? $"almeno {text}" : text;
    }

    /// <summary>
    /// Sceglie un passo «tondo» per le tacche di una linea del tempo, in frame,
    /// in modo che le etichette cadano su valori come 0,5 s, 1 s, 5 s, 10 s.
    /// </summary>
    public static int NiceTickFrames(double maximumFrames, int targetTicks = 8)
    {
        if (maximumFrames <= 0 || targetTicks <= 0)
        {
            return (int)FramesPerSecond;
        }
        var rawSeconds = maximumFrames / FramesPerSecond / targetTicks;
        ReadOnlySpan<double> candidates =
        [
            0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600,
        ];
        foreach (var candidate in candidates)
        {
            if (candidate >= rawSeconds)
            {
                return Math.Max(1, (int)Math.Round(candidate * FramesPerSecond));
            }
        }
        return (int)(candidates[^1] * FramesPerSecond);
    }
}
