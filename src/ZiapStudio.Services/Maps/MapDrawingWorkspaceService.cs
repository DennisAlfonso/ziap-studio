using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

public sealed class MapDrawingWorkspaceService(FileSystemService files,AtomicJsonFileWriter? writer=null,ProjectWriteCoordinator? coordinator=null,MapDrawingSafetyGuard? safety=null)
{
    public MapDrawingSafetyGuard Safety {get;}=safety??new(coordinator:coordinator);
    public MapPrefabService Prefabs => new(files,writer,coordinator,Safety);
    public PsychicResonanceCatalogService Psychic => new(files,writer,coordinator,Safety);
    public IReadOnlyList<string> CharacterSheets(string root)
    {
        var folder = System.IO.Path.Combine(root, "img", "characters");
        return System.IO.Directory.Exists(folder) ? System.IO.Directory.EnumerateFiles(folder, "*.png*").Select(f => System.IO.Path.GetFileName(f).Split('.')[0]).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList() : [];
    }
    private MapMaterialLibraryService? _library;
    public MapMaterialLibraryService Library => _library ??= new(files,writer,coordinator,Safety);
    private static readonly string[] EngineFiles=["js/plugins.js","js/libs/pixi.js",..new[]{"core","managers","objects","scenes","sprites","windows"}.Select(n=>$"js/rmmz_{n}.js")];
    public async Task<MapDrawingWorkspaceDocument> LoadAsync(ZiapProject project,DocumentDescriptor descriptor,CancellationToken token=default)
    {
        Safety.AssertMakerClosed();
        var tilesets=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(project.Path,"data/Tilesets.json"),token))!.AsArray();
        var infos=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(project.Path,"data/MapInfos.json"),token))!.AsArray();
        var system=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(project.Path,"data/System.json"),token))!;
        var maps=infos.OfType<JsonObject>().Select(m=>new MapDrawingMapInfo(m["id"]!.GetValue<int>(),m["name"]?.GetValue<string>()??"Mappa",m["parentId"]?.GetValue<int>()??0,m["order"]?.GetValue<int>()??0,
            files.FileExists(Path.Combine(project.Path,$"data/Map{m["id"]!.GetValue<int>():000}.json")))).OrderBy(m=>m.Order).ThenBy(m=>m.Id).ToArray();
        Safety.AssertMakerClosed();
        return new(){Descriptor=descriptor,ProjectPath=project.Path,Maps=maps,Tilesets=tilesets,TileSize=system["tileSize"]?.GetValue<int>()??48};
    }
    public async Task<MapDrawingSession> LoadDraftAsync(MapDrawingWorkspaceDocument workspace)
    {
        Safety.AssertEditable();
        var path=Path.Combine(workspace.ProjectPath,MapDrawingSession.RelativePath);var runtime=Path.Combine(workspace.ProjectPath,FusionMapRuntimeService.DataPath);
        var bytes=files.FileExists(path)?await files.ReadAllBytesAsync(path):null;
        var published=files.FileExists(runtime)?await files.ReadAllBytesAsync(runtime):null;
        if(bytes?.Length>32*1024*1024||published?.Length>32*1024*1024)throw new JsonException("Database mappe troppo grande.");
        var root=bytes is null?new JsonObject{["schema"]=MapDrawingSession.Schema,["maps"]=published is null?new JsonObject():JsonNode.Parse(published)!["maps"]!.DeepClone()}:JsonNode.Parse(bytes)!.AsObject();
        if(root["schema"]?.GetValue<string>()!=MapDrawingSession.Schema||root["maps"] is not JsonObject)throw new JsonException("Formato della bozza mappe non supportato.");
        if(root["maps"]!.AsObject().Count>1000)throw new JsonException("Troppe mappe nella bozza.");
        foreach(var (id,node) in root["maps"]!.AsObject())
        {
            if(!int.TryParse(id,out var mapId)||mapId is <1 or >9999||node is not JsonObject entry||entry["cells"] is not JsonArray list||list.Count>256*256*4)throw new JsonException("Mappa non valida nella bozza.");
            foreach(var cell in list)if(cell is not JsonArray{Count:5} array||array.Any(v=>v is not JsonValue value||!value.TryGetValue<int>(out _)))throw new JsonException("Cella non valida nella bozza.");
        }
        var session=new MapDrawingSession(root,bytes is null?null:Hash(bytes),published is null?null:Hash(published),Safety);
        session.CaptureApplied(published);
        await AssertCatalog(workspace);
        session.SourceSystem=SystemIdentity(JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(workspace.ProjectPath,"data/System.json")))!.AsObject());
        foreach(var relative in EngineFiles)session.SafetyFiles[relative]=await FileHash(workspace.ProjectPath,relative);
        Safety.AssertEditable();return session;
    }
    public async Task<MapDrawingMapData> LoadMapAsync(MapDrawingWorkspaceDocument w,MapDrawingSession session,int id)
    {
        session.Safety.AssertEditable();
        if(!w.Maps.Any(m=>m.Id==id&&m.Exists))throw new InvalidOperationException("Mappa non disponibile.");
        var map=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,$"data/Map{id:000}.json")))!.AsObject();
        session.Safety.AssertEditable();
        session.Open(id,map,w.Tilesets,w.TileSize);
        return new(id,session.Native(id),session.Entry(id),session.Revision,session.Error(id),session.Comparison(id,w.Tilesets,w.TileSize));
    }
    /// <summary>Unblocks a map whose sources changed, after copying its previous entry aside.</summary>
    public async Task<string> RealignAsync(MapDrawingWorkspaceDocument w,MapDrawingSession session,int id,bool keep)
    {
        session.Safety.AssertEditable();
        if(coordinator is null)throw new InvalidOperationException("Salvataggio protetto non configurato.");
        await AssertCatalog(w);
        var map=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,$"data/Map{id:000}.json")))!.AsObject();
        var backup=$".ziap/backups/maps/{DateTime.Now:yyyyMMdd-HHmmss-fff}-mappa{id:000}.json";
        await coordinator.WriteAsync(new(){ProjectRoot=w.ProjectPath,TargetPath=Path.Combine(w.ProjectPath,backup),Operation=ProjectWriteOperation.CreateNew,
            Contents=JsonSerializer.SerializeToUtf8Bytes(session.Entry(id),new JsonSerializerOptions{WriteIndented=true}),BeforeCommitCheck=session.Safety.AssertMakerClosed});
        var dropped=session.Realign(id,map,w.Tilesets,w.TileSize,keep);
        var done=keep?"Disegno riallineato alle sorgenti attuali":"Disegno scartato";
        var lost=dropped>0?$" {dropped} tile non erano più validi e sono stati tolti.":"";
        return $"{done}.{lost} Copia precedente in {backup}. Controlla la mappa, poi salva la bozza.";
    }
    public async Task<DocumentSaveResult> SaveAsync(MapDrawingWorkspaceDocument w,MapDrawingSession session)
    {
        if(session.Saving)return new(){Status=DocumentSaveStatus.Failed,Message="Salvataggio già in corso."};
        if(!session.IsDirty)return new(){Status=DocumentSaveStatus.NoChanges};
        session.Saving=true;
        try
        {
            session.Safety.AssertMakerClosed();
            // A local draft remains preservable even if MZ changed its sources.
            // Live source identity is required for publication, not for saving work.
            if(writer is null||coordinator is null)throw new InvalidOperationException("Salvataggio protetto non configurato.");
            var bytes=JsonSerializer.SerializeToUtf8Bytes(session.Working,new JsonSerializerOptions{WriteIndented=true});
            if(bytes.Length>32*1024*1024)throw new JsonException("Bozza troppo grande.");
            var path=Path.Combine(w.ProjectPath,MapDrawingSession.RelativePath);
            await coordinator.WriteAsync(new(){ProjectRoot=w.ProjectPath,TargetPath=path,Contents=bytes,
                Operation=session.DraftHash is null?ProjectWriteOperation.CreateNew:ProjectWriteOperation.ReplaceExisting,
                ExpectedContentHash=session.DraftHash,BeforeCommitCheck=session.Safety.AssertMakerClosed});
            session.AcceptSaved(Hash(bytes));return new(){Status=DocumentSaveStatus.Saved};
        }
        catch(Exception e)when(e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException)
        {return new(){Status=e is ProjectWriteException{Failure:ProjectWriteFailure.ExternalModification} or ExternalDocumentModificationException?DocumentSaveStatus.ExternalModification:DocumentSaveStatus.Failed,Message=e.Message,Exception=e};}
        finally{session.Saving=false;}
    }
    public async Task<DocumentSaveResult> PublishAsync(MapDrawingWorkspaceDocument w,MapDrawingSession session,byte[] plugin)
    {
        if(session.Working["maps"]!.AsObject().Count==0)return new(){Status=DocumentSaveStatus.ValidationFailed,Message="Non ci sono mappe disegnate da applicare nel gioco."};
        if(session.IsDirty)return new(){Status=DocumentSaveStatus.ValidationFailed,Message="Salva la bozza prima di applicarla nel gioco."};
        if(session.Saving)return new(){Status=DocumentSaveStatus.Failed,Message="Pubblicazione già in corso."};
        session.Saving=true;
        try
        {
            session.Safety.AssertEditable();
            if(coordinator is null)throw new InvalidOperationException("Pubblicazione non configurata.");
            await ValidateSources(w,session);
            var path=Path.Combine(w.ProjectPath,FusionMapRuntimeService.DataPath);
            var current=files.FileExists(path)?Hash(await files.ReadAllBytesAsync(path)):null;
            if(current!=session.RuntimeHash)throw new IOException("Le mappe pubblicate sono cambiate fuori da questa sessione. Riapri Disegno prima di pubblicare.");
            var runtime=new FusionMapRuntimeService(files,coordinator,session.Safety);
            // The whole draft is validated: maps sharing a changed tileset are published against each other.
            var pending=session.Working["maps"]!.AsObject().ToDictionary(p=>p.Key,p=>p.Value!.AsObject());
            foreach(var (id,node) in session.Working["maps"]!.AsObject())
            {
                await runtime.PublishAsync(w.ProjectPath,int.Parse(id),MapDrawingSession.ReadCells(node!.AsObject()),plugin,session.RuntimeHash,true,node.AsObject(),pending);
                var applied=await files.ReadAllBytesAsync(path);session.RuntimeHash=Hash(applied);session.CaptureApplied(applied);
            }
            session.SafetyFiles["js/plugins.js"]=await FileHash(w.ProjectPath,"js/plugins.js");
            return new(){Status=DocumentSaveStatus.Saved,Message="Disegno applicato. Riavvia il playtest per vedere le modifiche."};
        }
        catch(Exception e)when(e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException)
        {return new(){Status=DocumentSaveStatus.Failed,Message=e.Message,Exception=e};}
        finally{session.Saving=false;}
    }
    public async Task RevalidateAsync(MapDrawingWorkspaceDocument w,MapDrawingSession session)
    {
        if(session.Saving)throw new InvalidOperationException("Attendi la fine del salvataggio.");
        session.Safety.RequireValidation();session.Safety.AssertMakerClosed();var generation=session.Safety.Refresh().Generation;
        await AssertCatalog(w);
        var system=SystemIdentity(JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,"data/System.json")))!.AsObject());
        if(!JsonNode.DeepEquals(system,session.SourceSystem))throw new IOException("Le impostazioni del progetto sono cambiate. Salva la bozza e riapri Disegno.");
        foreach(var (relative,hash) in session.SafetyFiles)
            if(await FileHash(w.ProjectPath,relative)!=hash)throw new IOException(relative+" è cambiato. Salva la bozza e riapri Disegno.");
        if(await FileHash(w.ProjectPath,MapDrawingSession.RelativePath)!=(session.DraftHash??"")||
            await FileHash(w.ProjectPath,FusionMapRuntimeService.DataPath)!=(session.RuntimeHash??""))throw new IOException("Bozza o mappe pubblicate cambiate esternamente. Il lavoro in memoria è conservato.");
        await ValidateSources(w,session);
        // Event-only edits are independent: refresh their snapshot, preserving tile history.
        foreach(var id in session.LoadedMaps.ToArray())
        {
            var map=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,$"data/Map{id:000}.json")))!.AsObject();
            session.Open(id,map,w.Tilesets,w.TileSize);
            if(session.Error(id) is{} error)throw new IOException(error);
        }
        if(coordinator is not null)await coordinator.RevalidateAsync(w.ProjectPath,[]);
        session.Safety.CompleteValidation(generation);
    }
    private async Task AssertCatalog(MapDrawingWorkspaceDocument w)
    {
        var live=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,"data/Tilesets.json")))!;
        if(!JsonNode.DeepEquals(live,w.Tilesets))throw new IOException("Il catalogo dei tileset è cambiato. Salva la bozza e riapri Disegno.");
        var system=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,"data/System.json")))!;
        if((system["tileSize"]?.GetValue<int>()??48)!=w.TileSize)throw new IOException("La dimensione dei tile è cambiata. Salva la bozza e riapri Disegno.");
        var infos=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,"data/MapInfos.json")))!.AsArray();
        var maps=infos.OfType<JsonObject>().Select(m=>new MapDrawingMapInfo(m["id"]!.GetValue<int>(),m["name"]?.GetValue<string>()??"Mappa",m["parentId"]?.GetValue<int>()??0,m["order"]?.GetValue<int>()??0,
            files.FileExists(Path.Combine(w.ProjectPath,$"data/Map{m["id"]!.GetValue<int>():000}.json")))).OrderBy(m=>m.Order).ThenBy(m=>m.Id);
        if(!maps.SequenceEqual(w.Maps))throw new IOException("L'albero delle mappe è cambiato. Salva la bozza e riapri Disegno.");
    }
    private async Task<string> FileHash(string root,string relative)=>files.FileExists(Path.Combine(root,relative))?Hash(await files.ReadAllBytesAsync(Path.Combine(root,relative))):"";
    private static JsonObject SystemIdentity(JsonObject system){var result=system.DeepClone().AsObject();result.Remove("versionId");result.Remove("editMapId");return result;}
    private async Task ValidateSources(MapDrawingWorkspaceDocument w,MapDrawingSession session)
    {
        var tilesets=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,"data/Tilesets.json")))!.AsArray();
        var system=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,"data/System.json")))!;
        var tileSize=system["tileSize"]?.GetValue<int>()??48;var empty=new List<(string Id,JsonObject Entry)>();
        foreach(var (id,node) in session.Working["maps"]!.AsObject())
        {
            var original=node!.AsObject();var map=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(w.ProjectPath,$"data/Map{int.Parse(id):000}.json")))!.AsObject();
            if(MapDrawingSession.Changes(original,map,tilesets,tileSize) is not{} changes)continue;
            if(MapDrawingSession.ReadCells(original).Length>0)throw new IOException($"Map{int.Parse(id):000}: fuori da Disegno {changes}. Apri la mappa e scegli «Riallinea il disegno» o «Scarta».");
            empty.Add((id,FusionMapRuntimeService.Compile(map,tilesets,tileSize,[])));
        }
        foreach(var (id,entry) in empty)session.Working["maps"]![id]=entry;
    }
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
}
