using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Notetags;

namespace ZiapStudio.Services.Fusion.Combat;

/// <summary>Una riga di un database RPG Maker con la nota letta dal parser comune di Studio.</summary>
internal sealed partial class CombatRecord
{
    private readonly Dictionary<string, string> _tags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _abs = new(StringComparer.OrdinalIgnoreCase);

    public CombatRecord(JsonObject row, NotetagParser parser)
    {
        Row = row;
        Id = Int(row, "id");
        Name = Text(row, "name");
        Note = Text(row, "note");
        var document = parser.Parse(Note);
        foreach (var tag in document.InlineTags)
        {
            // Come il motore, a tag ripetuto vale l'ultimo.
            _tags[tag.Name] = tag.Value ?? "1";
        }
        var outside = Note;
        foreach (var node in document.Nodes.Where(node => node is not RawTextNotetagNode).OrderByDescending(node => node.Span.Start))
        {
            outside = outside.Remove(node.Span.Start, node.Span.Length);
        }
        HasUnparsedTag = UnparsedTag().IsMatch(outside);
        var block = document.BlockTags.FirstOrDefault(candidate => candidate.Name.Equals("ABS", StringComparison.OrdinalIgnoreCase));
        foreach (var line in block?.Body.Split('\n') ?? [])
        {
            var separator = line.IndexOf(':');
            if (separator > 0) _abs[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }
    }

    public JsonObject Row { get; }
    public int Id { get; }
    public string Name { get; }
    public string Note { get; }
    public bool HasUnparsedTag { get; }
    public IReadOnlyDictionary<string, string> Tags => _tags;
    public IReadOnlyDictionary<string, string> Abs => _abs;

    public string? Tag(string name) => _tags.GetValueOrDefault(name);

    public IReadOnlyList<int> TagIds(string name) => Numbers().Matches(Tag(name) ?? string.Empty)
        .Select(match => int.Parse(match.Value)).Where(id => id > 0).ToArray();

    public IReadOnlyList<(int Code, int DataId, double Value)> Entries(string property) => (Row[property] as JsonArray ?? [])
        .OfType<JsonObject>()
        .Select(entry => (Int(entry, "code"), Int(entry, "dataId"), Double(entry, property == "effects" ? "value1" : "value")))
        .ToArray();

    public static int Int(JsonObject? row, string key) => (int)Double(row, key);

    public static double Double(JsonObject? row, string key) =>
        row?[key] is JsonValue value && value.GetValueKind() == JsonValueKind.Number ? double.Parse(value.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture) : 0;

    public static string Text(JsonObject? row, string key) =>
        row?[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : string.Empty;

    [GeneratedRegex(@"<[A-Za-z]")]
    private static partial Regex UnparsedTag();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Numbers();
}
