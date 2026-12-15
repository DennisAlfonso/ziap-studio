using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZiapStudio.Core.Fusion.Combat;

/// <summary>Classificazione documentale di un modello (dal FormulaBook) e distinzioni indipendenti.</summary>
public static class FormulaClassification
{
    public static readonly string[] Allowed = ["ATTIVA", "CANDIDATA", "SPERIMENTALE", "SOSTITUITA", "NON CLASSIFICATA"];
    public static readonly string[] Kinds = ["formula", "procedure", "code"];
}

public sealed record FormulaOrigin(string Type, string? Name);

public sealed record FormulaVariable(string Symbol, string Meaning, FormulaOrigin Origin, string Unit, string? Latex = null);

/// <summary>Un coefficiente di un modello: solo il nome (riferimento a un tag, tratto, campo o coefficiente M0). Il valore non è nel contratto.</summary>
public sealed record FormulaCoefficient(string Symbol, string Ref, string Label, string? Latex = null);

public sealed record FormulaConstant(string Symbol, string Value, string Unit, string Where, string Meaning, string? Latex = null);

public sealed record FormulaMathBlock(string Label, string Latex);

/// <summary>La presentazione opzionale non può invalidare il modello testuale, neppure se malformata.</summary>
public sealed class FormulaMathBlocksConverter : JsonConverter<IReadOnlyList<FormulaMathBlock>>
{
    public override IReadOnlyList<FormulaMathBlock> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > 16) return [];
        var result = new List<FormulaMathBlock>();
        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("latex", out var latex)
                || latex.ValueKind != JsonValueKind.String || latex.GetString() is not { Length: > 0 and <= 4096 } source
                || !item.TryGetProperty("label", out var label) || label.ValueKind != JsonValueKind.String
                || label.GetString() is not { Length: <= 200 } title) return [];
            result.Add(new(title, source));
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<FormulaMathBlock> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var block in value)
        {
            writer.WriteStartObject();
            writer.WriteString("label", block.Label);
            writer.WriteString("latex", block.Latex);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}

public sealed record FormulaLink(string With, string Note);

public sealed record FormulaConsumer(string Reference);

public sealed record FormulaSource(string Kind, string Ref);

/// <summary>Dove e con quale classificazione un modello si applica: la classificazione dipende dall'abilità o dallo stato che lo usa.</summary>
public sealed record FormulaUse
{
    public IReadOnlyList<int>? Skills { get; init; }
    public IReadOnlyList<int>? States { get; init; }
    public string? DamageModel { get; init; }
    public string Classification { get; init; } = string.Empty;
    public string Balance { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
}

/// <summary>
/// Un modello di combattimento descritto dal contratto: formula leggibile, spiegazione, variabili, nomi dei coefficienti,
/// ordine, condizioni, interazioni e riferimenti. È solo descrizione: nessuna espressione viene valutata o eseguita.
/// </summary>
public sealed record CombatFormulaModel
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    /// <summary>formula (matematica), procedure (regola procedurale), code (comportamento nel codice).</summary>
    public string Kind { get; init; } = string.Empty;
    /// <summary>Stato di implementazione runtime: indipendente da classificazione e bilanciamento.</summary>
    public string Runtime { get; init; } = string.Empty;
    public string Expression { get; init; } = string.Empty;
    /// <summary>Contratto 1.4.0: sola tipografia descrittiva; expression resta il fallback. Mai valutato.</summary>
    [JsonConverter(typeof(FormulaMathBlocksConverter))]
    public IReadOnlyList<FormulaMathBlock>? MathBlocks { get; init; } = [];
    public string Explanation { get; init; } = string.Empty;
    /// <summary>nominale (prima di mitigazioni, protezioni e regole runtime) o effettivo.</summary>
    public string ValueKind { get; init; } = string.Empty;
    public IReadOnlyList<FormulaVariable> Variables { get; init; } = [];
    public IReadOnlyList<FormulaCoefficient> Coefficients { get; init; } = [];
    public IReadOnlyList<string> Order { get; init; } = [];
    public IReadOnlyList<string> Conditions { get; init; } = [];
    public IReadOnlyList<string> Exceptions { get; init; } = [];
    public IReadOnlyList<FormulaLink> Interactions { get; init; } = [];
    public IReadOnlyList<FormulaConsumer> Consumers { get; init; } = [];
    public IReadOnlyList<FormulaSource> Sources { get; init; } = [];
    /// <summary>Valori fissati nel runtime (non sono coefficienti del database e non si modificano da Studio).</summary>
    public IReadOnlyList<FormulaConstant> Constants { get; init; } = [];
    public IReadOnlyList<FormulaUse> Uses { get; init; } = [];
    public IReadOnlyList<string> Candidates { get; init; } = [];
}

