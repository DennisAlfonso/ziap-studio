using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Collisions;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Lighting;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tilesets;

public sealed class TilesetWorkspaceService(FileSystemService files, AtomicJsonFileWriter? writer = null, ProjectWriteCoordinator? coordinator = null, MapDrawingSafetyGuard? safety = null)
{
    public TilesetImageCatalog Images(string root)
    {
        var directory = Path.GetFullPath(Path.Combine(root, "img/tilesets"));
        try
        {
            var names = files.DirectoryExists(directory) ? files.EnumerateFilesRecursively(directory, "*")
                .Where(p => Path.GetExtension(p).Equals(".png", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(p).Equals(".png_", StringComparison.OrdinalIgnoreCase))
                .Select(p => Path.ChangeExtension(Path.GetRelativePath(directory, p), null).Replace('\\', '/'))
                .Where(TilesetEditSession.ValidImageName).Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).ToArray() : [];
            return new(directory, names);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(directory, [], "Impossibile leggere " + directory + ": " + e.Message); }
    }
    public const string DraftPath = ".ziap/tileset-collisions.draft.json", RuntimePath = "data/fusion/tileset-collisions.json";
    public MapDrawingSafetyGuard Safety { get; } = safety ?? new(coordinator: coordinator, workspaceName: "Tilesets");
    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    public Task<TilesetWorkspaceDocument> OpenAsync(ZiapProject project, DocumentDescriptor descriptor) => Task.FromResult(new TilesetWorkspaceDocument { Descriptor = descriptor, ProjectPath = project.Path });
    public async Task<TilesetEditSession> LoadAsync(TilesetWorkspaceDocument document)
    {
        var root = document.ProjectPath;
        var bytes = await files.ReadAllBytesAsync(Path.Combine(root, "data/Tilesets.json"));
        var native = JsonNode.Parse(bytes) as JsonArray ?? throw new JsonException("Tilesets.json non è un array.");
        var system = JsonNode.Parse(await files.ReadAllBytesAsync(Path.Combine(root, "data/System.json")))!;
        var size = system["tileSize"]?.GetValue<int>() ?? 48;
        foreach (var node in native.OfType<JsonObject>())
            if (node["tilesetNames"] is not JsonArray { Count: 9 } || node["flags"] is not JsonArray) throw new JsonException("Definizione tileset incompleta.");
        var draft = await Optional(root, DraftPath); var runtime = await Optional(root, RuntimePath);
        JsonObject pixel;
        if (draft is not null) pixel = JsonNode.Parse(draft)!.AsObject();
        else if (runtime is not null) { pixel = JsonNode.Parse(runtime)!.AsObject(); TilesetCollisionRules.Validate(pixel, size, true); pixel["schema"] = TilesetCollisionRules.DraftSchema; }
        else pixel = new() { ["schema"] = TilesetCollisionRules.DraftSchema, ["tileSize"] = size, ["tilesets"] = new JsonObject() };
        TilesetCollisionRules.Validate(pixel, size);
        Safety.Refresh();
        return new(native, bytes, pixel, draft is null ? null : Hash(draft), runtime is null ? null : Hash(runtime), size,runtime is null?null:JsonNode.Parse(runtime)!["tilesets"]!.ToJsonString());
    }
    public async Task<object> UsageAsync(string root)
    {
        var infos = JsonNode.Parse(await files.ReadAllBytesAsync(Path.Combine(root,"data/MapInfos.json")))!.AsArray();
        var names = infos.OfType<JsonObject>().ToDictionary(n => n["id"]!.GetValue<int>(), n => n["name"]?.GetValue<string>() ?? "Mappa");
        var usage = new Dictionary<int, HashSet<int>>();
        foreach (var path in files.EnumerateFiles(Path.Combine(root,"data"),"Map*.json"))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(path).AsSpan(3), out var id)) continue;
            var map = JsonNode.Parse(await files.ReadAllBytesAsync(path))!; var ts = map["tilesetId"]?.GetValue<int>() ?? 0;
            if (!usage.TryGetValue(ts, out var set)) usage[ts] = set = []; set.Add(id);
        }
        var extended = await Optional(root, FusionMapRuntimeService.DataPath);
        if (extended is not null && JsonNode.Parse(extended)?["maps"] is JsonObject maps)
            foreach (var (id, map) in maps) foreach (var (key, _) in map!["sourceHashes"]!.AsObject())
                if (int.TryParse(key,out var ts)) { if (!usage.TryGetValue(ts,out var set)) usage[ts]=set=[]; set.Add(int.Parse(id)); }
        return usage.ToDictionary(p=>p.Key,p=>p.Value.Order().Select(id=>new{id,name=names.GetValueOrDefault(id,"Mappa")}).ToArray());
    }
    public async Task<JsonNode> SystemAsync(string root)=>JsonNode.Parse(await files.ReadAllBytesAsync(Path.Combine(root,"data/System.json")))!;
    public async Task<bool> BridgeReadyAsync(string root)
    {
        var source = await Optional(root, CollisionRuntimeService.PluginPath);
        if (source is null || !System.Text.Encoding.UTF8.GetString(source).Contains("fusion.tileset-collisions/v1",StringComparison.Ordinal) || !files.FileExists(Path.Combine(root,RuntimePath))) return false;
        var plugins = await new Integrations.RpgMakerPluginRegistryService(files).LoadAsync(new ZiapProject{Id="tilesets",Name="Tilesets",Path=root,ProjectType=KnownProjectTypes.RpgMakerMz});
        return plugins.Any(p=>p.IsActive && p.Name==CollisionRuntimeService.PluginName);
    }
    public async Task InstallBridgeAsync(TilesetWorkspaceDocument document, TilesetEditSession session, byte[] source)
    {
        Safety.AssertEditable();
        await AssertTileSize(document.ProjectPath,session.TileSize);
        if (coordinator is null) throw new InvalidOperationException("Coordinatore delle scritture non disponibile.");
        var previous=await Optional(document.ProjectPath,RuntimePath);
        if((previous is null?null:Hash(previous))!=session.RuntimeHash)throw new ExternalDocumentModificationException("Pixel-Free pubblicato è cambiato fuori da questa sessione.");
        await new CollisionRuntimeService(files,coordinator).InstallAsync(document.ProjectPath,source);
        var current=await Optional(document.ProjectPath,RuntimePath);session.RuntimeHash=current is null?null:Hash(current);
    }
    public async Task SaveAsync(TilesetWorkspaceDocument document,TilesetEditSession session)
    {
        if (session.Saving) throw new InvalidOperationException("Salvataggio già in corso.");
        session.Saving=true;
        try
        {
            await AssertTileSize(document.ProjectPath,session.TileSize);
            if(session.NativeDirty) await SaveNative(document,session);
            if(session.PixelDirty)
            {
                Safety.AssertMakerClosed(); TilesetCollisionRules.Validate(session.Pixel,session.TileSize);
                var bytes=Bytes(session.Pixel); await Write(document.ProjectPath,DraftPath,bytes,session.DraftHash);session.AcceptPixel(Hash(bytes));
            }
        }
        finally{session.Saving=false;}
    }
    private async Task SaveNative(TilesetWorkspaceDocument document,TilesetEditSession session)
    {
        Safety.AssertEditable(); var root=document.ProjectPath;
        if(Hash(await files.ReadAllBytesAsync(Path.Combine(root,"data/Tilesets.json")))!=session.NativeHash) throw new ExternalDocumentModificationException("Tilesets.json è cambiato fuori da Studio. Conserva il lavoro e riapri il documento.");
        var next=LightingJsonPatcher.Apply(session.NativeBytes,session.Native);
        var changes=new List<(string Path,byte[] Before,byte[] After)>{("data/Tilesets.json",session.NativeBytes,next)};
        // Flag edits do not change authored map geometry. Update only matching
        // source fingerprints, never conceal a previously stale map definition.
        var extended=await Optional(root,FusionMapRuntimeService.DataPath);
        if(extended is not null)
        {
            var db=JsonNode.Parse(extended)!.AsObject();var original=JsonNode.Parse(session.NativeBytes)!.AsArray();var changed=false;
            foreach(var entry in db["maps"]!.AsObject().Select(p=>p.Value!.AsObject()))
                foreach(var (key,value) in entry["sourceHashes"]!.AsObject().ToArray())
                {
                    var id=int.Parse(key); if(id>=session.Native.Count||id>=original.Count||session.Native[id] is not JsonObject current||original[id] is not JsonObject old) continue;
                    // A different sheet changes the authored map's source. Leave its
                    // fingerprint stale until the map is explicitly republished.
                    if (!JsonNode.DeepEquals(old["tilesetNames"], current["tilesetNames"])) continue;
                    var oldHash=FusionMapRuntimeService.SourceHash(old);var newHash=FusionMapRuntimeService.SourceHash(current);
                    if(oldHash==newHash)continue;
                    if(!string.Equals(value!.GetValue<string>(),oldHash,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Una mappa disegnata è già obsoleta. Rivalidala in Disegno prima di salvare questi flag.");
                    entry["sourceHashes"]![key]=newHash;changed=true;
                }
            if(changed)changes.Add((FusionMapRuntimeService.DataPath,extended,Bytes(db)));
        }
        var completed=new List<(string Path,byte[] Before,byte[] After)>();
        try{foreach(var change in changes){await Write(root,change.Path,change.After,Hash(change.Before));completed.Add(change);}}
        catch(Exception original)
        {
            foreach(var change in completed.AsEnumerable().Reverse())
                try{await Write(root,change.Path,change.Before,Hash(change.After));}
                catch(Exception rollback){throw new IOException("Salvataggio incompleto: una modifica esterna ha impedito il ripristino di "+change.Path+". Il lavoro resta in memoria.",new AggregateException(original,rollback));}
            throw;
        }
        session.AcceptNative(next);
    }
    public async Task PublishAsync(TilesetWorkspaceDocument document,TilesetEditSession session)
    {
        Safety.AssertEditable(); await SaveAsync(document,session);
        session.Saving=true;
        try
        {
            if(!await BridgeReadyAsync(document.ProjectPath))throw new InvalidOperationException("Installa o aggiorna il bridge prima di applicare Pixel-Free.");
            if(Hash(await files.ReadAllBytesAsync(Path.Combine(document.ProjectPath,"data/Tilesets.json")))!=session.NativeHash)throw new ExternalDocumentModificationException("Tilesets.json è cambiato: riapri l'editor prima di applicare.");
            foreach(var (id,value) in session.Pixel["tilesets"]!.AsObject())
                if(!JsonNode.DeepEquals(value!["sourceNames"],session.Set(int.Parse(id))["tilesetNames"]))throw new InvalidOperationException("Grafica cambiata nel tileset "+id+": confronta e riallinea prima di applicare.");
            var runtime=session.Pixel.DeepClone().AsObject();runtime["schema"]=TilesetCollisionRules.RuntimeSchema;runtime["draftHash"]=session.DraftHash;
            var bytes=Bytes(runtime);await Write(document.ProjectPath,RuntimePath,bytes,session.RuntimeHash);session.RuntimeHash=Hash(bytes);session.PublishedPixel=session.Pixel["tilesets"]!.ToJsonString();
        }
        finally{session.Saving=false;}
    }
    public async Task<string> RebasePixelAsync(TilesetWorkspaceDocument document,TilesetEditSession session,int tilesetId)
    {
        Safety.AssertEditable();if(session.Saving)throw new InvalidOperationException("Attendi il salvataggio.");
        if(Hash(await files.ReadAllBytesAsync(Path.Combine(document.ProjectPath,"data/Tilesets.json")))!=session.NativeHash)throw new ExternalDocumentModificationException("Le sorgenti sono cambiate durante il confronto: riapri Tilesets.");
        var path=$".ziap/tileset-collisions/backups/{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json";
        await Write(document.ProjectPath,path,Bytes(session.Pixel),null);session.RebasePixel(tilesetId);return path;
    }
    public async Task RevalidateAsync(TilesetWorkspaceDocument document,TilesetEditSession session)
    {
        Safety.AssertMakerClosed();var generation=Safety.Refresh().Generation;
        if(Hash(await files.ReadAllBytesAsync(Path.Combine(document.ProjectPath,"data/Tilesets.json")))!=session.NativeHash)throw new ExternalDocumentModificationException("Tilesets.json è cambiato: salva una copia della bozza Pixel-Free e riapri il documento. Le modifiche native restano in memoria.");
        await AssertTileSize(document.ProjectPath,session.TileSize);
        if(coordinator is not null)await coordinator.RevalidateAsync(document.ProjectPath,[]);
        Safety.CompleteValidation(generation);
    }
    public async Task<string> ExportRecoveryAsync(TilesetWorkspaceDocument document,TilesetEditSession session)
    {
        Safety.AssertMakerClosed();
        var path=$".ziap/tilesets/backups/{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json";
        await Write(document.ProjectPath,path,Bytes(new JsonObject{["schema"]="ziap.tilesets-recovery/v1",["sourceNativeHash"]=session.NativeHash,["native"]=session.Native.DeepClone(),["pixel"]=session.Pixel.DeepClone()}),null);
        return path;
    }
    private async Task<byte[]?> Optional(string root,string relative){var path=Path.Combine(root,relative);return files.FileExists(path)?await files.ReadAllBytesAsync(path):null;}
    private async Task AssertTileSize(string root,int expected){var system=JsonNode.Parse(await files.ReadAllBytesAsync(Path.Combine(root,"data/System.json")))!;if((system["tileSize"]?.GetValue<int>()??48)!=expected)throw new ExternalDocumentModificationException("La misura dei tile è cambiata. Crea una copia del lavoro e riapri Tilesets.");}
    private async Task Write(string root,string relative,byte[] bytes,string? hash)
    {
        if(writer is null)throw new InvalidOperationException("Writer Tilesets non disponibile.");
        var path=Path.Combine(root,relative);if(hash is null)await writer.WriteNewAsync(path,bytes);else await writer.WriteAsync(path,bytes,hash);
    }
    private static byte[] Bytes(JsonNode value){var bytes=JsonSerializer.SerializeToUtf8Bytes(value,new JsonSerializerOptions{WriteIndented=true});if(bytes.Length>32*1024*1024)throw new JsonException("Database troppo grande.");return bytes;}
}

public sealed record TilesetImageCatalog(string Directory, string[] Names, string? Warning = null);
