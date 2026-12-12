using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;

namespace ZiapStudio.Services.Collisions;

public sealed record CollisionRevalidationPlan(string Token, int Revision, CollisionWorkspaceDocument Workspace,
    JsonObject Proposed, IReadOnlyDictionary<string, string> Sources, IReadOnlyList<string> Changes, int ArchivedItems);

public sealed partial class CollisionWorkspaceService
{
    public async Task<CollisionWorkspaceDocument> RefreshWorkspaceAsync(CollisionWorkspaceDocument workspace) =>
        await LoadAsync(new ZiapProject { Id = "collision-recovery", Name = "Collisioni", ProjectType = KnownProjectTypes.RpgMakerMz, Path = workspace.ProjectPath }, workspace.Descriptor);

    public async Task<CollisionRevalidationPlan> ReviewSourcesAsync(CollisionWorkspaceDocument workspace, CollisionDraftSession session,
        int? mapId, bool archiveInvalid = false)
    {
        if (session.IsSaving) throw new InvalidOperationException("Salvataggio in corso.");
        var revision = session.Revision;
        var current = await RefreshWorkspaceAsync(workspace);
        var proposed = session.Working.DeepClone().AsObject();
        var changes = new List<string>(); var sources = new Dictionary<string, string>(); var archived = 0;
        async Task<byte[]> Read(string relative)
        {
            var bytes = await files.ReadAllBytesAsync(Path.Combine(current.ProjectPath, relative)); sources[relative] = Hash(bytes); return bytes;
        }
        var system = JsonNode.Parse(await Read("data/System.json"))!;
        var tilesets = JsonNode.Parse(await Read("data/Tilesets.json"))!.AsArray();
        await Read("js/plugins.js");
        if (sources["js/plugins.js"] != current.RegistryHash) throw new IOException("Registry cambiato durante il confronto: ripeti.");
        var tileSize = system["tileSize"]?.GetValue<int>() ?? 48;
        var config = new Dictionary<string, JsonNode?> {
            ["sourceTilesetsHash"] = JsonValue.Create(sources["data/Tilesets.json"]),
            ["sourceSystemHash"] = JsonValue.Create(sources["data/System.json"]),
            ["sourceRegistryHash"] = JsonValue.Create(sources["js/plugins.js"]),
            ["sourcePluginHashes"] = JsonSerializer.SerializeToNode(current.Plugins.Where(p => p.Active).GroupBy(p => p.SourcePath).ToDictionary(g => g.Key, g => g.First().Hash))
        };
        foreach (var p in current.Plugins.Where(p => p.Active))
        {
            if (!p.Exists) throw new InvalidOperationException("Ripristina prima il plugin mancante: " + p.Name);
            await Read(p.SourcePath);
            if (sources[p.SourcePath] != p.Hash) throw new IOException("Plugin cambiato durante il confronto: " + p.Name);
        }
        foreach (var (key, value) in config)
        {
            if (!JsonNode.DeepEquals(proposed[key], value)) changes.Add("Configurazione aggiornata: " + key.Replace("source", ""));
            proposed[key] = value?.DeepClone();
        }
        foreach (var (id, value) in proposed["maps"]!.AsObject().ToArray())
        {
            var original = value!.AsObject(); var selected = mapId is null || int.Parse(id) == mapId;
            // Tile size changes affect all authored maps, even with no map hash change.
            if (original["tileWidth"]!.GetValue<int>() != tileSize || original["tileHeight"]!.GetValue<int>() != tileSize)
                if (!selected) throw new InvalidOperationException("Misura tile cambiata: confronta tutte le mappe.");
            if (!selected) continue;
            if (!current.Maps.Any(m => m.Id == int.Parse(id) && m.Exists))
            {
                if (!archiveInvalid) throw new InvalidOperationException($"Map{int.Parse(id):000} rimossa. Esporta la bozza oppure abilita l'archiviazione degli elementi incompatibili.");
                proposed["maps"]!.AsObject().Remove(id); archived++; changes.Add($"Map{int.Parse(id):000}: mappa rimossa, copia conservata nell'archivio."); continue;
            }
            var map = await LoadMapAsync(current, int.Parse(id)); sources[$"data/Map{int.Parse(id):000}.json"] = map.SourceHash;
            var width = map.Map["width"]!.GetValue<int>(); var height = map.Map["height"]!.GetValue<int>();
            if (original["sourceMapHash"]!.GetValue<string>() != map.SourceHash)
                changes.Add($"Map{int.Parse(id):000}: {original["width"]}×{original["height"]} → {width}×{height}; mantenimento delle coordinate pixel.");
            var variants = original["variants"]!.AsObject();
            foreach (var (ts, node) in variants.ToArray())
            {
                if (int.Parse(ts) >= tilesets.Count || tilesets[int.Parse(ts)] is null)
                {
                    if (!archiveInvalid) throw new InvalidOperationException($"Map{id}: tileset {ts} rimosso. Abilita l'archiviazione degli elementi incompatibili.");
                    variants.Remove(ts); archived++; continue;
                }
                var variant = node!.AsObject();
                foreach (var shape in variant["shapes"]!.AsArray().ToArray())
                {
                    try { CollisionDraftSession.ValidateVariant(new JsonObject { ["shapes"] = new JsonArray(shape!.DeepClone()), ["groundOverrides"] = new JsonArray() }, width, height, tileSize, tileSize); }
                    catch (JsonException)
                    {
                        if (!archiveInvalid) throw new InvalidOperationException($"Map{id}: la forma {shape!["label"]} non entra nelle nuove dimensioni. Correggila o abilita l'archiviazione.");
                        variant["shapes"]!.AsArray().Remove(shape); archived++;
                    }
                }
                foreach (var cell in variant["groundOverrides"]!.AsArray().ToArray())
                    if (cell!["x"]!.GetValue<int>() >= width || cell["y"]!.GetValue<int>() >= height) {
                        if (!archiveInvalid) throw new InvalidOperationException($"Map{id}: celle fuori dalle nuove dimensioni. Abilita l'archiviazione.");
                        variant["groundOverrides"]!.AsArray().Remove(cell); archived++;
                    }
            }
            original["sourceMapHash"] = map.SourceHash; original["width"] = width; original["height"] = height;
            original["tileWidth"] = tileSize; original["tileHeight"] = tileSize;
        }
        CollisionDraftSession.ValidateRoot(proposed);
        if (session.Revision != revision) throw new InvalidOperationException("Bozza cambiata durante il confronto: ripeti.");
        if (changes.Count == 0) changes.Add("Le sorgenti selezionate sono già allineate.");
        return new(Guid.NewGuid().ToString("N"), revision, current, proposed, sources, changes, archived);
    }

