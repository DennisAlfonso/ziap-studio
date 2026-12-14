using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Lighting;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Lighting;

public sealed class LightingWorkspaceService(FileSystemService fileSystem, RpgMakerPluginRegistryService plugins,
    AtomicJsonFileWriter? writer = null, ProjectWriteCoordinator? coordinator = null)
{
    public async Task<LightingWorkspaceDocument> LoadAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken cancellationToken = default)
    {
        var registryPath = Path.Combine(project.Path, "js", "plugins.js");
        var registryBytes = await fileSystem.ReadAllBytesAsync(registryPath, cancellationToken);
        var registry = await plugins.LoadAsync(project, cancellationToken);
        if (!registryBytes.SequenceEqual(await fileSystem.ReadAllBytesAsync(registryPath, cancellationToken)))
            throw new IOException("Il registry plugin è cambiato durante la lettura. Riapri Illuminazione.");
        var plugin = registry.FirstOrDefault(p => p.IsActive && RpgMakerPluginRegistryService.PluginNameEquals(p.Name, "Community_Lighting_MZ"))
            ?? throw new InvalidOperationException("Community Lighting MZ non è attivo nel progetto.");
        var pluginPath = Path.GetFullPath(Path.Combine(project.Path, "js", "plugins", plugin.Name.Replace('/', Path.DirectorySeparatorChar) + ".js"));
        var pluginRoot = Path.GetFullPath(Path.Combine(project.Path, "js", "plugins")) + Path.DirectorySeparatorChar;
        if (!pluginPath.StartsWith(pluginRoot, StringComparison.OrdinalIgnoreCase)) throw new IOException("Percorso del plugin non valido.");
        var pluginBytes = await fileSystem.ReadAllBytesAsync(pluginPath, cancellationToken);
        var source = Encoding.UTF8.GetString(pluginBytes);
        var version = Regex.Match(source, @"Community\.Lighting\.version\s*=\s*([\d.]+)").Groups[1].Value;
        var mapInfos = JsonNode.Parse(await fileSystem.ReadAllTextAsync(Path.Combine(project.Path, "data", "MapInfos.json"), cancellationToken)) as JsonArray
            ?? throw new JsonException("MapInfos.json non valido.");
        return new LightingWorkspaceDocument
        {
            Descriptor = descriptor, ProjectPath = project.Path, PluginName = plugin.Name,
            PluginPath = pluginPath, PluginHash = Hash(pluginBytes), RegistryHash = Hash(registryBytes), PluginVersion = version,
            Parameters = plugin.Parameters,
            Maps = mapInfos.OfType<JsonObject>().Where(m => m["id"]!.GetValue<int>() > 0)
                .Select(m => new LightingMapInfo(m["id"]!.GetValue<int>(), m["name"]?.GetValue<string>() ?? "", m["parentId"]?.GetValue<int>() ?? 0, m["order"]?.GetValue<int>() ?? 0)).OrderBy(m => m.Order).ThenBy(m => m.Id).ToArray(),
            VisualPlugins = registry.Where(p => p.IsActive && !RpgMakerPluginRegistryService.PluginNameEquals(p.Name, "Community_Lighting_MZ") &&
                Regex.IsMatch(p.Name, "MapEnhancer|VisualFogs|VisualParallaxes|CoreEngine", RegexOptions.IgnoreCase)).Select(p => p.Name).ToArray()
        };
    }

    public async Task<LightingMapSession> LoadMapAsync(LightingWorkspaceDocument workspace, int mapId, CancellationToken cancellationToken = default)
    {
        if (!workspace.Maps.Any(m => m.Id == mapId)) throw new InvalidOperationException("Mappa non presente nel progetto.");
        var path = Path.Combine(workspace.ProjectPath, "data", $"Map{mapId:000}.json");
        var bytes = await fileSystem.ReadAllBytesAsync(path, cancellationToken);
        var root = JsonNode.Parse(bytes) as JsonObject ?? throw new JsonException("Mappa non valida.");
        if (root["events"] is not JsonArray || root["data"] is not JsonArray) throw new JsonException("Eventi o dati tile mancanti.");
        var snapshot = Snapshot(path, bytes);
        coordinator?.TrackSnapshot(snapshot);
        return new(mapId, root, snapshot, workspace.Parameters.GetValueOrDefault("Note Tag Key", "cl"));
    }

    public async Task<DocumentSaveResult> SaveAsync(LightingWorkspaceDocument workspace, IReadOnlyList<LightingMapSession> sessions, CancellationToken cancellationToken = default)
    {
        if (writer is null) throw new InvalidOperationException("Writer Illuminazione non configurato.");
        var frozen = new List<LightingMapSession>();
        try
        {
            foreach(var session in sessions.Where(s=>s.IsDirty)){session.BeginSave();frozen.Add(session);}
            if (Hash(await fileSystem.ReadAllBytesAsync(workspace.PluginPath, cancellationToken)) != workspace.PluginHash ||
                Hash(await fileSystem.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, "js", "plugins.js"), cancellationToken)) != workspace.RegistryHash)
                throw new ExternalDocumentModificationException("Plugin o parametri sono cambiati. Le modifiche restano in memoria; copia i tag modificati prima di riaprire Illuminazione.");
            var pending = new List<(LightingMapSession Session, byte[] Bytes)>();
            // Check every map before the first commit. The coordinator also rechecks each file at commit time.
            foreach (var session in sessions.Where(s => s.IsDirty))
            {
                var bytes = await fileSystem.ReadAllBytesAsync(session.SourceSnapshot.SourcePath, cancellationToken);
                if (Hash(bytes) != session.SourceSnapshot.ContentHash) throw new ExternalDocumentModificationException($"Map{session.MapId:000}.json è stato modificato esternamente.");
                pending.Add((session, LightingJsonPatcher.Apply(bytes, session.WorkingState)));
            }
            foreach (var (session, bytes) in pending)
            {
                await writer.WriteAsync(session.SourceSnapshot.SourcePath, bytes, session.SourceSnapshot.ContentHash, cancellationToken);
                session.AcceptSaved(Snapshot(session.SourceSnapshot.SourcePath, bytes));
            }
            return new() { Status = pending.Count == 0 ? DocumentSaveStatus.NoChanges : DocumentSaveStatus.Saved };
        }
        catch (ExternalDocumentModificationException e) { return new() { Status = DocumentSaveStatus.ExternalModification, Message = e.Message, Exception = e }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ProjectWriteException)
        { return new() { Status = DocumentSaveStatus.Failed, Message = e.Message, Exception = e }; }
        finally { foreach(var session in frozen)session.EndSave(); }
    }

    private DocumentSourceSnapshot Snapshot(string path, byte[] bytes) => new()
    {
        SourcePath = path, LoadedAtUtc = DateTimeOffset.UtcNow, LastWriteTimeUtc = fileSystem.GetLastWriteTimeUtc(path),
        Length = bytes.LongLength, ContentHash = Hash(bytes)
    };
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}

