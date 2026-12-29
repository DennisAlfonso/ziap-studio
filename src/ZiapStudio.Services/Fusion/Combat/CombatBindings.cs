using System.Text.Json.Nodes;
using ZiapStudio.Core.Fusion.Combat;

namespace ZiapStudio.Services.Fusion.Combat;

/// <summary>
/// Costruisce i collegamenti di modifica dei campi: tipo di controllo, conversione fra valore mostrato e memorizzato,
/// intervalli ammessi. Le unità vengono dal contratto; ciò che il contratto non dichiara con certezza non si modifica.
/// </summary>
internal sealed class CombatBindings(CombatContract? contract, IReadOnlyList<string> elements, IReadOnlyList<(int Id, string Name)> states,
    Func<string, int, CombatRecord?> disk, Func<string, int, CombatRecord?> baseline)
{
    private static readonly string[] Stats = ["ATK", "MHP", "MSH", "DEF", "MAT"];
    /// <summary>L'elemento 0 di RPG Maker non ha nome: è un colpo senza elemento.</summary>
    internal const string NoElement = "Nessun elemento";

    private sealed record Shape(string Control, decimal Factor, string Unit, decimal? Min, decimal? Max, decimal Step, IReadOnlyList<CombatOption>? Options = null);

    private Shape? Describe(string unit, double? scale, string raw)
    {
        var divisor = scale is > 0 ? (decimal)scale.Value : 1m;
        var list = raw.Contains(',');
        return unit switch
        {
            "multiplier" or "ratio" or "rate" => new(list ? "numbers" : "percent", 100m / divisor, "%", 0, 100000, 1),
            "percent" => new("percent", 1m / divisor, "%", 0, 1000, 1),
            "seconds" => new("seconds", 1m / divisor, "s", 0, 3600, 0.5m),
            "milliseconds" => new("integer", 1m / divisor, "ms", 0, 600000, 10),
            "frames" => new("integer", 1m / divisor, "fotogrammi", 0, 100000, 1),
            "tiles" => list ? new("numbers", 1m / divisor, "caselle", 0, 100, 0.5m) : new("number", 1m / divisor, "caselle", 0, 100, 0.5m),
            "degrees" => new("number", 1m / divisor, "°", 0, 360, 5),
            "pixels" => new("integer", 1m / divisor, "px", 0, 10000, 1),
            "count" => new("integer", 1m / divisor, string.Empty, 0, 1000, 1),
            "flat" => new("number", 1m / divisor, string.Empty, -1000000, 1000000, 1),
            "hexCharge" => new("number", 1m / divisor, divisor == 1 ? "cariche Hex" : "cariche Hex", 0, 100, 1),
            "slot" => new("integer", 1, string.Empty, 1, 20, 1),
            "Cristalli" => new("integer", 1m / divisor, string.Empty, 0, 9999, 1),
            "number" => new("number", 1m / divisor, string.Empty, -1000000, 1000000, 1),
            "stat" => new("select", 1, string.Empty, null, null, 1, StatOptions(raw)),
            "elementId" => new("select", 1, string.Empty, null, null, 1, ElementOptions()),
            "stateIds" => new("stateIds", 1, string.Empty, null, null, 1, states.Select(state => new CombatOption(state.Id.ToString(), $"{state.Name} ({state.Id})")).ToArray()),
            _ => null,
        };
    }

    private static IReadOnlyList<CombatOption> StatOptions(string current)
    {
        var options = Stats.Select(stat => new CombatOption(stat, CombatDamageFormulas.StatName(stat))).ToList();
        if (current.Length > 0 && !Stats.Contains(current, StringComparer.OrdinalIgnoreCase)) options.Add(new(current, current));
        return options;
    }

    public IReadOnlyList<CombatOption> ElementChoices() => ElementOptions();

    private IReadOnlyList<CombatOption> ElementOptions() => elements.Select((name, index) => new CombatOption(index.ToString(), index == 0 && name.Length == 0 ? NoElement : name))
        .Where(option => option.Label.Length > 0).ToArray();

    private CombatEditBinding Make(string file, int id, string kind, string name, Shape shape, string raw, string original, string? baselineRaw = null, string reason = "") => new()
    {
        File = file,
        RecordId = id,
        Kind = kind,
        Name = name,
        Control = shape.Control,
        Stored = raw,
        Value = CombatEditBinding.ToDisplay(raw, shape.Factor, shape.Control),
        Original = CombatEditBinding.ToDisplay(original, shape.Factor, shape.Control),
        Modified = !string.Equals(raw.Trim(), original.Trim(), StringComparison.Ordinal),
        Baseline = baselineRaw is null ? string.Empty : CombatEditBinding.ToDisplay(baselineRaw, shape.Factor, shape.Control),
        Deviates = baselineRaw is not null && !SameValue(raw, baselineRaw),
        Unit = shape.Unit,
        Min = shape.Min,
        Max = shape.Max,
        Step = shape.Step,
        Factor = shape.Factor,
        Options = shape.Options ?? [],
        ReadOnlyReason = reason,
    };

    /// <summary>Un tag di nota, se il contratto lo dichiara modificabile e di tipo dato.</summary>
    public CombatEditBinding? Tag(string file, CombatRecord record, string name)
    {
        var tag = contract?.FindTag(name);
        if (name == "tpu_cost") return null;   // regola approvata: una carica per ogni Hex
        if (tag is null || tag.NextPhase != CombatNextPhase.Editable || tag.Provenance != CombatProvenance.Data) return null;
        if (!tag.On.Contains(file == "Skills" ? "skill" : "state")) return null;
        if (record.Tag(name) is not { } raw || Describe(tag.Unit, tag.Scale, raw) is not { } shape) return null;
        var original = disk(file, record.Id)?.Tag(name) ?? raw;
        return Make(file, record.Id, "tag", name, shape, raw, original, baseline(file, record.Id)?.Tag(name));
    }

    public CombatEditBinding? Abs(CombatRecord skill, string key)
    {
        var declared = contract?.AbsKeys.FirstOrDefault(entry => entry.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (declared is null || !skill.Abs.TryGetValue(key, out var raw)) return null;
        var shape = declared.Unit switch
        {
            "seconds" => new Shape("seconds", 1, "s", 0, 3600, 0.5m),
            "tiles" => new Shape("number", 1, "caselle", 0, 100, 0.5m),
            "frames" => new Shape("integer", 1, "fotogrammi", 0, 100000, 1),
            "milliseconds" => new Shape("integer", 1, "ms", 0, 600000, 10),
            "number" => new Shape("number", 1, string.Empty, -1000000, 1000000, 1),
            _ => Describe(declared.Unit, null, raw),
        };
        if (shape is null || shape.Control is "select" or "stateIds") return null;
        // Le chiavi con valore 0/1 che il motore legge come interruttori restano in sola lettura: non sono quantità da bilanciare.
        if (key is "noContact" or "homingProjectile" or "friendlyEffect" or "opponentsEffect" or "direction") return null;
        var original = disk("Skills", skill.Id)?.Abs.GetValueOrDefault(key) ?? raw;
        return Make("Skills", skill.Id, "abs", key, shape, raw, original, baseline("Skills", skill.Id)?.Abs.GetValueOrDefault(key));
    }

    /// <summary>Un campo numerico o enumerato del record (costo PT, durata dello stato, tipo di colpo, elemento…).</summary>
    public CombatEditBinding? Prop(string file, CombatRecord record, string path, string control, string unit, decimal? min, decimal? max,
        IReadOnlyList<CombatOption>? options = null)
    {
        var node = Read(record.Row, path);
        var raw = node is null ? string.Empty : node.ToString();
        if (raw.Length == 0) return null;
        var original = Read(disk(file, record.Id)?.Row, path)?.ToString() ?? raw;
        var shape = new Shape(control, 1, unit, min, max, 1, options);
        return Make(file, record.Id, "prop", path, shape, raw, original, baseline(file, record.Id) is { } approved ? Read(approved.Row, path)?.ToString() : null);
    }

    /// <summary>
    /// Un tratto numerico di uno stato, identificato da codice, dataId e posizione nel record. 21, 23 e 24 sono moltiplicatori (×);
    /// 22 è un bonus additivo in punti percentuali (0,1 = +10 punti). Gli altri codici non si modificano.
    /// </summary>
    public CombatEditBinding? Trait(CombatRecord state, int index, int code, int dataId)
    {
        if (code is not (21 or 22 or 23 or 24)) return null;
        if ((state.Row["traits"] as JsonArray)?[index] is not JsonObject row) return null;
        var raw = row["value"]?.ToString();
        if (raw is null) return null;
        var original = (disk("States", state.Id)?.Row["traits"] as JsonArray)?.ElementAtOrDefault(index) is JsonObject before
            && before["code"]?.ToString() == code.ToString() && before["dataId"]?.ToString() == dataId.ToString()
            ? before["value"]?.ToString() ?? raw : raw;
        var shape = code == 22 ? new Shape("number", 100, "punti %", -100, 100, 1) : new Shape("number", 1, "×", 0, 10, 0.05m);
        var approvedTrait = (baseline("States", state.Id)?.Row["traits"] as JsonArray)?.ElementAtOrDefault(index) as JsonObject;
        var approvedValue = approvedTrait is not null && approvedTrait["code"]?.ToString() == code.ToString() && approvedTrait["dataId"]?.ToString() == dataId.ToString()
            ? approvedTrait["value"]?.ToString() : null;
        return Make("States", state.Id, "trait", $"{code}/{dataId}#{index}", shape, raw, original, approvedValue);
    }

    public CombatEditBinding? M0(CombatRecord skill, M0Formula formula)
    {
        var raw = ((decimal)formula.Coefficient).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        var diskFormula = CombatRecord.Text(disk("Skills", skill.Id)?.Row["damage"] as JsonObject, "formula");
        var original = CombatDamageFormulas.RecognizeM0(diskFormula) is { } before
            ? ((decimal)before.Coefficient).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : raw;
        var approvedFormula = baseline("Skills", skill.Id) is { } approvedSkill ? CombatDamageFormulas.RecognizeM0(CombatRecord.Text(approvedSkill.Row["damage"] as JsonObject, "formula")) : null;
        return Make("Skills", skill.Id, "m0", "coefficient", new Shape("percent", 100, "%", 0, 100000, 1), raw, original,
            approvedFormula is null ? null : ((decimal)approvedFormula.Coefficient).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture));
    }

    private static bool SameValue(string a, string b) =>
        decimal.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
        && decimal.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
            ? x == y : string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static JsonNode? Read(JsonObject? row, string path)
    {
        JsonNode? node = row;
        foreach (var part in path.Split('.'))
        {
            node = (node as JsonObject)?[part];
            if (node is null) return null;
        }
        return node;
    }
}
