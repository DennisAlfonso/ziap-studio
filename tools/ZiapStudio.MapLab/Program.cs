using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

if (!(args.Length==4&&args[0]=="publish" || args.Length==2&&args[0] is "copy-runtime" or "drawing-host"))
    throw new ArgumentException("publish <project> <mapId> <cells.json>, copy-runtime <project> oppure drawing-host <project>");
var root=Path.GetFullPath(args[1]);
var files=new FileSystemService();var coordinator=new ProjectWriteCoordinator(files);coordinator.OpenProject(root);
var studio=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
var plugin=await File.ReadAllBytesAsync(Path.Combine(studio,"src/ZiapStudio/Assets/MapRuntime/ZDP_FusionMaps.js"));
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
    object State()=>new{mapId=selected,entry=selected==0?null:session.Entry(selected),revision=session.Revision,dirty=session.IsDirty,
        canUndo=session.CanUndo(selected),canRedo=session.CanRedo(selected),canPublish=service.Safety.CanEditCached&&session.Working["maps"]!.AsObject().Count>0,saving=session.Saving,error=session.Error(selected),safety=service.Safety.Refresh()};
    string? line;while((line=await Console.In.ReadLineAsync()) is not null)
    {
        JsonObject? m=null;object? response=null;
        try
        {
            m=JsonNode.Parse(line)!.AsObject();var type=m["type"]?.GetValue<string>();
            if(type=="ready")response=new{type="bootstrap",workspace,safety=service.Safety.Refresh()};
            if(type=="testMaker"){if(maker is null)throw new InvalidOperationException("Fake provider not enabled.");maker.Running=m["running"]?.GetValue<bool>()==true;maker.Failure=m["failure"]?.GetValue<bool>()==true;service.Safety.Refresh();response=new{type="editing",state=State()};}
            if(type=="revalidate"){await service.RevalidateAsync(workspace,session);response=new{type="revalidated",state=State()};}
            if(type=="loadMap"){var id=m["mapId"]!.GetValue<int>();var data=await service.LoadMapAsync(workspace,session,id);selected=id;response=new{type="map",requestId=m["requestId"]?.GetValue<int>(),data,state=State()};}
            if(type=="edit"){var edits=m["cells"]!.AsArray().Select(c=>new FusionMapCell(c![0]!.GetValue<int>(),c[1]!.GetValue<int>(),c[2]!.GetValue<int>(),c[3]!.GetValue<int>(),c[4]!.GetValue<int>())).ToArray();session.Apply(selected,edits,workspace.Tilesets,workspace.TileSize,m["revision"]!.GetValue<int>());response=new{type="ack",requestId=m["requestId"]?.GetValue<int>(),state=State()};}
            if(type is "undo" or "redo"){if(type=="undo")session.Undo(selected,workspace.Tilesets,workspace.TileSize);else session.Redo(selected,workspace.Tilesets,workspace.TileSize);response=new{type="editing",state=State()};}
            if(type is "save" or "publish"){var saved=await service.SaveAsync(workspace,session);var result=type=="publish"&&saved.Status is DocumentSaveStatus.Saved or DocumentSaveStatus.NoChanges?await service.PublishAsync(workspace,session,plugin):saved;response=new{type="result",message=result.Message??"Bozza salvata.",status=result.Status.ToString(),state=State()};}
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