    public async Task<string> ExportDraftAsync(CollisionWorkspaceDocument workspace, CollisionDraftSession session)
    {
        if (writer is null) throw new InvalidOperationException("Writer collisioni non configurato.");
        var relative = $".ziap/collisions/backups/{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json";
        await writer.WriteNewAsync(Path.Combine(workspace.ProjectPath, relative), JsonSerializer.SerializeToUtf8Bytes(session.Working, new JsonSerializerOptions { WriteIndented = true }));
        return relative;
    }

    public async Task<string> CommitRevalidationAsync(CollisionDraftSession session, CollisionRevalidationPlan plan)
    {
        if (session.IsSaving || session.Revision != plan.Revision) throw new InvalidOperationException("Bozza cambiata dopo il confronto: ripeti.");
        session.BeginSave();
        try
        {
            if (writer is null) throw new InvalidOperationException("Writer collisioni non configurato.");
            CollisionDraftSession.ValidateRoot(plan.Proposed);
            foreach (var (relative, hash) in plan.Sources)
                if (Hash(await files.ReadAllBytesAsync(Path.Combine(plan.Workspace.ProjectPath, relative))) != hash)
                    throw new IOException("Sorgente cambiata dopo il confronto: " + relative);
            var backup = await ExportDraftAsync(plan.Workspace, session);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(plan.Proposed, new JsonSerializerOptions { WriteIndented = true });
            if (bytes.Length > 16 * 1024 * 1024) throw new JsonException("Bozza troppo grande.");
            var path = Path.Combine(plan.Workspace.ProjectPath, CollisionDraftSession.RelativePath);
            if (session.ContentHash is { } hashValue) await writer.WriteAsync(path, bytes, hashValue); else await writer.WriteNewAsync(path, bytes);
            session.ReplaceRecovered(plan.Proposed, plan.Proposed["sourceTilesetsHash"]!.GetValue<string>(), null);
            session.AcceptSaved(Hash(bytes)); return backup;
        }
        finally { session.EndSave(); }
    }

    public async Task<string> RestoreDraftAsync(CollisionWorkspaceDocument workspace, CollisionDraftSession session, JsonObject recovery)
    {
        CollisionDraftSession.ValidateRoot(recovery);
        if (session.IsSaving) throw new InvalidOperationException("Salvataggio in corso.");
        var backup = await ExportDraftAsync(workspace, session);
        // Imported geometry keeps its original source identities until reviewed.
        session.ReplaceRecovered(recovery, session.TilesetsHash, "Bozza recuperata: confronta le sorgenti prima di modificarla o pubblicarla.");
        return backup;
    }
}
