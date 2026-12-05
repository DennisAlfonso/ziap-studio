using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Fusion.Skills;
using ZiapStudio.Core.Notetags;

namespace ZiapStudio.Services.Fusion.Skills;

public sealed record FusionSkillFieldEdit
{
    public string PropertyPath { get; init; } = string.Empty;
    public JsonNode? Value { get; init; }
    public string? Error { get; init; }

    public bool IsValid => Error is null;
}

/// <summary>
/// Traduce un valore del form nel ChangeSet di Skills.json. La nota viene patchata
/// in modo conservativo: tag e blocchi non toccati restano byte per byte.
/// </summary>
public sealed class FusionSkillFieldEditor
{
    private readonly NotetagParser _parser = new();
    private readonly NotetagPatchSerializer _patcher;

    public FusionSkillFieldEditor()
    {
        _patcher = new NotetagPatchSerializer(_parser);
    }

    public string Read(JsonObject record, FusionSkillEditorFieldDefinition field)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(field);
        return field.Target switch
        {
            FusionSkillFieldTarget.Property => Format(record[field.Name]),
            FusionSkillFieldTarget.Damage => Format((record["damage"] as JsonObject)?[field.Name]),
            FusionSkillFieldTarget.NoteTag when field.Kind == FusionSkillEditorKind.Toggle =>
                FindTag(Note(record), field.Name) is not null ? "true" : "false",
            FusionSkillFieldTarget.NoteTag => Unscale(ReadTag(Note(record), field.Name), field.Scale),
            _ => ReadAbs(Note(record), field.Name) ?? string.Empty,
        };
    }

    public FusionSkillFieldEdit Prepare(JsonObject record, FusionSkillEditorFieldDefinition field, string? input)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(field);
        var text = (input ?? string.Empty).Trim();
        if (field.Kind is FusionSkillEditorKind.Text or FusionSkillEditorKind.MultilineText &&
            field.Target == FusionSkillFieldTarget.Property)
        {
            // Nome e descrizione conservano gli spazi voluti dall'autore.
            text = input ?? string.Empty;
        }

        if (field.IsNote)
        {
            return PrepareNote(record, field, text);
        }

        if (!TryCreateValue(field, text, out var value, out var error))
        {
            return new FusionSkillFieldEdit { Error = error };
        }

        if (field.Target == FusionSkillFieldTarget.Property)
        {
            return new FusionSkillFieldEdit { PropertyPath = field.Name, Value = value };
        }

        if (record["damage"] is not JsonObject damage)
        {
            return new FusionSkillFieldEdit { Error = "Il record non contiene l'oggetto damage." };
        }

        var updated = (JsonObject)damage.DeepClone();
        updated[field.Name] = value;
        return new FusionSkillFieldEdit { PropertyPath = "damage", Value = updated };
    }

    public string SetAbsValue(string note, string key, string? value)
    {
        var block = _parser.Parse(note).BlockTags.FirstOrDefault(candidate =>
            candidate.Name.Equals("ABS", StringComparison.OrdinalIgnoreCase));
        var hasValue = !string.IsNullOrWhiteSpace(value);
        if (block is null)
        {
            return hasValue ? _patcher.SetBlockBody(note, "ABS", $"{key}:{value}") : note;
        }

        var newline = note.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = block.Body.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var trailingNewline = block.Body.EndsWith('\n');
        if (trailingNewline)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        var index = lines.FindIndex(line =>
        {
            var separator = line.IndexOf(':');
            return separator > 0 && line[..separator].Trim().Equals(key, StringComparison.OrdinalIgnoreCase);
        });
        if (index >= 0)
        {
            if (hasValue)
            {
                var separator = lines[index].IndexOf(':');
                lines[index] = $"{lines[index][..(separator + 1)]}{value}";
            }
            else
            {
                lines.RemoveAt(index);
            }
        }
        else if (hasValue)
        {
            lines.Add($"{key}:{value}");
        }
        else
        {
            return note;
        }

        var body = string.Join(newline, lines) + (trailingNewline ? newline : string.Empty);
        return NotetagPatchSerializer.Replace(note, block.BodySpan, body);
    }

    /// <summary>Notetag e chiavi ABS presenti nella nota ma non coperti dal catalogo.</summary>
    public IReadOnlyList<FusionSkillEditorFieldDefinition> UncataloguedFields(JsonObject record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var document = _parser.Parse(Note(record));
        var fields = new List<FusionSkillEditorFieldDefinition>();
        foreach (var tag in document.InlineTags
                     .Where(tag => !FusionSkillEditorCatalog.IsCatalogued(FusionSkillFieldTarget.NoteTag, tag.Name))
                     .DistinctBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase))
        {
            fields.Add(FusionSkillEditorCatalog.Uncatalogued(FusionSkillFieldTarget.NoteTag, tag.Name, tag.Value is null));
        }
        foreach (var key in AbsKeys(document)
                     .Where(key => !FusionSkillEditorCatalog.IsCatalogued(FusionSkillFieldTarget.AbsKey, key))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            fields.Add(FusionSkillEditorCatalog.Uncatalogued(FusionSkillFieldTarget.AbsKey, key, isFlag: false));
        }
        return fields;
    }

    /// <summary>Aggiunge un notetag o una chiave ABS scelti dall'autore.</summary>
    public FusionSkillFieldEdit PrepareAdd(JsonObject record, FusionSkillFieldTarget target, string? name, string? value)
    {
        ArgumentNullException.ThrowIfNull(record);
        var tagName = (name ?? string.Empty).Trim().Trim('<', '>').Trim();
        var tagValue = (value ?? string.Empty).Trim();
        if (tagName.Length == 0)
        {
            return new FusionSkillFieldEdit { Error = "Indica il nome del notetag." };
        }
        if (tagName.IndexOfAny(['<', '>', ':', '\r', '\n', '/']) >= 0 ||
            (target == FusionSkillFieldTarget.AbsKey && tagName.Any(char.IsWhiteSpace)))
        {
            return new FusionSkillFieldEdit { Error = "Il nome non può contenere <, >, :, / o andare a capo (né spazi per le chiavi ABS)." };
        }
        if (target == FusionSkillFieldTarget.AbsKey && tagValue.Length == 0)
        {
            return new FusionSkillFieldEdit { Error = "Una chiave ABS richiede un valore." };
        }

        var note = Note(record);
        var exists = target == FusionSkillFieldTarget.AbsKey
            ? ReadAbs(note, tagName) is not null
            : FindTag(note, tagName) is not null;
        if (exists)
        {
            return new FusionSkillFieldEdit { Error = $"{tagName} è già presente: modificalo dal suo campo." };
        }
        if (target == FusionSkillFieldTarget.NoteTag && tagValue.Length == 0)
        {
            // Senza valore diventa un flag (<Nome>).
            var flagged = _patcher.SetFlag(note, node => false, tagName, enabled: true);
            return new FusionSkillFieldEdit { PropertyPath = "note", Value = JsonValue.Create(flagged) };
        }

        var definition = FusionSkillEditorCatalog.Fields.FirstOrDefault(field =>
            field.Target == target && field.Name.Equals(tagName, StringComparison.OrdinalIgnoreCase)) ??
            FusionSkillEditorCatalog.Uncatalogued(target, tagName, isFlag: false);
        return PrepareNote(record, definition with { Kind = FusionSkillEditorKind.Text, Scale = 1 }, tagValue);
    }

    private FusionSkillFieldEdit PrepareNote(JsonObject record, FusionSkillEditorFieldDefinition field, string text)
    {
        if (field.Target == FusionSkillFieldTarget.NoteTag && field.Kind == FusionSkillEditorKind.Toggle)
        {
            if (!bool.TryParse(text, out var enabled))
            {
                return new FusionSkillFieldEdit { Error = "Valore booleano non valido." };
            }
            var flagged = _patcher.SetFlag(
                Note(record),
                node => node.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase),
                field.Name,
                enabled);
            return new FusionSkillFieldEdit { PropertyPath = "note", Value = JsonValue.Create(flagged) };
        }

        if (text.IndexOfAny(['<', '>', '\r', '\n']) >= 0)
        {
            return new FusionSkillFieldEdit { Error = "Il valore non può contenere <, > o andare a capo." };
        }

        string stored;
        if (text.Length == 0)
        {
            stored = string.Empty;
        }
        else if (field.Kind is FusionSkillEditorKind.Integer or FusionSkillEditorKind.Decimal)
        {
            if (!TryParseNumber(field, text, out var number, out var error))
            {
                return new FusionSkillFieldEdit { Error = error };
            }
            stored = FormatNumber(number * field.Scale);
        }
        else
        {
            stored = text;
        }

        var note = Note(record);
        var updated = field.Target == FusionSkillFieldTarget.NoteTag
            ? SetTag(note, field, stored)
            : SetAbsValue(note, field.Name, stored);
        return new FusionSkillFieldEdit { PropertyPath = "note", Value = JsonValue.Create(updated) };
    }

    private string SetTag(string note, FusionSkillEditorFieldDefinition field, string value)
    {
        bool Matches(InlineNotetagNode node) => node.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase);
        if (value.Length == 0)
        {
            return _patcher.RemoveInline(note, Matches);
        }

        var tags = _parser.Parse(note).InlineTags.ToArray();
        if (tags.Any(Matches))
        {
            return _patcher.SetInlineValue(note, Matches, field.Name, value);
        }

        // Un tag nuovo va accanto all'ultimo tag già presente dello stesso gruppo.
        var siblings = FusionSkillEditorCatalog.Fields
            .Where(candidate => candidate.Group == field.Group && candidate.Target == FusionSkillFieldTarget.NoteTag)
            .Select(candidate => candidate.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var anchor = tags.LastOrDefault(tag => siblings.Contains(tag.Name));
        if (anchor is null)
        {
            return _patcher.SetInlineValue(note, Matches, field.Name, value);
        }
        var newline = note.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return note.Insert(anchor.Span.End, $"{newline}<{field.Name}:{value}>");
    }

    private string ReadTag(string note, string tag) => FindTag(note, tag)?.Value?.Trim() ?? string.Empty;

    private InlineNotetagNode? FindTag(string note, string tag) => _parser.Parse(note).InlineTags
        .FirstOrDefault(node => node.Name.Equals(tag, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> AbsKeys(NotetagDocument document) => document.BlockTags
        .Where(block => block.Name.Equals("ABS", StringComparison.OrdinalIgnoreCase))
        .SelectMany(block => block.Body.Split('\n'))
        .Select(line => line.IndexOf(':') is var separator and > 0 ? line[..separator].Trim() : string.Empty)
        .Where(key => key.Length > 0);

    private string? ReadAbs(string note, string key)
    {
        foreach (var block in _parser.Parse(note).BlockTags.Where(block => block.Name.Equals("ABS", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var line in block.Body.Split('\n'))
            {
                var separator = line.IndexOf(':');
                if (separator > 0 && line[..separator].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    return line[(separator + 1)..].Trim();
                }
            }
        }
        return null;
    }

    private static bool TryCreateValue(
        FusionSkillEditorFieldDefinition field,
        string text,
        out JsonNode? value,
        out string? error)
    {
        value = null;
        error = null;
        switch (field.Kind)
        {
            case FusionSkillEditorKind.Toggle:
                if (!bool.TryParse(text, out var flag))
                {
                    error = "Valore booleano non valido.";
                    return false;
                }
                value = JsonValue.Create(flag);
                return true;
            case FusionSkillEditorKind.Integer:
            case FusionSkillEditorKind.Choice when field.IsNumericChoice:
                if (!TryParseNumber(field, text, out var number, out error))
                {
                    return false;
                }
                if (Math.Abs(number - Math.Round(number)) > 0.0001)
                {
                    error = $"{field.Label} deve essere un numero intero.";
                    return false;
                }
                value = JsonValue.Create((int)Math.Round(number));
                return true;
            case FusionSkillEditorKind.Decimal:
                if (!TryParseNumber(field, text, out var decimalValue, out error))
                {
                    return false;
                }
                value = JsonValue.Create(decimalValue);
                return true;
            default:
                value = JsonValue.Create(text);
                return true;
        }
    }

    private static bool TryParseNumber(
        FusionSkillEditorFieldDefinition field,
        string text,
        out double number,
        out string? error)
    {
        error = null;
        if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out number) ||
            double.IsNaN(number) || double.IsInfinity(number))
        {
            error = $"{field.Label} deve essere un numero.";
            return false;
        }
        if (field.Kind == FusionSkillEditorKind.Integer && Math.Abs(number - Math.Round(number)) > 0.0001)
        {
            error = $"{field.Label} deve essere un numero intero.";
            return false;
        }
        if (field.Minimum is { } minimum && number < minimum)
        {
            error = $"{field.Label} deve essere almeno {FormatNumber(minimum)}.";
            return false;
        }
        if (field.Maximum is { } maximum && number > maximum)
        {
            error = $"{field.Label} deve essere al massimo {FormatNumber(maximum)}.";
            return false;
        }
        return true;
    }

    private static string Note(JsonObject record) =>
        record["note"] is JsonValue value && value.TryGetValue<string>(out var note) ? note : string.Empty;

    private static string Format(JsonNode? node) => node switch
    {
        null => string.Empty,
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonValue value when value.GetValueKind() is JsonValueKind.True or JsonValueKind.False =>
            value.GetValue<bool>() ? "true" : "false",
        JsonValue value when value.TryGetValue<double>(out var number) => FormatNumber(number),
        _ => node.ToJsonString(),
    };

    private static string Unscale(string raw, double scale)
    {
        if (Math.Abs(scale - 1) < double.Epsilon || raw.Length == 0 ||
            !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return raw;
        }
        return FormatNumber(number / scale);
    }

    private static string FormatNumber(double number) =>
        number.ToString("0.####", CultureInfo.InvariantCulture);
}