public sealed record CombatFormulaUnavailable(string Id, string Reason);

/// <summary>Il catalogo letto dal contratto. Una definizione assente o non valida si dichiara non disponibile: Studio non ne inventa una.</summary>
public sealed record CombatFormulaCatalog
{
    public static readonly CombatFormulaCatalog Absent = new()
    {
        Status = "Absent",
        Message = "Il contratto non contiene le formule (serve la versione 1.3.0): le sezioni «Formule e meccaniche» non sono disponibili.",
    };

    public string Status { get; init; } = "Absent";
    public string Message { get; init; } = string.Empty;
    public IReadOnlyList<CombatFormulaModel> Models { get; init; } = [];
    public IReadOnlyList<CombatFormulaUnavailable> Unavailable { get; init; } = [];

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Lettura tollerante: un modello non valido non compromette gli altri né l'editing.</summary>
    public static CombatFormulaCatalog Parse(JsonElement? formulas)
    {
        if (formulas is not { ValueKind: JsonValueKind.Array } array) return Absent;
        var models = new List<CombatFormulaModel>();
        var unavailable = new List<CombatFormulaUnavailable>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            index++;
            var id = element.ValueKind == JsonValueKind.Object && element.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.String
                ? idElement.GetString() ?? string.Empty : string.Empty;
            try
            {
                var model = element.Deserialize<CombatFormulaModel>(Options);
                var problem = Validate(model);
                if (problem is not null) unavailable.Add(new(id.Length > 0 ? id : $"#{index}", $"formula non disponibile: {problem}"));
                else if (!seen.Add(model!.Id)) unavailable.Add(new(model.Id, "formula non disponibile: identificativo duplicato"));
                else models.Add(model);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                unavailable.Add(new(id.Length > 0 ? id : $"#{index}", "formula non disponibile: definizione non valida"));
            }
        }
        return new()
        {
            Status = models.Count == 0 ? "Invalid" : "Available",
            Message = unavailable.Count == 0 ? $"{models.Count} modelli" : $"{models.Count} modelli, {unavailable.Count} non disponibili",
            Models = models,
            Unavailable = unavailable,
        };
    }

    private static string? Validate(CombatFormulaModel? model)
    {
        if (model is null || model.Id.Length == 0 || model.Name.Length == 0) return "manca l'identificativo o il nome";
        if (model.Expression.Length == 0 || model.Explanation.Length == 0) return "manca l'espressione o la spiegazione";
        if (!FormulaClassification.Kinds.Contains(model.Kind)) return $"tipo «{model.Kind}» sconosciuto";
        if (model.Uses is null || model.Variables is null || model.Coefficients is null) return "elenchi mancanti";
        if (model.Uses.Any(use => !FormulaClassification.Allowed.Contains(use.Classification))) return "classificazione sconosciuta";
        return null;
    }
}

/// <summary>Un coefficiente di un modello, risolto sui valori correnti della sessione di editing.</summary>
public sealed record CombatCoefficientValue
{
    public required string Symbol { get; init; }
    public required string Label { get; init; }
    /// <summary>Il campo che porta il valore (disco, memoria, V1.0, collegamento di modifica); null se nel contesto non è presente.</summary>
    public CombatField? Field { get; init; }
}

/// <summary>Un modello applicato a un'abilità o a uno stato, con classificazione e coefficienti del contesto.</summary>
public sealed record CombatFormulaApplication
{
    public required string ModelId { get; init; }
    public string Classification { get; init; } = string.Empty;
    public string Balance { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public IReadOnlyList<CombatCoefficientValue> Coefficients { get; init; } = [];
}
