using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZiapStudio.Services.Git;

/// <summary>
/// Unione a tre vie dei due file che RPG Maker riscrive a ogni salvataggio dell'editor
/// (data/System.json e data/MapInfos.json). Distingue i dati veri dal rumore dell'editor
/// (versionId, editMapId, scrollX, scrollY, expanded): il rumore non genera mai conflitti,
/// i dati veri sì solo se entrambi hanno cambiato la stessa cosa in modo diverso.
/// Se il file non si riscrive identico al byte, non si fida e lascia il conflitto all'utente.
/// </summary>
internal static class GitJsonMerger
{
    private static readonly HashSet<string> EditorNoise = new(StringComparer.Ordinal)
    {
        "versionId", "editMapId", "scrollX", "scrollY", "expanded",
    };

    private static readonly JsonSerializerOptions Compact = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static bool CanHandle(string path) => Format(path) is not null;

    /// <summary>Restituisce il testo unito oppure null se serve una decisione umana.</summary>
    public static string? TryMerge(string path, string? baseText, string oursText, string theirsText)
    {
        var format = Format(path);
        if (format is null)
        {
            return null;
        }

        try
        {
            var baseline = Parse(baseText ?? "null");
            var ours = Parse(oursText);
            var theirs = Parse(theirsText);

            // Guardia sul formato: se riscrivere il file così com'è lo cambierebbe, meglio non toccarlo.
            if (Write(ours, format) != oursText || Write(theirs, format) != theirsText ||
                (baseText is not null && Write(baseline, format) != baseText))
            {
                return null;
            }

            return Merge(baseline, ours, theirs, noise: false, out var merged) ? Write(merged, format) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Format(string path) => path.Replace('\\', '/').ToLowerInvariant() switch
    {
        "data/system.json" => "compact",
        "data/mapinfos.json" => "mapinfos",
        _ => null,
    };

    private static JsonNode? Parse(string text) => JsonNode.Parse(text);

    private static string Write(JsonNode? node, string format)
    {
        if (format == "mapinfos" && node is JsonArray array)
        {
            // RPG Maker scrive una voce per riga, senza newline finale.
            var lines = array.Select(item => item is null ? "null" : item.ToJsonString(Compact));
            return "[\n" + string.Join(",\n", lines) + "\n]";
        }

        return node is null ? "null" : node.ToJsonString(Compact);
    }

    private static bool Merge(JsonNode? baseline, JsonNode? ours, JsonNode? theirs, bool noise, out JsonNode? result)
    {
        if (JsonNode.DeepEquals(ours, theirs) || JsonNode.DeepEquals(baseline, theirs))
        {
            result = Clone(ours);
            return true;
        }

        if (JsonNode.DeepEquals(baseline, ours))
        {
            result = Clone(theirs);
            return true;
        }

        if (noise)
        {
            result = Clone(ours); // stato dell'editor: vale il tuo, nessun conflitto
            return true;
        }

        if (ours is JsonObject o && theirs is JsonObject t && (baseline is null or JsonObject))
        {
            return MergeObjects(baseline as JsonObject, o, t, out result);
        }

        if (ours is JsonArray oa && theirs is JsonArray ta && (baseline is null or JsonArray))
        {
            return MergeArrays(baseline as JsonArray, oa, ta, out result);
        }

        result = null;
        return false;
    }

    private static bool MergeObjects(JsonObject? baseline, JsonObject ours, JsonObject theirs, out JsonNode? result)
    {
        var merged = new JsonObject();
        var keys = ours.Select(p => p.Key).Concat(theirs.Select(p => p.Key)).Distinct();
        foreach (var key in keys)
        {
            var inBase = TryGet(baseline, key, out var b);
            var inOurs = TryGet(ours, key, out var o);
            var inTheirs = TryGet(theirs, key, out var t);

            if (inOurs && inTheirs)
            {
                if (!Merge(inBase ? b : null, o, t, EditorNoise.Contains(key), out var value))
                {
                    result = null;
                    return false;
                }

                merged[key] = value;
                continue;
            }

            // Presente in una sola versione: aggiunta oppure cancellazione.
            var survivor = inOurs ? o : t;
            if (!inBase)
            {
                merged[key] = Clone(survivor); // aggiunta di uno solo dei due
            }
            else if (JsonNode.DeepEquals(b, survivor))
            {
                // l'altro l'ha cancellata e questo non l'ha toccata: resta cancellata
            }
            else if (EditorNoise.Contains(key))
            {
                merged[key] = Clone(survivor);
            }
            else
            {
                result = null; // uno l'ha cancellata, l'altro modificata
                return false;
            }
        }

        result = merged;
        return true;
    }

    /// <summary>Unione per posizione; le liste di RPG Maker hanno id == indice e usano null per i vuoti.</summary>
    private static bool MergeArrays(JsonArray? baseline, JsonArray ours, JsonArray theirs, out JsonNode? result)
    {
        var length = Math.Max(ours.Count, theirs.Count);
        var merged = new JsonArray();
        for (var i = 0; i < length; i++)
        {
            var b = baseline is not null && i < baseline.Count ? baseline[i] : null;
            var o = i < ours.Count ? ours[i] : null;
            var t = i < theirs.Count ? theirs[i] : null;
            if (!Merge(b, o, t, noise: false, out var value))
            {
                result = null;
                return false;
            }

            merged.Add(value);
        }

        result = merged;
        return true;
    }

    private static bool TryGet(JsonObject? obj, string key, out JsonNode? value)
    {
        value = null;
        return obj is not null && obj.TryGetPropertyValue(key, out value);
    }

    private static JsonNode? Clone(JsonNode? node) => node?.DeepClone();
}
