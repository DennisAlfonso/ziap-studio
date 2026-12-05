using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;

namespace ZiapStudio.Services.Fusion.Bosses;

/// <summary>
/// Confronta Enemies.json com'era con la copia modificata e produce l'elenco delle differenze
/// nella forma che <see cref="JsonTextPatchSerializer"/> sa applicare al testo del file.
/// </summary>
public static class FusionBossEnemyChanges
{
    /// <summary>
    /// Un record per volta e una proprietà per volta; per <c>params</c> si scende al singolo
    /// numero, così salvare l'attacco non riscrive anche la vita.
    /// </summary>
    public static IReadOnlyList<DocumentChange> Build(JsonNode original, JsonNode working)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(working);
        if (original is not JsonArray before || working is not JsonArray after)
        {
            throw new InvalidOperationException("Enemies.json deve contenere un elenco di nemici.");
        }
        if (before.Count != after.Count)
        {
            throw new InvalidOperationException(
                "Aggiungere o togliere nemici da Enemies.json non è supportato da questo editor.");
        }

        var changes = new List<DocumentChange>();
        for (var index = 0; index < after.Count; index++)
        {
            if (JsonNode.DeepEquals(before[index], after[index]))
            {
                continue;
            }
            if (before[index] is not JsonObject oldRecord || after[index] is not JsonObject newRecord)
            {
                throw new InvalidOperationException(
                    $"Il nemico #{index} è cambiato in modo non supportato da questo editor.");
            }
            AddRecordChanges(changes, index, oldRecord, newRecord);
        }
        return changes;
    }

    private static void AddRecordChanges(
        List<DocumentChange> changes,
        int index,
        JsonObject oldRecord,
        JsonObject newRecord)
    {
        var target = $"rpgmaker://database/enemies/{index}";
        if (oldRecord.Select(pair => pair.Key).Order(StringComparer.Ordinal)
            .SequenceEqual(newRecord.Select(pair => pair.Key).Order(StringComparer.Ordinal)) == false)
        {
            throw new InvalidOperationException(
                $"Il nemico #{index} ha proprietà aggiunte o rimosse: questo editor modifica solo i valori esistenti.");
        }
        foreach (var (name, newValue) in newRecord)
        {
            var oldValue = oldRecord[name];
            if (JsonNode.DeepEquals(oldValue, newValue))
            {
                continue;
            }
            if (oldValue is JsonArray oldArray &&
                newValue is JsonArray newArray &&
                oldArray.Count == newArray.Count &&
                oldArray.All(IsScalar) &&
                newArray.All(IsScalar))
            {
                for (var position = 0; position < newArray.Count; position++)
                {
                    if (!JsonNode.DeepEquals(oldArray[position], newArray[position]))
                    {
                        changes.Add(Change(target, $"{name}[{position}]", oldArray[position], newArray[position]));
                    }
                }
                continue;
            }
            changes.Add(Change(target, name, oldValue, newValue));
        }
    }

    private static bool IsScalar(JsonNode? node) => node is null or JsonValue;

    private static DocumentChange Change(string target, string path, JsonNode? oldValue, JsonNode? newValue) => new()
    {
        Target = target,
        PropertyPath = path,
        OldValue = oldValue?.DeepClone(),
        NewValue = newValue?.DeepClone(),
    };
}
