using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZiapStudio.Services.Maps;

/// <summary>
/// Modello di Risonanza Psichica (contratto v1). Il riferimento è FHD_PsychicResonanceCore.js del gioco:
/// le fixture condivise in tests/psychic-resonance-contract.json tengono allineati i due.
/// </summary>
public static class PsychicResonanceModel
{
    public const int SchemaVersion = 1, Sectors = 8, MinRings = 2, MaxRings = 6;
    public static readonly string[] Symbols = ["triangle", "square", "circle", "diamond", "cross", "star"];
    public static readonly string[] Difficulties = ["easy1", "easy2", "medium", "hard", "veryHard1", "veryHard2"];
    public static readonly int[] Coefficients = [-2, -1, 1, 2];
    public static readonly string[] Baseline = ["rp01", "rp02", "rp03", "rp04", "rp05", "rp06"];
    /// <summary>Mosse minime indicative per categoria, usate solo per generare e suggerire.</summary>
    public static readonly (int Low, int High)[] Ranges = [(2, 3), (4, 5), (6, 8), (9, 12), (13, 16), (16, 20)];

    private static readonly Regex Id = new("^[A-Za-z][A-Za-z0-9_-]*$", RegexOptions.CultureInvariant);

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static int? Int(JsonNode? node)
    {
        if (node is not JsonValue v || v.GetValueKind() != System.Text.Json.JsonValueKind.Number) return null;
        return double.TryParse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out var d) && d == Math.Truncate(d) && Math.Abs(d) < int.MaxValue ? (int)d : null;
    }

    public static IReadOnlyList<string> Validate(JsonObject? puzzle)
    {
        var errors = new List<string>();
        if (puzzle is null) return ["La definizione non è un oggetto."];
        if (Text(puzzle["id"]) is not { } id || !Id.IsMatch(id)) errors.Add("Identificatore mancante o non valido.");
        if (string.IsNullOrEmpty(Text(puzzle["titleKey"]))) errors.Add("Manca la chiave del nome.");
        if (!Difficulties.Contains(Text(puzzle["difficulty"]))) errors.Add("Difficoltà sconosciuta.");
        if (Int(puzzle["order"]) is not >= 1) errors.Add("L'ordine deve essere un intero positivo.");
        if (puzzle["tutorialKeys"] is { } keys && (keys is not JsonArray list || list.Any(k => string.IsNullOrEmpty(Text(k))))) errors.Add("Chiavi del tutorial non valide.");
        if (puzzle["rings"] is not JsonArray { Count: >= MinRings and <= MaxRings } rings)
        {
            errors.Add($"Servono da {MinRings} a {MaxRings} anelli.");
            return errors;
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < rings.Count; i++)
        {
            if (rings[i] is not JsonObject ring) { errors.Add($"Anello {i + 1} non valido."); continue; }
            var name = Text(ring["id"]);
            if (name is null || !Id.IsMatch(name)) errors.Add($"Anello {i + 1}: identificatore non valido.");
            else if (!ids.Add(name)) errors.Add($"Anello {i + 1}: identificatore ripetuto.");
            var symbol = Text(ring["symbol"]);
            if (!Symbols.Contains(symbol)) errors.Add($"Anello {i + 1}: simbolo sconosciuto.");
            else if (!symbols.Add(symbol!)) errors.Add($"Anello {i + 1}: simbolo già usato.");
            if (Int(ring["phase"]) is not (>= 0 and < Sectors)) errors.Add($"Anello {i + 1}: fase iniziale da 1 a 8.");
            if (Int(ring["target"]) is not (>= 0 and < Sectors)) errors.Add($"Anello {i + 1}: bersaglio da 1 a 8.");
        }
        for (var i = 0; i < rings.Count; i++)
        {
            if (rings[i] is not JsonObject ring) continue;
            if (ring["links"] is null) continue;
            if (ring["links"] is not JsonArray links) { errors.Add($"Anello {i + 1}: legami non validi."); continue; }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in links)
            {
                var to = Text(node?["to"]);
                if (node is not JsonObject || to is null) { errors.Add($"Anello {i + 1}: legame non valido."); continue; }
                if (to == Text(ring["id"])) errors.Add($"Anello {i + 1}: legame con se stesso.");
                if (!ids.Contains(to)) errors.Add($"Anello {i + 1}: legame verso un anello che non c'è.");
                if (!seen.Add(to)) errors.Add($"Anello {i + 1}: due legami verso lo stesso anello.");
                if (Int(node["k"]) is not { } k || !Coefficients.Contains(k)) errors.Add($"Anello {i + 1}: forza del legame non ammessa.");
            }
        }
        if (errors.Count == 0 && rings.All(r => Int(r!["phase"]) == Int(r["target"]))) errors.Add("Il rompicapo parte già risolto.");
        return errors;
    }

    /// <summary>effects[i][j]: quanto si muove l'anello j ruotando i di un passo orario.</summary>
    public static int[][] Effects(JsonObject puzzle)
    {
        var rings = puzzle["rings"]!.AsArray();
        var index = rings.Select((r, i) => (Name: (string)r!["id"]!, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);
        return rings.Select((ring, i) =>
        {
            var delta = new int[rings.Count];
            delta[i] = 1;
            foreach (var link in ring!["links"] as JsonArray ?? []) delta[index[(string)link!["to"]!]] += Int(link["k"])!.Value;
            return delta;
        }).ToArray();
    }

    public static int[] Apply(int[][] effects, IReadOnlyList<int> phases, int ring, int direction) =>
        phases.Select((phase, i) => ((phase + direction * effects[ring][i]) % Sectors + Sectors) % Sectors).ToArray();

    private static int Encode(IReadOnlyList<int> phases)
    {
        var code = 0;
        for (var i = phases.Count - 1; i >= 0; i--) code = code * Sectors + phases[i];
        return code;
    }

    /// <summary>Distanza in mosse di ogni stato da <paramref name="from"/> (-1 = irraggiungibile). Le mosse sono reversibili.</summary>
    public static int[] Distances(int[][] effects, IReadOnlyList<int> from, CancellationToken cancel = default)
    {
        var n = effects.Length;
        var size = 1 << (3 * n);
        var distance = new int[size];
        Array.Fill(distance, -1);
        var queue = new int[size];
        int head = 0, tail = 0;
        queue[tail++] = Encode(from);
        distance[queue[0]] = 0;
        var moves = Enumerable.Range(0, n).SelectMany(r => new[] { 1, -1 }.Select(d => effects[r].Select(e => ((d * e) % Sectors + Sectors) % Sectors).ToArray())).ToArray();
        while (head < tail)
        {
            if ((head & 4095) == 0) cancel.ThrowIfCancellationRequested();
            var code = queue[head++];
            foreach (var move in moves)
            {
                var next = 0;
                for (var i = 0; i < n; i++) next |= (((code >> (3 * i)) + move[i]) & 7) << (3 * i);
                if (distance[next] >= 0) continue;
                distance[next] = distance[code] + 1;
                queue[tail++] = next;
            }
        }
        return distance;
    }

    /// <summary>Mosse minime dallo stato iniziale; null se non si risolve.</summary>
    public static int? Optimal(JsonObject puzzle, CancellationToken cancel = default)
    {
        var rings = puzzle["rings"]!.AsArray();
        var target = rings.Select(r => Int(r!["target"])!.Value).ToArray();
        var moves = Distances(Effects(puzzle), target, cancel)[Encode(rings.Select(r => Int(r!["phase"])!.Value).ToArray())];
        return moves < 0 ? null : moves;
    }

    public static int CategoryOf(int moves)
    {
        for (var i = 0; i < Ranges.Length; i++) if (moves <= Ranges[i].High) return i;
        return Ranges.Length - 1;
    }

    public sealed record Generated(bool Success, int[]? Phases, int Moves, int Longest, string Message);

    /// <summary>
    /// Sceglie le fasi iniziali fra gli stati che distano dal bersaglio quanto chiede la difficoltà: ogni stato scelto è
    /// quindi raggiungibile con mosse legali e il numero di mosse è quello ottimo. Stesso seme, stessa combinazione.
    /// </summary>
    public static Generated Generate(JsonObject puzzle, string difficulty, int seed, CancellationToken cancel = default)
    {
        var category = Array.IndexOf(Difficulties, difficulty);
        if (category < 0) throw new InvalidOperationException("Difficoltà sconosciuta.");
        var rings = puzzle["rings"]!.AsArray();
        var target = rings.Select(r => Int(r!["target"])!.Value).ToArray();
        var distance = Distances(Effects(puzzle), target, cancel);
        var longest = distance.Max();
        var (low, high) = Ranges[category];
        var candidates = Enumerable.Range(0, distance.Length).Where(i => distance[i] >= low && distance[i] <= high).ToList();
        if (candidates.Count == 0)
            return new(false, null, 0, longest, $"Con questi anelli e legami non si arriva a quella difficoltà: servono almeno {low} mosse e il massimo possibile è {longest}. Scegli una difficoltà più bassa o aggiungi legami.");
        var code = candidates[new Random(seed).Next(candidates.Count)];
        return new(true, Enumerable.Range(0, rings.Count).Select(i => (code >> (3 * i)) & 7).ToArray(), distance[code], longest, "Combinazione generata.");
    }
}
