using System.Text.RegularExpressions;

namespace ZiapStudio.Core.Fusion.Combat;

/// <summary>
/// Cambia il valore di un tag o di una chiave &lt;ABS&gt; in una nota RPG Maker lasciando intatto tutto il resto:
/// altre righe, tag sconosciuti, a capo, rientri. Lavora solo su righe che contengono soltanto il tag, come il motore.
/// </summary>
public static class NoteEditor
{
    public static string? SetTag(string note, string name, string value)
    {
        var lines = note.Split('\n');
        var pattern = new Regex(@"^(?<lead>\s*)<" + Regex.Escape(name) + @"(?<gap>\s*:\s*)(?<old>[^>]*?)(?<trail>\s*)>(?<end>\s*\r?)$");
        var index = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!InsideAbs(lines, i) && pattern.IsMatch(lines[i])) index = i;   // a tag ripetuto vale l'ultimo, come nel motore
        }
        if (index < 0) return null;
        var match = pattern.Match(lines[index]);
        lines[index] = match.Groups["lead"].Value + "<" + name + match.Groups["gap"].Value + value + match.Groups["trail"].Value + ">" + match.Groups["end"].Value;
        return string.Join('\n', lines);
    }

    public static string? SetAbs(string note, string key, string value)
    {
        var lines = note.Split('\n');
        var start = Array.FindIndex(lines, line => line.Trim().Equals("<ABS>", StringComparison.OrdinalIgnoreCase));
        if (start < 0) return null;
        var pattern = new Regex(@"^(?<lead>\s*)" + Regex.Escape(key) + @"(?<gap>\s*:\s*)(?<old>[^\r]*?)(?<end>\s*\r?)$");
        for (var i = start + 1; i < lines.Length && !lines[i].Trim().Equals("</ABS>", StringComparison.OrdinalIgnoreCase); i++)
        {
            var match = pattern.Match(lines[i]);
            if (!match.Success) continue;
            lines[i] = match.Groups["lead"].Value + key + match.Groups["gap"].Value + value + match.Groups["end"].Value;
            return string.Join('\n', lines);
        }
        return null;
    }

    private static bool InsideAbs(string[] lines, int index)
    {
        var open = false;
        for (var i = 0; i < index; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Equals("<ABS>", StringComparison.OrdinalIgnoreCase)) open = true;
            else if (trimmed.Equals("</ABS>", StringComparison.OrdinalIgnoreCase)) open = false;
        }
        return open;
    }
}
