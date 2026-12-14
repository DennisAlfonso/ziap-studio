using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

Console.InputEncoding = new System.Text.UTF8Encoding(false);
Console.OutputEncoding = new System.Text.UTF8Encoding(false);

if (!(args.Length==4&&args[0] is "publish" or "prepare-playtest" || args.Length==2&&args[0] is "copy-runtime" or "drawing-host" or "links-host" or "context-host"))
    throw new ArgumentException("publish <project> <mapId> <cells.json>, copy-runtime <project> oppure drawing-host <project>");
var root=Path.GetFullPath(args[1]);
var files=new FileSystemService();var coordinator=new ProjectWriteCoordinator(files);coordinator.OpenProject(root);
var studio=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
var plugin=await File.ReadAllBytesAsync(Path.Combine(studio,"src/ZiapStudio/Assets/MapRuntime/ZDP_FusionMaps.js"));
if(args[0]=="context-host") { await ContextLab.RunAsync(root,files);return; }
if(args[0]=="links-host")
{
    var maker=new LabMaker(); coordinator=new(files,processMonitor:new RpgMakerProcessMonitor(maker));coordinator.OpenProject(root);
    var service=new MapLinksService(files,coordinator);var doc=await service.LoadAsync(root,new(){Id=new("links-lab"),DisplayName="Collegamenti mappe",ResourceId=new("maplinks://workspace/")});
    MapReturnProposal? proposal=null;string? line;var options=new JsonSerializerOptions(JsonSerializerDefaults.Web);
    while((line=await Console.In.ReadLineAsync()) is not null)
    {
        object? response=null;
        try
        {
            var m=JsonNode.Parse(line)!.AsObject();var type=m["type"]?.GetValue<string>();
            if(type=="ready")response=new{type="catalog",catalog=doc.Catalog};
            if(type=="refresh"){proposal=null;doc=await service.LoadAsync(root,doc.Descriptor);response=new{type="catalog",catalog=doc.Catalog};}
            if(type=="map")response=new{type,mapId=m["mapId"]!.GetValue<int>(),map=await service.MapAsync(doc,m["mapId"]!.GetValue<int>())};
            if(type=="prepareReturn"){proposal=null;proposal=await service.PrepareReturnAsync(doc,m["linkId"]!.GetValue<string>(),m);response=new{type="proposal",proposal=new{token=proposal.Token,mapId=proposal.MapId,eventId=proposal.EventId,nativeEvent=proposal.Event}};}
            if(type=="commitReturn")
            {
                if(proposal is null||proposal.Token!=m["token"]?.GetValue<string>())throw new InvalidOperationException("Anteprima scaduta.");
                await service.CommitReturnAsync(doc,proposal);var created=new{mapId=proposal.MapId,eventId=proposal.EventId};proposal=null;doc=await service.LoadAsync(root,doc.Descriptor);response=new{type="created",created,catalog=doc.Catalog};
            }
            if(type=="testMaker"){maker.Running=m["running"]?.GetValue<bool>()==true;}
            if(type=="revalidate"){proposal=null;await service.RevalidateAsync(doc);response=new{type="validated"};}
            if(type=="openEvent")response=new{type="navigated",linkId=m["linkId"]?.GetValue<string>()};
        }
        catch(Exception e){response=new{type="error",message=e.Message};}
        Console.WriteLine(JsonSerializer.Serialize(response,options));
    }
    return;
}
if(args[0]=="prepare-playtest")
{
    var request=JsonNode.Parse(await File.ReadAllTextAsync(args[2]))!.AsObject();
    var scene=JsonSerializer.Deserialize<MapPlaytestScene>(await File.ReadAllTextAsync(args[3]),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    var path=await new MapPlaytestService().PrepareAsync(root,request,scene,Path.Combine(studio,"src/ZiapStudio/Assets"),Path.Combine(Path.GetDirectoryName(root)!,"playtest-sessions"));
    Console.WriteLine(path);return;
}
if(args[0]=="drawing-host")
{
    LabMaker? maker=null;
    if(Environment.GetEnvironmentVariable("ZIAP_MAP_DRAWING_FAKE_PROCESS")=="1")
    {
        if(!root.StartsWith(Path.Combine(studio,".codex-temp")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Fake process provider requires an isolated lab project.");
        maker=new();coordinator=new(files,processMonitor:new RpgMakerProcessMonitor(maker));coordinator.OpenProject(root);
    }
    var service=new MapDrawingWorkspaceService(files,new AtomicJsonFileWriter(files,coordinator),coordinator,maker is null?null:new(maker,coordinator));
    var workspace=await service.LoadAsync(new ZiapProject{Id="drawing-lab",Name="Drawing lab",Path=root,ProjectType=KnownProjectTypes.RpgMakerMz},
        new DocumentDescriptor{Id=new DocumentId("drawing-lab"),DisplayName="Disegno",Kind=DocumentKind.ProjectIntegration,ResourceId=new Uri("mapdrawing://workspace/")});
    var session=await service.LoadDraftAsync(workspace);var selected=0;var options=new JsonSerializerOptions(JsonSerializerDefaults.Web);
    MapMaterialLibrarySession? library=null;
    async Task<object> Library(bool reload=false){try{if(reload||library is null)library=await service.Library.LoadAsync(root);return service.Library.State(root,library,workspace.Tilesets);}catch(Exception e){library=null;return new{error=e.Message};}}
    object State()=>new{mapId=selected,entry=selected==0?null:session.Entry(selected),revision=session.Revision,dirty=session.IsDirty,
        canUndo=session.CanUndo(selected),canRedo=session.CanRedo(selected),canPublish=service.Safety.CanEditCached&&session.Working["maps"]!.AsObject().Count>0,saving=session.Saving,error=session.Error(selected),safety=service.Safety.Refresh()};
    string? line;while((line=await Console.In.ReadLineAsync()) is not null)
    {
        JsonObject? m=null;object? response=null;
        try
        {
            m=JsonNode.Parse(line)!.AsObject();var type=m["type"]?.GetValue<string>();
            if(type=="ready")response=new{type="bootstrap",workspace,library=await Library(),safety=service.Safety.Refresh()};
            if(type=="mapPlaytest")
            {
                try
                {
                    var playtest=new MapPlaytestService();var action=m["action"]!.GetValue<string>();
                    if(action=="load")response=new{type,action,catalog=await playtest.LoadAsync(root)};
                    else if(action is "save" or "delete")response=new{type,action,catalog=await playtest.SavePresetAsync(root,m,action=="delete")};
                    else if(action=="launch")
                    {
                        if(m["mapId"]!.GetValue<int>()!=selected)throw new InvalidOperationException("Mappa non corrente.");
                        var current=await service.LoadMapAsync(workspace,session,selected);
                        if(current.Error is not null)throw new InvalidOperationException(current.Error);
                        var mapsPath=Path.Combine(root,FusionMapRuntimeService.DataPath);
                        var maps=File.Exists(mapsPath)?JsonNode.Parse(await File.ReadAllTextAsync(mapsPath))!.AsObject():new JsonObject{["schema"]=FusionMapRuntimeService.Schema,["maps"]=new JsonObject()};
                        maps["maps"]![selected.ToString()]=session.Entry(selected).DeepClone();
                        var path=await playtest.PrepareAsync(root,m,new(selected,current.Map,maps),Path.Combine(studio,"src/ZiapStudio/Assets"),Path.Combine(Path.GetDirectoryName(root)!,"playtest-sessions"));
                        response=new{type,action,folder=Path.GetDirectoryName(path)};
                    }
                }
                catch(Exception e){response=new{type="mapPlaytest",error=e.Message};}
            }
            if(type=="mapNavigation")
            {
                var navigation=new MapNavigationService(files,coordinator);var action=m["action"]?.GetValue<string>();
                try{response=new{type,action,requestId=m["requestId"]?.GetValue<int>(),catalog=action=="load"?await navigation.LoadAsync(root):await navigation.SaveAsync(root,m,action=="delete")};}
                catch(Exception e){response=new{type,action,requestId=m["requestId"]?.GetValue<int>(),error=e.Message};}
            }
            if(type=="libraryReload")response=new{type="library",library=await Library(true)};
            if(type=="libraryEdit")
            {
                try{if(library is null)throw new InvalidOperationException("Ricarica la biblioteca.");await service.Library.MutateAsync(root,library,m,workspace.Tilesets);response=new{type="library",library=await Library()};}
                catch(Exception e){response=new{type="libraryError",message=e.Message};}
            }
            if(type=="testMaker"){if(maker is null)throw new InvalidOperationException("Fake provider not enabled.");maker.Running=m["running"]?.GetValue<bool>()==true;maker.Failure=m["failure"]?.GetValue<bool>()==true;service.Safety.Refresh();response=new{type="editing",state=State()};}
            if(type=="revalidate"){await service.RevalidateAsync(workspace,session);response=new{type="revalidated",state=State()};}
            if(type=="loadMap"){var id=m["mapId"]!.GetValue<int>();var data=await service.LoadMapAsync(workspace,session,id);selected=id;response=new{type="map",requestId=m["requestId"]?.GetValue<int>(),data,state=State()};}
            if(type=="edit"){var edits=m["cells"]!.AsArray().Select(c=>new FusionMapCell(c![0]!.GetValue<int>(),c[1]!.GetValue<int>(),c[2]!.GetValue<int>(),c[3]!.GetValue<int>(),c[4]!.GetValue<int>())).ToArray();session.Apply(selected,edits,workspace.Tilesets,workspace.TileSize,m["revision"]!.GetValue<int>());response=new{type="ack",requestId=m["requestId"]?.GetValue<int>(),state=State()};}
            if(type=="restoreOriginal"){var a=m["area"]!;session.RestoreOriginal(selected,a["x"]!.GetValue<int>(),a["y"]!.GetValue<int>(),a["width"]!.GetValue<int>(),a["height"]!.GetValue<int>(),m["layers"]!.AsArray().Select(n=>n!.GetValue<int>()).ToArray(),workspace.Tilesets,workspace.TileSize,m["revision"]!.GetValue<int>());response=new{type="ack",requestId=m["requestId"]?.GetValue<int>(),state=State()};}
            if(type is "undo" or "redo"){if(type=="undo")session.Undo(selected,workspace.Tilesets,workspace.TileSize);else session.Redo(selected,workspace.Tilesets,workspace.TileSize);response=new{type="editing",state=State()};}
            if(type is "save" or "publish"){var saved=await service.SaveAsync(workspace,session);var result=type=="publish"&&saved.Status is DocumentSaveStatus.Saved or DocumentSaveStatus.NoChanges?await service.PublishAsync(workspace,session,plugin):saved;response=new{type="result",message=result.Message??"Bozza salvata.",status=result.Status.ToString(),state=State(),comparison=selected>0?session.Comparison(selected,workspace.Tilesets,workspace.TileSize):null};}
        }
        catch(Exception e){response=new{type="hostError",requestId=m?["requestId"]?.GetValue<int>(),message=e.Message,state=State()};}
        Console.WriteLine(JsonSerializer.Serialize(response,options));
    }
    return;
}
if(args[0]=="copy-runtime")
{
    var target=Path.Combine(root,"js/plugins/"+FusionMapRuntimeService.PluginName+".js");
    var old=File.Exists(target)?await File.ReadAllBytesAsync(target):null;
    await coordinator.WriteAsync(new(){ProjectRoot=root,TargetPath=target,Operation=old is null?ProjectWriteOperation.CreateNew:ProjectWriteOperation.ReplaceExisting,
        ExpectedContentHash=old is null?null:Convert.ToHexString(SHA256.HashData(old)),Contents=plugin,ValidateJson=false});
    Console.WriteLine(target);return;
}
var cells=JsonSerializer.Deserialize<List<FusionMapCell>>(await File.ReadAllTextAsync(args[3]),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new JsonException("Celle mancanti.");
await new FusionMapRuntimeService(files,coordinator).PublishAsync(root,int.Parse(args[2]),cells,plugin);
Console.WriteLine(JsonSerializer.Serialize(new{project=root,mapId=int.Parse(args[2]),cells=cells.Count,data=FusionMapRuntimeService.DataPath}));

sealed class LabMaker : IRpgMakerProcessProvider
{
    public bool Running,Failure;
    public bool IsRpgMakerRunning()=>Failure?throw new UnauthorizedAccessException("Process check unavailable in test"):Running;
}
