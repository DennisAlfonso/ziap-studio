using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Tilesets;

var root=Path.GetFullPath(args[0]);
if(!root.Contains(Path.DirectorySeparatorChar+".codex-temp"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Il lab scrive solo su una copia isolata .codex-temp.");
var json=new JsonSerializerOptions(JsonSerializerDefaults.Web);var files=new FileSystemService();var maker=new Maker();var monitor=new RpgMakerProcessMonitor(maker);var coordinator=new ProjectWriteCoordinator(files,processMonitor:monitor);coordinator.OpenProject(root);
var safety=new MapDrawingSafetyGuard(maker,coordinator,"Tilesets");var service=new TilesetWorkspaceService(files,new AtomicJsonFileWriter(files,coordinator),coordinator,safety);
var doc=new TilesetWorkspaceDocument{Descriptor=new(){Id=new("tilesets-lab"),DisplayName="Tilesets",ResourceId=new("rpgmaker://database/tilesets")},ProjectPath=root};
var session=await service.LoadAsync(doc);var mode="native";JsonObject? view=null;
async Task<object> State()=>new{native=session.Native,pixel=session.Pixel,tileSize=session.TileSize,revision=session.Revision,mode,
    dirty=session.NativeDirty||session.PixelDirty,nativeDirty=session.NativeDirty,pixelDirty=session.PixelDirty,pixelDraftSaved=session.DraftHash is not null,pixelPublished=session.PixelPublished,canUndo=session.CanUndo(mode),canRedo=session.CanRedo(mode),saving=session.Saving,bridgeReady=await service.BridgeReadyAsync(root),images=service.Images(root),safety=safety.Refresh()};
while(await Console.In.ReadLineAsync() is{} line)
{
    try
    {
        var m=JsonNode.Parse(line)!;var type=m["type"]!.GetValue<string>();object? response=null;
        if(type=="ready")response=new{type="bootstrap",state=await State(),usage=await service.UsageAsync(root),system=await service.SystemAsync(root),viewState=view};
        else if(type=="viewState"){view=m["state"]!.DeepClone().AsObject();}
        else
        {
            if(type=="mode")mode=TilesetEditSession.Mode(m["mode"]!.GetValue<string>());
            if(type=="testMaker"){maker.Running=m["running"]!.GetValue<bool>();safety.Refresh();}
            if(type=="reopen")session=await service.LoadAsync(doc);
            if(type is "flags" or "pixel" or "undo" or "redo" or "addTileset" or "tileset")safety.AssertEditable();
            int? added=null;
            if(type=="addTileset"){added=session.AddTileset(m["revision"]!.GetValue<int>());mode="native";}
            if(type=="tileset"){session.UpdateTileset(m["tilesetId"]!.GetValue<int>(),m["changes"]!.AsObject(),m["revision"]!.GetValue<int>());mode="native";}
            if(type=="flags")session.ApplyFlags(JsonSerializer.Deserialize<TilesetFlagEdit[]>(m["changes"]!.ToJsonString(),json)!,m["revision"]!.GetValue<int>());
            if(type=="pixel")session.ApplyPixel(m["tilesetId"]!.GetValue<int>(),m["changes"]!.AsObject(),m["revision"]!.GetValue<int>());
            if(type is "undo" or "redo")session.MoveHistory(mode,type=="redo");
            if(type=="save")await service.SaveAsync(doc,session);
            if(type=="publish")await service.PublishAsync(doc,session);
            if(type=="revalidate")await service.RevalidateAsync(doc,session);
            if(type=="rebase")await service.RebasePixelAsync(doc,session,m["tilesetId"]!.GetValue<int>());
            if(type=="export")await service.ExportRecoveryAsync(doc,session);
            if(type=="install")await service.InstallBridgeAsync(doc,session,await File.ReadAllBytesAsync(args[1]));
            response=new{type=added is not null?"tilesetAdded":type=="tileset"?"tilesetUpdated":type=="refreshImages"?"imagesRefreshed":type is "save" or "publish"?"result":"ack",tilesetId=added,ok=true,message=type=="save"?"Modifiche salvate.":type=="publish"?"Pixel-Free applicato.":"",state=await State()};
        }
        Console.WriteLine(JsonSerializer.Serialize(response,json));
    }
    catch(Exception e){Console.WriteLine(JsonSerializer.Serialize(new{type="error",message=e.ToString(),state=await State()},json));}
}
sealed class Maker:IRpgMakerProcessProvider{public bool Running;public bool IsRpgMakerRunning()=>Running;}
