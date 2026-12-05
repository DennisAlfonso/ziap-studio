using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Fusion.Bosses;

/// <summary>
/// Letture tolleranti di un albero JSON modificato in memoria. Un numero letto dal file e uno
/// scritto dall'editor hanno tipi diversi (testo JSON contro int/double): qui si trattano allo
/// stesso modo.
/// </summary>
public static class FusionBossJson
{
    public static bool TryNumber(JsonNode? node, out double number)
    {
        number = 0;
        if (node is not JsonValue value)
        {
            return false;
        }
        if (value.TryGetValue<int>(out var integer))
        {
            number = integer;
            return true;
        }
        if (value.TryGetValue<long>(out var wide))
        {
            number = wide;
            return true;
        }
        if (value.TryGetValue<double>(out var real))
        {
            number = real;
            return true;
        }
        if (value.TryGetValue<decimal>(out var exact))
        {
            number = (double)exact;
            return true;
        }
        return false;
    }

    public static double? AsNumber(JsonNode? node) => TryNumber(node, out var number) ? number : null;

    public static bool IsInteger(double number) => Math.Abs(number - Math.Round(number)) < 1e-9;

    public static string? AsString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public static bool? AsBool(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    /// <summary>Un intero JSON, senza il rumore di una virgola mobile.</summary>
    public static JsonNode Integer(long value) => JsonValue.Create(value);

    /// <summary>Una frazione arrotondata a quattro decimali, così 0,95 non diventa 0,9500000000000001.</summary>
    public static JsonNode Fraction(double value) => JsonValue.Create(Math.Round(value, 4));
}
