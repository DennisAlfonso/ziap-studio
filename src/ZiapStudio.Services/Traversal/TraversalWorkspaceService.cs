using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Traversal;

public sealed class TraversalWorkspaceService(FileSystemService files, AtomicJsonFileWriter? writer = null)
{
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static string MapPath(string root, int id) => Path.Combine(root, "data", $"Map{id:000}.json");
    private static JsonNode Parse(byte[] bytes) => JsonNode.Parse(bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? bytes.AsSpan(3) : bytes.AsSpan())!;
    private static bool Tagged(JsonObject map) => map["note"]?.GetValue<string>().Contains(Tag, StringComparison.OrdinalIgnoreCase) == true;
    /// <summary>Prima versione del motore (TR.10) attiva su ogni mappa senza note.</summary>
    private static readonly Version GlobalEngine = new(0, 28, 0);

    /// <summary>La nota <c>&lt;fusionTraversal:on&gt;</c> serve solo ai motori precedenti al Traversal 0.28.0, riconosciuti
    /// dalla versione dichiarata nel plugin. Un plugin assente o illeggibile conserva il requisito di prima.</summary>
    public static bool EngineNeedsNote(string projectPath)
    {
        var plugin = Path.Combine(projectPath, "js", "plugins", "zenkaiDevPlugins", "ZDP_FusionTraversal.js");
        if (!File.Exists(plugin)) return true;
        var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(plugin), @"const\s+VERSION\s*=\s*""(\d+\.\d+\.\d+)""");
        return !match.Success || Version.Parse(match.Groups[1].Value) < GlobalEngine;
    }

    public async Task<TraversalWorkspaceDocument> LoadAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken token = default)
    {
        var path = Path.Combine(project.Path, TraversalFile.RelativePath);
        var bytes = files.FileExists(path) ? await files.ReadAllBytesAsync(path, token) : null;
        var infos = Parse(await files.ReadAllBytesAsync(Path.Combine(project.Path, "data", "MapInfos.json"), token)).AsArray();
        var maps = new List<TraversalMapInfo>();
        var needsNote = EngineNeedsNote(project.Path);
        foreach (var info in infos.OfType<JsonObject>().OrderBy(m => m["order"]?.GetValue<int>() ?? 0))
        {
            var id = info["id"]?.GetValue<int>() ?? 0;
            if (id <= 0 || !files.FileExists(MapPath(project.Path, id))) continue;
            var map = Parse(await files.ReadAllBytesAsync(MapPath(project.Path, id), token)).AsObject();
            maps.Add(new(id, info["name"]?.GetValue<string>() ?? $"Mappa {id:000}", !needsNote || Tagged(map)));
        }
        var registry = Path.Combine(project.Path, "js", "plugins.js");
        return new()
        {
            Descriptor = descriptor, ProjectPath = project.Path, Maps = maps, EngineNeedsNote = needsNote,
            // Nelle immagini cifrate l'estensione è .png_.
            Parallaxes = Directory.Exists(Path.Combine(project.Path, "img", "parallaxes"))
                ? Directory.EnumerateFiles(Path.Combine(project.Path, "img", "parallaxes"), "*.png*").Select(Path.GetFileNameWithoutExtension).OfType<string>().Distinct().Order().ToList() : [],
            Root = bytes is null ? TraversalFile.Empty() : TraversalFile.Parse(bytes),
            ContentHash = bytes is null ? null : Hash(bytes),
            RuntimeInstalled = files.FileExists(registry) && System.Text.RegularExpressions.Regex.IsMatch(
                System.Text.Encoding.UTF8.GetString(await files.ReadAllBytesAsync(registry, token)),
                "FHD_TraversalMaps\"\\s*,\\s*\"status\"\\s*:\\s*true"),
        };
    }

    /// <summary>La mappa RPG Maker (in sola lettura) con i nomi dei fogli del suo tileset.</summary>
    public async Task<JsonObject> MapAsync(TraversalWorkspaceDocument document, int id, CancellationToken token = default)
    {
        if (!document.Maps.Any(m => m.Id == id)) throw new InvalidOperationException("Mappa non disponibile nel progetto.");
        var map = Parse(await files.ReadAllBytesAsync(MapPath(document.ProjectPath, id), token)).AsObject();
        if ((map["width"]?.GetValue<int>() ?? 0) <= 0 || (map["height"]?.GetValue<int>() ?? 0) <= 0 || map["data"] is not JsonArray || map["events"] is not JsonArray)
            throw new JsonException("Dati della mappa incompleti.");
        return map;
    }

    /// <summary>Cambia le quote di una mappa direttamente nel file (per Disegno). Restituisce il file prima e dopo.</summary>
    public async Task<(string? Before, string After)> ChangeAsync(string projectPath, int id, Func<JsonObject?, JsonObject?> change, CancellationToken token = default)
    {
        if (writer is null) throw new InvalidOperationException("Scrittura del Traversal non configurata.");
        var path = Path.Combine(projectPath, TraversalFile.RelativePath);
        var bytes = files.FileExists(path) ? await files.ReadAllBytesAsync(path, token) : null;
        var root = bytes is null ? TraversalFile.Empty() : TraversalFile.Parse(bytes);
        var maps = root["maps"]!.AsObject(); var key = id.ToString();
        var next = change(maps[key]?.DeepClone() as JsonObject);
        if (JsonNode.DeepEquals(next, maps[key])) return (bytes is null ? null : Hash(bytes), bytes is null ? "" : Hash(bytes));
        if (next is null) maps.Remove(key);
        else
        {
            var map = Parse(await files.ReadAllBytesAsync(MapPath(projectPath, id), token)).AsObject();
            TraversalFile.ValidateEntry(next, map["width"]!.GetValue<int>(), map["height"]!.GetValue<int>());
            maps[key] = next;
        }
        var output = TraversalFile.Serialize(root);
        if (bytes is not null) await writer.WriteAsync(path, output, Hash(bytes), token);
        else { Directory.CreateDirectory(Path.GetDirectoryName(path)!); await writer.WriteNewAsync(path, output, token); }
        return (bytes is null ? null : Hash(bytes), Hash(output));
    }

    public async Task<JsonObject?> EntryAsync(string projectPath, int id, CancellationToken token = default)
    {
        var path = Path.Combine(projectPath, TraversalFile.RelativePath);
        return files.FileExists(path) ? TraversalFile.Parse(await files.ReadAllBytesAsync(path, token))["maps"]![id.ToString()]?.DeepClone() as JsonObject : null;
    }

    /// <summary>I tile di Disegno per una mappa: la bozza se c'è, altrimenti ciò che è applicato nel gioco.
    /// Un file illeggibile non impedisce di lavorare sulle quote.</summary>
    public async Task<JsonObject?> DrawingAsync(TraversalWorkspaceDocument document, int id, CancellationToken token = default)
    {
        foreach (var relative in new[] { ZiapStudio.Services.Maps.MapDrawingSession.RelativePath, ZiapStudio.Services.Maps.FusionMapRuntimeService.DataPath })
        {
            var path = Path.Combine(document.ProjectPath, relative);
            if (!files.FileExists(path)) continue;
            try
            {
                // La bozza sostituisce il pubblicato: se c'è, fa fede lei anche quando la mappa non vi compare.
                return Parse(await files.ReadAllBytesAsync(path, token))["maps"]?[id.ToString()]?.DeepClone() as JsonObject;
            }
            catch (JsonException) { return null; }
        }
        return null;
    }

    public const string Tag = "<fusionTraversal:on>";

    /// <summary>Solo per i motori precedenti alla 0.28.0: aggiunge la nota che accende il Traversal. Cambia solo il valore di
    /// "note", il resto della mappa resta byte per byte. Col motore attuale non scrive nulla.</summary>
    public async Task EnableMapAsync(TraversalWorkspaceDocument document, int id, CancellationToken token = default)
    {
        if (writer is null) throw new InvalidOperationException("Scrittura del Traversal non configurata.");
        if (!document.EngineNeedsNote || Tagged(await MapAsync(document, id, token))) return;
        var path = MapPath(document.ProjectPath, id);
        var bytes = await files.ReadAllBytesAsync(path, token);
        var (start, length, note) = FindNote(bytes);
        var value = JsonSerializer.SerializeToUtf8Bytes(note.Length == 0 ? Tag : note + "\n" + Tag,
            new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        byte[] changed = [.. bytes[..start], .. value, .. bytes[(start + length)..]];
        await writer.WriteAsync(path, changed, Hash(bytes));
    }

    /// <summary>Posizione del "note" della mappa (non di quelli degli eventi).</summary>
    private static (int Start, int Length, string Note) FindNote(byte[] bytes)
    {
        var skip = bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? 3 : 0;
        var reader = new Utf8JsonReader(bytes.AsSpan(skip));
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1 || !reader.ValueTextEquals("note")) continue;
            reader.Read();
            return (skip + (int)reader.TokenStartIndex, (int)(reader.BytesConsumed - reader.TokenStartIndex), reader.GetString() ?? "");
        }
        throw new JsonException("La mappa non ha il campo della nota.");
    }

    /// <summary>Scrive il file solo se sul disco è ancora quello letto. Restituisce l'impronta nuova.</summary>
    public async Task<string> SaveAsync(TraversalWorkspaceDocument document, JsonObject root, string? expectedHash)
    {
        if (writer is null) throw new InvalidOperationException("Scrittura del Traversal non configurata.");
        foreach (var (key, node) in root["maps"]!.AsObject())
        {
            var map = await MapAsync(document, int.Parse(key));
            TraversalFile.ValidateEntry(node!.AsObject(), map["width"]!.GetValue<int>(), map["height"]!.GetValue<int>());
            // L'arrivo di una caduta deve stare dentro la mappa di destinazione.
            foreach (var fall in (node["falls"] as JsonArray)?.OfType<JsonObject>() ?? [])
            {
                var to = fall["to"]!.AsObject(); double Of(string name) => double.Parse(to[name]!.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
                var target = await MapAsync(document, (int)Of("mapId"));
                if (Of("x") + Of("w") > target["width"]!.GetValue<int>() + 1e-6 || Of("y") + Of("h") > target["height"]!.GetValue<int>() + 1e-6)
                    throw new InvalidOperationException($"Caduta {fall["id"]!.GetValue<string>()}: l'arrivo esce dalla mappa di destinazione.");
            }
        }
        var bytes = TraversalFile.Serialize(root);
        var path = Path.Combine(document.ProjectPath, TraversalFile.RelativePath);
        if (expectedHash is not null) await writer.WriteAsync(path, bytes, expectedHash);
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await writer.WriteNewAsync(path, bytes);
        }
        return Hash(bytes);
    }
}
