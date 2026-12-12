using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Editing;
using ZiapStudio.Core.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Collisions;

/// <summary>Project inventory and isolated authoring drafts. No game scripts or event interpreters are executed.</summary>
public sealed partial class CollisionWorkspaceService(FileSystemService files, RpgMakerPluginRegistryService registry, AtomicJsonFileWriter? writer = null)
{
    public async Task<CollisionDraftSession> LoadDraftAsync(CollisionWorkspaceDocument workspace)
    {
        var path = Path.Combine(workspace.ProjectPath, CollisionDraftSession.RelativePath);
        var bytes = files.FileExists(path) ? await files.ReadAllBytesAsync(path) : null;
        if (bytes?.Length > 16 * 1024 * 1024) throw new JsonException("Bozza collisioni troppo grande.");
        var tilesetsHash = Hash(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, "data", "Tilesets.json")));
        var systemHash = Hash(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, "data", "System.json")));
        var pluginHashes = JsonSerializer.SerializeToNode(workspace.Plugins.Where(p => p.Active).GroupBy(p => p.SourcePath).ToDictionary(g => g.Key, g => g.First().Hash));
        var root = bytes is null ? new JsonObject { ["schema"] = CollisionDraftSession.Schema, ["sourceTilesetsHash"] = tilesetsHash,
            ["sourceRegistryHash"] = workspace.RegistryHash, ["sourceSystemHash"] = systemHash,
            ["sourcePluginHashes"] = pluginHashes?.DeepClone(), ["maps"] = new JsonObject() }
            : JsonNode.Parse(bytes) as JsonObject ?? throw new JsonException("Bozza collisioni non valida.");
        CollisionDraftSession.ValidateRoot(root);
        var error = root["sourceTilesetsHash"]?.GetValue<string>() != tilesetsHash || root["sourceRegistryHash"]?.GetValue<string>() != workspace.RegistryHash ||
            root["sourceSystemHash"]?.GetValue<string>() != systemHash || !JsonNode.DeepEquals(root["sourcePluginHashes"], pluginHashes)
            ? "Configurazione MZ o plugin diversi dalla bozza salvata. Bozza conservata, editing sospeso: occorre rivalidarla." : null;
        var session = new CollisionDraftSession(root, bytes is null ? null : Hash(bytes), tilesetsHash, error);
        var runtimePath = Path.Combine(workspace.ProjectPath, CollisionRuntimeService.DataPath);
        if (files.FileExists(runtimePath))
        {
            var runtime = await files.ReadAllBytesAsync(runtimePath);
            var compiled = JsonNode.Parse(runtime);
            if (compiled?["schema"]?.GetValue<string>() != "fusion.collisions/v1") throw new JsonException("Schema collisioni runtime non supportato. Il file non sarà sovrascritto.");
            session.TrackPublished(Hash(runtime), compiled?["draftHash"]?.GetValue<string>());
        }
        return session;
    }

    public async Task<DocumentSaveResult> PublishDraftAsync(CollisionWorkspaceDocument workspace, CollisionDraftSession session)
    {
        if (session.IsDirty || session.ContentHash is null) return new() { Status = DocumentSaveStatus.ValidationFailed, Message = "Salva la bozza prima di applicarla nel gioco." };
        session.BeginSave();
        try
        {
            if (writer is null) throw new InvalidOperationException("Writer collisioni non configurato.");
            if (session.IdentityError is not null) throw new InvalidOperationException(session.IdentityError);
            if (!workspace.Plugins.Any(p => p.Active && p.Exists && p.Name.EndsWith("/ZDP_FusionCollisions", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Installa il bridge ZDP_FusionCollisions e riapri Collisioni prima di applicare la bozza.");
            // Repeat domain checks even if no editor changes occurred after opening the document.
            if (Hash(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, CollisionDraftSession.RelativePath))) != session.ContentHash ||
                Hash(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, "data", "Tilesets.json"))) != session.TilesetsHash ||
                Hash(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, "data", "System.json"))) != session.Working["sourceSystemHash"]?.GetValue<string>() ||
                Hash(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, "js", "plugins.js"))) != workspace.RegistryHash)
                throw new ExternalDocumentModificationException("Sorgenti cambiate dopo l’apertura. La pubblicazione è sospesa.");
            var system = JsonNode.Parse(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, "data", "System.json")))!;
            var size = system["tileSize"]?.GetValue<int>() ?? 48;
            var tilesets = JsonNode.Parse(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, "data", "Tilesets.json")))!.AsArray();
            foreach (var (id, value) in session.Working["maps"]!.AsObject())
            {
                var authored = value!.AsObject(); CollisionDraftSession.ValidateIdentity(authored, await LoadMapAsync(workspace, int.Parse(id)));
                if (authored["tileWidth"]!.GetValue<int>() != size || authored["tileHeight"]!.GetValue<int>() != size ||
                    authored["variants"]!.AsObject().Any(v => !int.TryParse(v.Key, out var ts) || ts < 1 || ts >= tilesets.Count || tilesets[ts] is null))
                    throw new JsonException("Misura tile o variante tileset non compatibile con il progetto.");
            }
            foreach (var p in workspace.Plugins.Where(p => p.Active && p.Exists))
                if (Hash(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, p.SourcePath))) != p.Hash) throw new ExternalDocumentModificationException("Plugin cambiato: " + p.Name);
            if (session.Working["actors"] is JsonObject { Count: > 0 } profiles)
            {
                var actors = JsonNode.Parse(await files.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath,"data","Actors.json")))!.AsArray();
                if (profiles.Any(p=>int.Parse(p.Key)>=actors.Count || actors[int.Parse(p.Key)] is null)) throw new JsonException("Profilo assegnato a un attore rimosso: correggi l'assegnazione prima di pubblicare.");
            }
            var bytes = CollisionRuntimeService.Compile(session.Working, session.ContentHash);
            var path = Path.Combine(workspace.ProjectPath, CollisionRuntimeService.DataPath);
            if (session.RuntimeHash is { } hash) await writer.WriteAsync(path, bytes, hash); else await writer.WriteNewAsync(path, bytes);
            session.TrackPublished(Hash(bytes), session.ContentHash);
            return new() { Status = DocumentSaveStatus.Saved };
        }
        catch (ExternalDocumentModificationException e) { return new() { Status = DocumentSaveStatus.ExternalModification, Message = e.Message, Exception = e }; }
        catch (ProjectWriteException e) when (e.Failure == ProjectWriteFailure.ExternalModification) { return new() { Status = DocumentSaveStatus.ExternalModification, Message = e.Message, Exception = e }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return new() { Status = DocumentSaveStatus.Failed, Message = e.Message, Exception = e }; }
        finally { session.EndSave(); }
    }

    public async Task<DocumentSaveResult> SaveDraftAsync(CollisionWorkspaceDocument workspace, CollisionDraftSession session)
    {
        if (!session.IsDirty) return new() { Status = DocumentSaveStatus.NoChanges };
        session.BeginSave();
        try
        {
            if (writer is null) throw new InvalidOperationException("Writer collisioni non configurato.");
            CollisionDraftSession.ValidateRoot(session.Working);
            // Authoring data can always be preserved against its own CAS hash.
            // Source freshness is required for editing a stale map and for
            // publication, never for saving unrelated maps or recovering work.
            var bytes = JsonSerializer.SerializeToUtf8Bytes(session.Working, new JsonSerializerOptions { WriteIndented = true });
            if (bytes.Length > 16 * 1024 * 1024) throw new JsonException("Bozza collisioni troppo grande.");
            var path = Path.Combine(workspace.ProjectPath, CollisionDraftSession.RelativePath);
            if (session.ContentHash is { } hash) await writer.WriteAsync(path, bytes, hash); else await writer.WriteNewAsync(path, bytes);
            session.AcceptSaved(Hash(bytes));
            return new() { Status = DocumentSaveStatus.Saved };
        }
        catch (ExternalDocumentModificationException e) { return new() { Status = DocumentSaveStatus.ExternalModification, Message = e.Message, Exception = e }; }
        catch (ProjectWriteException e) when (e.Failure == ProjectWriteFailure.ExternalModification)
        { return new() { Status = DocumentSaveStatus.ExternalModification, Message = e.Message, Exception = e }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return new() { Status = DocumentSaveStatus.Failed, Message = e.Message, Exception = e }; }
        finally { session.EndSave(); }
    }

    public async Task<CollisionWorkspaceDocument> LoadAsync(ZiapProject project, DocumentDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<string>();
        var maps = new Dictionary<int, CollisionMapInfo>();
        var infos = JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(project.Path, "data", "MapInfos.json"), cancellationToken)) as JsonArray
            ?? throw new JsonException("MapInfos.json non è un array.");
        foreach (var item in infos.OfType<JsonObject>())
        {
            var id = item["id"]?.GetValue<int>() ?? 0;
            if (id <= 0) continue;
            maps[id] = new(id, item["name"]?.GetValue<string>() ?? $"Mappa {id:000}",
                item["parentId"]?.GetValue<int>() ?? 0, item["order"]?.GetValue<int>() ?? id,
                File.Exists(Path.Combine(project.Path, "data", $"Map{id:000}.json")));
        }
        foreach (var file in files.EnumerateFiles(Path.Combine(project.Path, "data"), "Map*.json"))
        {
            var match = Regex.Match(Path.GetFileName(file), @"^Map(\d+)\.json$");
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out var id) || id <= 0) continue;
            maps.TryAdd(id, new(id, $"Mappa {id:000} · senza voce in MapInfos", 0, int.MaxValue, true));
        }
        foreach (var map in maps.Values.Where(m => !m.Exists)) diagnostics.Add($"Map{map.Id:000}.json non esiste.");
        var registryPath = Path.Combine(project.Path, "js", "plugins.js");
        var registryHash = File.Exists(registryPath) ? Hash(await files.ReadAllBytesAsync(registryPath, cancellationToken)) : "";
        var plugins = await registry.LoadAsync(project, cancellationToken);
        if (File.Exists(registryPath) && Hash(await files.ReadAllBytesAsync(registryPath, cancellationToken)) != registryHash)
            throw new IOException("Il registry plugin è cambiato durante la lettura. Riapri Collisioni.");
        var inventory = new List<CollisionPluginInfo>();
        var pluginRoot = Path.GetFullPath(Path.Combine(project.Path, "js", "plugins")) + Path.DirectorySeparatorChar;
        for (var index = 0; index < plugins.Count; index++)
        {
            var plugin = plugins[index];
            if (!Regex.IsMatch(plugin.Name, "ABS|Hitbox|Collis|Movement|MovePos|MapEnhancer|AnimaX|DungeonTools|Hookshot|Interact_Grid|FusionPuzzle|FusionEncounter|Jetboard|FusionInput|DodgeStat|FOSSIL", RegexOptions.IgnoreCase)) continue;
            var path = Path.GetFullPath(Path.Combine(pluginRoot, plugin.Name.Replace('/', Path.DirectorySeparatorChar) + ".js"));
            if (!path.StartsWith(pluginRoot, StringComparison.OrdinalIgnoreCase)) throw new IOException("Percorso plugin fuori dal progetto.");
            var exists = File.Exists(path);
            inventory.Add(new(plugin.Name, index, plugin.IsActive, exists,
                "js/plugins/" + plugin.Name + ".js", exists ? Hash(await files.ReadAllBytesAsync(path, cancellationToken)) : "", plugin.Parameters));
            if (plugin.IsActive && !exists) diagnostics.Add($"Plugin attivo senza sorgente: {plugin.Name}.");
        }
        return new() { Descriptor = descriptor, ProjectPath = project.Path, RegistryHash = registryHash,
            Maps = maps.Values.OrderBy(m => m.Order).ThenBy(m => m.Id).ToArray(), Plugins = inventory, Diagnostics = diagnostics };
    }

    public async Task<CollisionMapData> LoadMapAsync(CollisionWorkspaceDocument workspace, int mapId,
        CancellationToken cancellationToken = default)
    {
        if (!workspace.Maps.Any(m => m.Id == mapId && m.Exists)) throw new InvalidOperationException("Mappa non disponibile nel progetto.");
        var path = Path.Combine(workspace.ProjectPath, "data", $"Map{mapId:000}.json");
        var bytes = await files.ReadAllBytesAsync(path, cancellationToken);
        var root = JsonNode.Parse(bytes) as JsonObject ?? throw new JsonException("La mappa non è un oggetto.");
        var width = root["width"]?.GetValue<int>() ?? 0;
        var height = root["height"]?.GetValue<int>() ?? 0;
        if (width <= 0 || height <= 0 || (long)width * height > 4_000_000) throw new JsonException("Dimensioni mappa non supportate.");
        if (root["data"] is not JsonArray data || data.Count < (long)width * height * 6 || root["events"] is not JsonArray)
            throw new JsonException("Dati tile o pagine evento incompleti.");
        var registryPath = Path.Combine(workspace.ProjectPath, "js", "plugins.js");
        var diagnostics = new List<string>();
        if (File.Exists(registryPath) && Hash(await files.ReadAllBytesAsync(registryPath, cancellationToken)) != workspace.RegistryHash)
            throw new IOException("Plugin o parametri cambiati dopo l'apertura: riapri Collisioni.");
        // The optional database cannot be probed via fetch on WebView2's
        // virtual host: absent files reject the request rather than return 404.
        var pixelPath=Path.Combine(workspace.ProjectPath,Tilesets.TilesetWorkspaceService.RuntimePath);
        var pixel=files.FileExists(pixelPath)?JsonNode.Parse(await files.ReadAllBytesAsync(pixelPath,cancellationToken))!.AsObject():null;
        if(pixel is not null)Tilesets.TilesetCollisionRules.Validate(pixel,pixel["tileSize"]!.GetValue<int>(),true);
        return new(mapId, root, Hash(bytes), diagnostics,
            files.FileExists(Path.Combine(workspace.ProjectPath, "data", "fusion", "maps.json")),pixel);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
