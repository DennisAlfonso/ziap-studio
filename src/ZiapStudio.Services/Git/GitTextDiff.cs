using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ZiapStudio.Services.Git;

public enum GitDiffKind { Same, Removed, Added, Changed, Gap }

public sealed record GitDiffRow(GitDiffKind Kind, int? LeftNumber, string Left, int? RightNumber, string Right);

/// <summary>Confronto riga per riga (algoritmo di Myers), presentato affiancato con poche righe di contesto.</summary>
public static class GitTextDiff
{
    private const int MaxDifferences = 3000;
    private const int MaxLineLength = 400;

    /// <summary>Testo del file, o null se è binario o troppo grande.</summary>
    public static string? Decode(byte[]? content)
    {
        if (content is null) return string.Empty;
        if (content.Length > 8 * 1024 * 1024 || content.AsSpan(0, Math.Min(content.Length, 8000)).Contains((byte)0))
            return null;
        return Encoding.UTF8.GetString(content).TrimStart('﻿');
    }

    /// <summary>null quando i file sono troppo diversi per un confronto leggibile.</summary>
    public static IReadOnlyList<GitDiffRow>? Compare(string before, string after, bool json = false, int context = 3)
    {
        var left = Lines(before, json);
        var right = Lines(after, json);
        var edits = Myers(left, right);
        if (edits is null) return null;

        var rows = Pair(left, right, edits);
        var keep = new bool[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Kind == GitDiffKind.Same) continue;
            for (var j = Math.Max(0, i - context); j <= Math.Min(rows.Count - 1, i + context); j++) keep[j] = true;
        }

        var result = new List<GitDiffRow>();
        var hidden = 0;
        for (var i = 0; i <= rows.Count; i++)
        {
            if (i < rows.Count && !keep[i]) { hidden++; continue; }
            if (hidden > 0)
            {
                var label = hidden == 1 ? "⋯ 1 riga uguale" : $"⋯ {hidden} righe uguali";
                result.Add(new(GitDiffKind.Gap, null, label, null, label));
                hidden = 0;
            }

            if (i < rows.Count) result.Add(rows[i] with { Left = Shorten(rows[i].Left), Right = Shorten(rows[i].Right) });
        }

        return result;
    }

    private static string Shorten(string line) =>
        line.Length <= MaxLineLength ? line : line[..MaxLineLength] + "…";

    private static string[] Lines(string text, bool json)
    {
        if (text.Length == 0) return [];
        // I JSON di RPG Maker hanno righe lunghissime: si confrontano in forma indentata.
        if (json && text.Split('\n').Any(line => line.Length > MaxLineLength))
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                text = JsonSerializer.Serialize(document.RootElement,
                    new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }
            catch (JsonException) { /* Non è JSON valido: si confronta il testo così com'è. */ }
        }

        var lines = text.Replace("\r\n", "\n").Split('\n');
        return lines.Length > 1 && lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    /// <summary>Sequenza di operazioni: ' ' uguale, '-' rimossa, '+' aggiunta.</summary>
    private static List<char>? Myers(string[] a, string[] b)
    {
        var start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        var end = 0;
        while (end < a.Length - start && end < b.Length - start && a[^(end + 1)] == b[^(end + 1)]) end++;
        var n = a.Length - start - end;
        var m = b.Length - start - end;

        var max = Math.Min(n + m, MaxDifferences);
        var v = new int[2 * max + 3];
        var offset = max + 1;
        var trace = new List<int[]>();
        var found = -1;
        for (var d = 0; d <= max && found < 0; d++)
        {
            // Solo la fascia usata al passo precedente: memoria proporzionale al quadrato delle differenze.
            var snapshot = new int[2 * d + 3];
            Array.Copy(v, offset - d - 1, snapshot, 0, Math.Min(snapshot.Length, v.Length - (offset - d - 1)));
            trace.Add(snapshot);
            for (var k = -d; k <= d; k += 2)
            {
                var x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])
                    ? v[offset + k + 1]
                    : v[offset + k - 1] + 1;
                var y = x - k;
                while (x < n && y < m && a[start + x] == b[start + y]) { x++; y++; }
                v[offset + k] = x;
                if (x >= n && y >= m) { found = d; break; }
            }
        }

        if (found < 0) return null;

        var middle = new List<char>(n + m);
        for (int d = found, x = n, y = m; d >= 0; d--)
        {
            var previous = trace[d];
            int At(int diagonal) => previous[diagonal + d + 1];
            var k = x - y;
            var down = k == -d || (k != d && At(k - 1) < At(k + 1));
            var previousK = down ? k + 1 : k - 1;
            var previousX = d == 0 ? 0 : At(previousK);
            var previousY = d == 0 ? 0 : previousX - previousK;
            while (x > previousX && y > previousY) { middle.Add(' '); x--; y--; }
            if (d > 0) middle.Add(down ? '+' : '-');
            x = previousX;
            y = previousY;
        }

        middle.Reverse();
        var result = new List<char>(start + middle.Count + end);
        result.AddRange(Enumerable.Repeat(' ', start));
        result.AddRange(middle);
        result.AddRange(Enumerable.Repeat(' ', end));
        return result;
    }

    private static List<GitDiffRow> Pair(string[] left, string[] right, List<char> edits)
    {
        var rows = new List<GitDiffRow>();
        var removed = new List<int>();
        var added = new List<int>();
        int l = 0, r = 0;

        void Flush()
        {
            for (var i = 0; i < Math.Max(removed.Count, added.Count); i++)
            {
                var hasLeft = i < removed.Count;
                var hasRight = i < added.Count;
                rows.Add(new(
                    hasLeft && hasRight ? GitDiffKind.Changed : hasLeft ? GitDiffKind.Removed : GitDiffKind.Added,
                    hasLeft ? removed[i] + 1 : null, hasLeft ? left[removed[i]] : string.Empty,
                    hasRight ? added[i] + 1 : null, hasRight ? right[added[i]] : string.Empty));
            }

            removed.Clear();
            added.Clear();
        }

        foreach (var edit in edits)
        {
            if (edit == '-') removed.Add(l++);
            else if (edit == '+') added.Add(r++);
            else
            {
                Flush();
                rows.Add(new(GitDiffKind.Same, l + 1, left[l], r + 1, right[r]));
                l++;
                r++;
            }
        }

        Flush();
        return rows;
    }
}