/// <summary>Preserves original bytes outside changed JSON values, including when appending an event.</summary>
public static class LightingJsonPatcher
{
    // JsonArray.Add<T> can create JsonValueCustomized<T> nodes. Unlike parsed
    // values, they need a resolver when ToJsonString freezes these options.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerOptions.Default) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private sealed record Patch(int Start, int End, byte[] Bytes);
    public static byte[] Apply(byte[] original, JsonNode next)
    {
        var bom = original.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? 3 : 0;
        var bytes = original[bom..];
        var patches = new List<Patch>();
        var reader = new Utf8JsonReader(bytes);
        reader.Read();
        Walk(ref reader, next, patches);
        using var output = new MemoryStream();
        output.Write(original, 0, bom);
        var cursor = 0;
        foreach (var patch in patches.OrderBy(p => p.Start))
        {
            output.Write(bytes, cursor, patch.Start - cursor);
            output.Write(patch.Bytes);
            cursor = patch.End;
        }
        output.Write(bytes, cursor, bytes.Length - cursor);
        var result = output.ToArray();
        if (!JsonNode.DeepEquals(JsonNode.Parse(result.AsSpan(bom)), next)) throw new JsonException("Verifica della patch mappa fallita.");
        return result;
    }

    private static void Walk(ref Utf8JsonReader reader, JsonNode? next, List<Patch> patches)
    {
        var start = (int)reader.TokenStartIndex;
        var probe = reader;
        using var currentDocument = JsonDocument.ParseValue(ref probe);
        var current = JsonNode.Parse(currentDocument.RootElement.GetRawText());
        if (JsonNode.DeepEquals(current, next)) { reader = probe; return; }
        if (reader.TokenType == JsonTokenType.StartObject && next is JsonObject obj && current is JsonObject old && old.Select(p => p.Key).SequenceEqual(obj.Select(p => p.Key)))
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                var name = reader.GetString()!;
                reader.Read();
                Walk(ref reader, obj[name], patches);
            }
            return;
        }
        if (reader.TokenType == JsonTokenType.StartArray && next is JsonArray array && current is JsonArray previous && array.Count >= previous.Count)
        {
            var index = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) Walk(ref reader, array[index++], patches);
            if (array.Count > index)
            {
                var suffix = (index > 0 ? "," : "") + string.Join(",", array.Skip(index).Select(n => n?.ToJsonString(JsonOptions) ?? "null"));
                patches.Add(new((int)reader.TokenStartIndex, (int)reader.TokenStartIndex, Encoding.UTF8.GetBytes(suffix)));
            }
            return;
        }
        patches.Add(new(start, (int)probe.BytesConsumed, Encoding.UTF8.GetBytes(next?.ToJsonString(JsonOptions) ?? "null")));
        reader = probe;
    }
}
