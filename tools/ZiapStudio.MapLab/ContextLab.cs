using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Lighting;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Collisions;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Lighting;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

internal static class ContextLab
{
    public static async Task RunAsync(string root, FileSystemService files)
    {
        var maker=new LabMaker();var coordinator=new ProjectWriteCoordinator(files,processMonitor:new RpgMakerProcessMonitor(maker));coordinator.OpenProject(root);
        var writer=new AtomicJsonFileWriter(files,coordinator);var registry=new RpgMakerPluginRegistryService(files);
        var project=new ZiapProject{Id="context-lab",Name="Context lab",ProjectType=KnownProjectTypes.RpgMakerMz,Path=root};
        DocumentDescriptor Descriptor(string scheme)=>new(){Id=new(scheme),DisplayName=scheme,Kind=DocumentKind.ProjectIntegration,ResourceId=new(scheme+"://workspace/")};
        var drawing=new MapDrawingWorkspaceService(files,writer,coordinator,new(maker,coordinator));var dw=await drawing.LoadAsync(project,Descriptor("mapdrawing"));var ds=await drawing.LoadDraftAsync(dw);
        var lighting=new LightingWorkspaceService(files,registry,writer,coordinator);var lw=await lighting.LoadAsync(project,Descriptor("lighting"));var lights=new Dictionary<int,LightingMapSession>();
        var collisions=new CollisionWorkspaceService(files,registry,writer);var cw=await collisions.LoadAsync(project,Descriptor("collisions"));var cs=await collisions.LoadDraftAsync(cw);
        var broker=new MapContextCoordinator();var contexts=new Dictionary<string,JsonObject>();var views=new Dictionary<string,JsonObject>{{"drawing",new(){["mapId"]=22}}};
        var selected=new Dictionary<string,int>();var active="";string? pendingTarget=null;var revision=0;
        var options=new JsonSerializerOptions(JsonSerializerDefaults.Web);MapMaterialLibrarySession? library=null;
        object DrawingState(int id)=>new{mapId=id,entry=id>0?ds.Entry(id):null,revision=ds.Revision,dirty=ds.IsDirty,canUndo=ds.CanUndo(id),canRedo=ds.CanRedo(id),canPublish=false,saving=false,error=ds.Error(id),safety=drawing.Safety.Refresh()};
        object CollisionState(int id)=>new{mapId=id,map=cs.Map(id),revision=cs.Revision,actors=cs.Working["actors"],dirty=cs.IsDirty,canUndo=cs.CanUndo(id),canRedo=cs.CanRedo(id),saving=false,runtimeInstalled=true,error=cs.IdentityError};
        string? line;while((line=await Console.In.ReadLineAsync()) is not null)
        {
            object? response=null;
            try
            {
                var m=JsonNode.Parse(line)!.AsObject();var tool=m["editor"]!.GetValue<string>();var type=m["type"]!.GetValue<string>();
                if(type=="mapNavigation")
                {
                    var navigation=new MapNavigationService(files,coordinator);var action=m["action"]?.GetValue<string>();
                    try{response=new{type,action,requestId=m["requestId"]?.GetValue<int>(),catalog=action=="load"?await navigation.LoadAsync(root):await navigation.SaveAsync(root,m,action=="delete")};}
                    catch(Exception e){response=new{type,action,requestId=m["requestId"]?.GetValue<int>(),error=e.Message};}
                }
                else if(type=="mapContextFocus")
                {
                    if(m["context"] is JsonObject observed){contexts[tool]=MapContextCoordinator.Normalize(observed);broker.Publish(root,observed);}
                    var id=m["mapId"]!.GetValue<int>();var focused=MapContextCoordinator.AtPoint(broker.ForMap(root,id),id,m["x"]!.GetValue<int>(),m["y"]!.GetValue<int>(),m["zoom"]!.GetValue<double>(),m["centerX"]?.GetValue<double>(),m["centerY"]?.GetValue<double>());contexts[tool]=focused;broker.Publish(root,focused);
                    response=new{type="mapContext",payload=new{revision=++revision,context=focused}};
                }
                else if(type=="regionRegistry")
                {
                    var regions=new RegionRegistryService(files,coordinator);var action=m["action"]?.GetValue<string>();
                    try{response=new{type,action,requestId=m["requestId"]?.GetValue<int>(),catalog=action=="load"?await regions.LoadAsync(root):await regions.SaveAsync(root,m,action=="remove")};}
                    catch(Exception e){response=new{type,action,requestId=m["requestId"]?.GetValue<int>(),error=e.Message};}
                }
                else if(type=="mapContext")contexts[tool]=MapContextCoordinator.Normalize(m["context"]!.AsObject());
                else if(type=="mapContextNavigate")
                {
                    if(m["viewState"] is JsonObject privateView)views[tool]=privateView.DeepClone().AsObject();
                    var context=broker.Publish(root,m["context"]!.AsObject());pendingTarget=m["target"]!.GetValue<string>();
                    response=new{type="contextNavigated",target=pendingTarget,payload=new{revision=++revision,context}};
                }
                else if(type=="viewState")views[tool]=m["state"]!.DeepClone().AsObject();
                else if(type=="ready")
                {
                    if(pendingTarget!=tool&&contexts.TryGetValue(active,out var source))broker.Publish(root,source);
                    active=tool;pendingTarget=null;var context=broker.Latest(root);var sharedContext=context is null?null:new{revision=++revision,context};var tools=new[]{"drawing","lighting","collisions","story"};
                    if(tool=="drawing"){library??=await drawing.Library.LoadAsync(root);response=new{type="bootstrap",workspace=dw,viewState=views.GetValueOrDefault(tool),sharedContext,contextTools=tools,library=drawing.Library.State(root,library,dw.Tilesets),safety=drawing.Safety.Refresh()};}
                    if(tool=="lighting")response=new{type="bootstrap",workspace=lw,viewState=views.GetValueOrDefault(tool),sharedContext,contextTools=tools};
                    if(tool=="collisions")response=new{type="bootstrap",workspace=cw,viewState=views.GetValueOrDefault(tool),sharedContext,contextTools=tools};
                }
                else if(type=="loadMap")
                {
                    var id=m["mapId"]!.GetValue<int>();selected[tool]=id;
                    if(tool=="drawing")response=new{type="map",requestId=m["requestId"]?.GetValue<int>(),data=await drawing.LoadMapAsync(dw,ds,id),state=DrawingState(id)};
                    if(tool=="collisions")response=new{type="map",requestId=m["requestId"]?.GetValue<int>(),data=await collisions.LoadMapAsync(cw,id),editing=CollisionState(id)};
                    if(tool=="lighting")
                    {
                        if(!lights.TryGetValue(id,out var map))lights[id]=map=await lighting.LoadMapAsync(lw,id);
                        response=new{type="map",mapId=id,map=map.WorkingState,hasMapDrawingData=files.FileExists(Path.Combine(root,FusionMapRuntimeService.DataPath)),sources=map.GetSources().Select(s=>new{s.Key,s.EventId,s.EventName,s.PageIndex,s.Tag,when=map.GetWhen(s.Key),actions=map.GetSourceActions(s.Key)}),commands=map.GetCommands(),tileRules=map.GetTileRules(),dirty=map.IsDirty,canUndo=map.CanUndo,canRedo=map.CanRedo};
                    }
                }
                else if(type=="edit"&&tool=="drawing")
                {
                    var id=selected[tool];ds.Apply(id,m["cells"]!.AsArray().Select(c=>new FusionMapCell(c![0]!.GetValue<int>(),c[1]!.GetValue<int>(),c[2]!.GetValue<int>(),c[3]!.GetValue<int>(),c[4]!.GetValue<int>())).ToArray(),dw.Tilesets,dw.TileSize,m["revision"]!.GetValue<int>());
                    response=new{type="ack",requestId=m["requestId"]?.GetValue<int>(),state=DrawingState(id)};
                }
            }
            catch(Exception e){response=new{type="hostError",message=e.Message};}
            Console.WriteLine(JsonSerializer.Serialize(response,options));
        }
    }
}
