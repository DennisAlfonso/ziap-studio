using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZiapStudio.Services.Fusion.Enemies;

/// <summary>
/// Aggiunge eventi in coda a una mappa di RPG Maker senza riscrivere il file: il testo esistente
/// resta byte per byte com'è e i nuovi eventi vengono inseriti dopo l'ultimo, nello stesso stile
/// (un evento per riga). Qualunque altra differenza tra la mappa originale e quella modificata
/// viene rifiutata: questo strumento non modifica né toglie eventi esistenti.
/// </summary>
public static class RpgMakerMapEventAppender
{
    private static readonly JsonSerializerOptions EventOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    /// <summary>Gli eventi aggiunti in coda; lancia se la mappa è cambiata in altro modo.</summary>
    public static IReadOnlyList<JsonObject> AppendedEvents(JsonNode original, JsonNode working)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(working);
        if (original is not JsonObject before || working is not JsonObject after ||
            before["events"] is not JsonArray oldEvents || after["events"] is not JsonArray newEvents)
        {
            throw new InvalidOperationException("La mappa dei prefab non ha l'elenco degli eventi.");
        }
        foreach (var (name, value) in after)
        {
            if (name != "events" && !JsonNode.DeepEquals(value, before[name]))
            {
                throw new InvalidOperationException(
                    $"La proprietà «{name}» della mappa dei prefab è cambiata: Studio può solo aggiungere eventi.");
            }
        }
        if (before.Count != after.Count || newEvents.Count < oldEvents.Count)
        {
            throw new InvalidOperationException("La mappa dei prefab è cambiata in un modo che Studio non sa salvare.");
        }
        for (var index = 0; index < oldEvents.Count; index++)
        {
            if (!JsonNode.DeepEquals(oldEvents[index], newEvents[index]))
            {
                throw new InvalidOperationException(
                    $"L'evento {index} della mappa dei prefab è stato modificato: Studio può solo aggiungere eventi.");
            }
        }
        var appended = new List<JsonObject>();
        for (var index = oldEvents.Count; index < newEvents.Count; index++)
        {
            if (newEvents[index] is not JsonObject mapEvent ||
                mapEvent["id"] is not JsonValue idValue ||
                !idValue.TryGetValue<int>(out var id) ||
                id != index)
            {
                throw new InvalidOperationException(
                    $"Il nuovo evento in posizione {index} deve avere id {index}: in RPG Maker l'ID coincide con la posizione.");
            }
            appended.Add(mapEvent);
        }
        return appended;
    }

    public static byte[] Apply(byte[] sourceBytes, JsonNode original, JsonNode working)
    {
        ArgumentNullException.ThrowIfNull(sourceBytes);
        var appended = AppendedEvents(original, working);
        if (appended.Count == 0)
        {
            return sourceBytes;
        }

        var (insertAt, hasElements) = LocateEndOfEvents(sourceBytes);
        var newline = sourceBytes.AsSpan().IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n";
        var builder = new StringBuilder();
        for (var index = 0; index < appended.Count; index++)
        {
            if (hasElements || index > 0)
            {
                builder.Append(',');
            }
            builder.Append(newline).Append(appended[index].ToJsonString(EventOptions));
        }
        var insertion = Encoding.UTF8.GetBytes(builder.ToString());
        var result = new byte[sourceBytes.Length + insertion.Length];
        sourceBytes.AsSpan(0, insertAt).CopyTo(result);
        insertion.CopyTo(result.AsSpan(insertAt));
        sourceBytes.AsSpan(insertAt).CopyTo(result.AsSpan(insertAt + insertion.Length));
        return result;
    }

    /// <summary>La posizione subito dopo l'ultimo elemento di <c>events</c> (o dopo «[» se è vuoto).</summary>
    private static (int Offset, bool HasElements) LocateEndOfEvents(byte[] sourceBytes)
    {
        // Il BOM, se c'è, non fa parte del JSON ma conta nelle posizioni del file.
        var offset = sourceBytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        var reader = new Utf8JsonReader(sourceBytes.AsSpan(offset));
        while (reader.Read())
        {
            if (reader.CurrentDepth != 1 ||
                reader.TokenType != JsonTokenType.PropertyName ||
                !reader.ValueTextEquals("events"u8))
            {
                continue;
            }
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
            {
                break;
            }
            var end = checked((int)reader.BytesConsumed);
            var hasElements = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray && reader.CurrentDepth == 1)
                {
                    return (offset + end, hasElements);
                }
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    reader.Skip();
                }
                end = checked((int)reader.BytesConsumed);
                hasElements = true;
            }
            break;
        }
        throw new JsonException("Impossibile individuare l'elenco degli eventi nella mappa dei prefab.");
    }
}
