using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class MapDrawingViewModelTests
{
    [Fact]
    public async Task DrawingTabTracksDirtyHeaderGlobalUndoRedoAndSave()
    {
        var root=Path.Combine(Path.GetTempPath(),"ziap-drawing-vm-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(root,"data"));
        try
        {
            var source=new JsonObject{["id"]=1,["name"]="Floor",["tilesetNames"]=new JsonArray("A1","A2","A3","A4","A5","B","C","D","E"),
                ["flags"]=new JsonArray(Enumerable.Repeat(16,8192).Select(n=>(JsonNode?)JsonValue.Create(n)).ToArray())};
            await File.WriteAllTextAsync(Path.Combine(root,"data/Tilesets.json"),new JsonArray(null,source).ToJsonString());
            await File.WriteAllTextAsync(Path.Combine(root,"data/System.json"),"{\"tileSize\":48}");await File.WriteAllTextAsync(Path.Combine(root,"data/MapInfos.json"),"[null,{\"id\":1,\"name\":\"Lab\"}]");
            await File.WriteAllTextAsync(Path.Combine(root,"data/Map001.json"),"{\"width\":1,\"height\":1,\"tilesetId\":1,\"data\":[0,0,0,0,0,0],\"events\":[null]}");
            Directory.CreateDirectory(Path.Combine(root,"js"));await File.WriteAllTextAsync(Path.Combine(root,"js/plugins.js"),"var $plugins=[];");
            var maker=new FakeMaker();var files=new FileSystemService();var coordinator=new ProjectWriteCoordinator(files,processMonitor:new RpgMakerProcessMonitor(maker));coordinator.OpenProject(root);var service=new MapDrawingWorkspaceService(files,new AtomicJsonFileWriter(files,coordinator),coordinator,new(maker,coordinator));
            var doc=await service.LoadAsync(new ZiapProject{Id="vm",Name="Lab",Path=root,ProjectType=KnownProjectTypes.RpgMakerMz},
                new DocumentDescriptor{Id=new DocumentId("drawing-vm"),DisplayName="Disegno",Kind=DocumentKind.ProjectIntegration,ResourceId=new Uri("mapdrawing://workspace/")});
            var model=new MapDrawingDocumentViewModel(doc,service);var tab=DocumentTabViewModel.CreateMapDrawing(doc,model);await model.LoadMapAsync(1);
            Assert.True(tab.IsMapDrawing);Assert.False(tab.IsDirty);Assert.False(tab.CanUndo);
            model.Apply(1,[new(0,0,2,1,1)],0);Assert.True(tab.IsDirty);Assert.Equal("Disegno *",tab.Header);Assert.True(tab.CanUndo);
            var preview = await model.PlaytestSceneAsync(1);
            Assert.True(model.IsDirty); Assert.Single(preview.Maps!["maps"]!["1"]!["cells"]!.AsArray());
            Assert.False(File.Exists(Path.Combine(root,FusionMapRuntimeService.DataPath))); // no publication required
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.PlaytestSceneAsync(2));
            // The global Undo command must remain safe even before the UI timer has polled.
            maker.Running=true;Assert.False(model.Undo());Assert.True(model.IsDirty);Assert.False(tab.CanUndo);
            Assert.Equal(DocumentSaveStatus.Failed,(await model.SaveAsync()).Status);
            maker.Running=false;Assert.True(model.RefreshSafety().Blocked);Assert.False(tab.CanUndo);
            await model.RevalidateAsync();Assert.True(tab.CanUndo);
            Assert.True(model.Undo());Assert.False(tab.IsDirty);Assert.True(tab.CanRedo);Assert.True(model.Redo());
            Assert.Equal(DocumentSaveStatus.Saved,(await model.SaveAsync()).Status);Assert.False(tab.IsDirty);Assert.Equal("Disegno",tab.Header);
            Assert.True(File.Exists(Path.Combine(root,MapDrawingSession.RelativePath)));
            // Production MainPage.SaveDocumentAsync returns null for a clean tab.
            // Save -> Apply used to silently stop here while the view reported success.
            var saves=0;model.SaveHandler=()=>{saves++;return Task.FromResult<DocumentSaveResult?>(null);};
            Assert.Equal(DocumentSaveStatus.Saved,(await model.PublishAsync()).Status);Assert.Equal(0,saves);
            var runtimePath=Path.Combine(root,FusionMapRuntimeService.DataPath);var published=await File.ReadAllTextAsync(runtimePath);
            Assert.Single(JsonNode.Parse(published)!["maps"]!["1"]!["cells"]!.AsArray());
            var registry=await File.ReadAllTextAsync(Path.Combine(root,"js/plugins.js"));Assert.Contains(FusionMapRuntimeService.PluginName,registry);
            Assert.Equal(DocumentSaveStatus.Saved,(await model.PublishAsync()).Status);Assert.Equal(0,saves);
            var current=await model.LoadMapAsync(1);model.Apply(1,[new(0,0,2,1,2)],current.Revision);
            var declined=await model.PublishAsync();Assert.Equal(DocumentSaveStatus.Failed,declined.Status);Assert.Contains("non è stata salvata",declined.Message);Assert.Equal(1,saves);
            Assert.True(model.IsDirty);Assert.Equal(published,await File.ReadAllTextAsync(runtimePath));
            var unopened=new MapDrawingDocumentViewModel(doc,service);Assert.Equal(DocumentSaveStatus.ValidationFailed,(await unopened.PublishAsync()).Status);
        }
        finally
        {
            var resolved=Path.GetFullPath(root);var temp=Path.GetFullPath(Path.GetTempPath());
            if(!resolved.StartsWith(temp,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(resolved).StartsWith("ziap-drawing-vm-",StringComparison.Ordinal))throw new IOException("Unexpected test directory.");
            Directory.Delete(resolved,true);
        }
    }
    private sealed class FakeMaker : IRpgMakerProcessProvider
    {
        public bool Running;
        public bool IsRpgMakerRunning()=>Running;
    }
}
