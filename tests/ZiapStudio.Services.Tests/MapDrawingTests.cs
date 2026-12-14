using System.Security.Cryptography;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed partial class MapDrawingTests
{
    private static JsonObject Map()=>new(){["width"]=6,["height"]=6,["tilesetId"]=1,["scrollType"]=0,
        ["data"]=new JsonArray(Enumerable.Repeat(0,216).Select(n=>(JsonNode?)JsonValue.Create(n)).ToArray()),
        ["events"]=JsonNode.Parse("[null,{\"id\":1,\"name\":\"Protected\",\"x\":2,\"y\":2,\"pages\":[{\"list\":[{\"code\":0}]}]}]")};
    private static JsonArray Sources()=>new(new JsonNode?[]{null}.Concat(new[]{1,2}.Select(id=>(JsonNode?)new JsonObject{["id"]=id,["name"]="Source "+id,
        ["tilesetNames"]=new JsonArray("A1","A2","A3","A4","A5","B","C","D","E"),["flags"]=new JsonArray(Enumerable.Repeat(16,8192).Select(n=>(JsonNode?)JsonValue.Create(n)).ToArray())})).ToArray());
    private static (MapDrawingWorkspaceService Service,ZiapProject Project) Setup(TestWorkspace w,FakeMaker? maker=null)
    {
        w.WriteFile("data/Map001.json",Map().ToJsonString());w.WriteFile("data/Map002.json",Map().ToJsonString());w.WriteFile("data/System.json","{\"tileSize\":48}");
        w.WriteFile("data/Tilesets.json",Sources().ToJsonString());w.WriteFile("data/MapInfos.json","[null,{\"id\":1,\"name\":\"One\",\"order\":1},{\"id\":2,\"name\":\"Two\",\"parentId\":1,\"order\":2}]");
        w.WriteFile("js/rmmz_core.js","// MZ");w.WriteFile("js/plugins.js","var $plugins=[];");
        maker??=new();var files=new FileSystemService();var coordinator=new ProjectWriteCoordinator(files,processMonitor:new RpgMakerProcessMonitor(maker));coordinator.OpenProject(w.RootPath);
        return(new(files,new AtomicJsonFileWriter(files,coordinator),coordinator,new(maker,coordinator)),new(){Id="drawing",Name="Lab",Path=w.RootPath,ProjectType=KnownProjectTypes.RpgMakerMz});
    }
    private static async Task<MapDrawingWorkspaceDocument> Open(MapDrawingWorkspaceService service,ZiapProject p)=>
        await service.LoadAsync(p,Assert.Single(await new MapDrawingIntegrationProvider(new()).GetDocumentsAsync(p)));
    [Fact]
    public async Task EmptyDraftCannotReportACompletedPublication()
    {
        using var w=new TestWorkspace();var(service,p)=Setup(w);var doc=await Open(service,p);var session=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,session,1);
        var result=await service.PublishAsync(doc,session,[]);
        Assert.Equal(DocumentSaveStatus.ValidationFailed,result.Status);Assert.Contains("Non ci sono mappe",result.Message);
        Assert.False(File.Exists(Path.Combine(w.RootPath,FusionMapRuntimeService.DataPath)));
    }
    [Fact]
    public async Task WorkspaceAppearsUnderMapsAndOpeningWritesNothing()
    {
        using var w=new TestWorkspace();var(service,p)=Setup(w);var before=Directory.GetFiles(w.RootPath,"*",SearchOption.AllDirectories);
        var document=await Open(service,p);var session=await service.LoadDraftAsync(document);var data=await service.LoadMapAsync(document,session,1);
        Assert.False(session.IsDirty);Assert.Empty(data.Entry["cells"]!.AsArray());Assert.Equal(before,Directory.GetFiles(w.RootPath,"*",SearchOption.AllDirectories));
        var roots=await new ZiapStudio.Services.Providers.ProjectProviderService(new()).BuildExplorerAsync(p);
        var maps=roots.Single(n=>n.Name=="World").Children.Single(n=>n.Name=="Mappe");Assert.Contains(maps.Children,n=>n.Document?.ResourceId.Scheme=="mapdrawing");
    }
    [Fact]
    public async Task StrokeAndNeighbourRepairsUndoTogether_HistoriesRemainPerMap()
    {
        using var w=new TestWorkspace();var(service,p)=Setup(w);var doc=await Open(service,p);var s=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,s,1);
        s.Apply(1,[new(1,1,0,2,2862),new(2,1,0,2,2850),new(1,2,0,2,2856)],doc.Tilesets,48,0);Assert.Equal(3,s.Entry(1)["cells"]!.AsArray().Count);
        await service.LoadMapAsync(doc,s,2);s.Apply(2,[new(2,2,2,1,1)],doc.Tilesets,48,s.Revision);
        Assert.True(s.Undo(1,doc.Tilesets,48));Assert.Empty(s.Entry(1)["cells"]!.AsArray());Assert.Single(s.Entry(2)["cells"]!.AsArray());
        Assert.True(s.Redo(1,doc.Tilesets,48));Assert.Equal(3,s.Entry(1)["cells"]!.AsArray().Count);
        Assert.Throws<InvalidOperationException>(()=>s.Apply(1,[new(0,0,0,1,1)],doc.Tilesets,48,0));
        Assert.Throws<System.Text.Json.JsonException>(()=>s.Apply(1,[new(6,0,0,1,1)],doc.Tilesets,48,s.Revision));
    }
    [Fact]
    public async Task SaveReopenAndExternalConflictPreserveNativeEventsAndDraft()
    {
        using var w=new TestWorkspace();var(service,p)=Setup(w);var doc=await Open(service,p);var native=File.ReadAllBytes(Path.Combine(w.RootPath,"data/Map001.json"));
        var s=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,s,1);s.Apply(1,[new(1,1,2,2,1)],doc.Tilesets,48,0);
        Assert.Equal(DocumentSaveStatus.Saved,(await service.SaveAsync(doc,s)).Status);Assert.False(s.IsDirty);Assert.Equal(native,File.ReadAllBytes(Path.Combine(w.RootPath,"data/Map001.json")));
        var reopened=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,reopened,1);Assert.Single(reopened.Entry(1)["cells"]!.AsArray());Assert.False(reopened.CanUndo(1));
        reopened.Apply(1,[new(2,2,3,2,2)],doc.Tilesets,48,reopened.Revision);
        var draft=Path.Combine(w.RootPath,MapDrawingSession.RelativePath);File.AppendAllText(draft,"\n");var external=File.ReadAllBytes(draft);
        Assert.Equal(DocumentSaveStatus.ExternalModification,(await service.SaveAsync(doc,reopened)).Status);Assert.Equal(external,File.ReadAllBytes(draft));Assert.True(reopened.IsDirty);
    }
    [Fact]
    public async Task EventEditsRefreshIndependently_StaleGeometryCanBeSavedButNotPublished()
    {
        using var w=new TestWorkspace();var(service,p)=Setup(w);var doc=await Open(service,p);var s=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,s,1);
        s.Apply(1,[new(1,1,2,2,1)],doc.Tilesets,48,0);
        var map=Map();map["events"]![1]!["name"]="Edited in MZ";w.WriteFile("data/Map001.json",map.ToJsonString());
        var reloaded=await service.LoadMapAsync(doc,s,1);Assert.Null(reloaded.Error);Assert.Equal("Edited in MZ",reloaded.Map["events"]![1]!["name"]!.GetValue<string>());
        map["data"]![0]=2816;w.WriteFile("data/Map001.json",map.ToJsonString());
        Assert.Equal(DocumentSaveStatus.Saved,(await service.SaveAsync(doc,s)).Status);
        var published=await service.PublishAsync(doc,s,File.ReadAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../src/ZiapStudio/Assets/MapRuntime/ZDP_FusionMaps.js"))));
        Assert.Equal(DocumentSaveStatus.Failed,published.Status);Assert.Contains("la mappa è stata modificata",published.Message);Assert.False(File.Exists(Path.Combine(w.RootPath,FusionMapRuntimeService.DataPath)));
    }
    [Fact]
    public async Task FinalCompilerRejectsStalePublicationSnapshotAndGeometryBeforeWriting()
    {
        using var w=new TestWorkspace();Setup(w);var files=new FileSystemService();var coordinator=new ProjectWriteCoordinator(files);coordinator.OpenProject(w.RootPath);
        var runtime=new FusionMapRuntimeService(files,coordinator);var edits=new[]{new FusionMapCell(1,1,2,2,1)};
        var expected=FusionMapRuntimeService.Compile(Map(),Sources(),48,edits);
        var plugin=File.ReadAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../src/ZiapStudio/Assets/MapRuntime/ZDP_FusionMaps.js")));
        w.WriteFile(FusionMapRuntimeService.DataPath,"{\"schema\":\"fusion.maps/v1\",\"maps\":{}}");
        await Assert.ThrowsAsync<ExternalDocumentModificationException>(()=>runtime.PublishAsync(w.RootPath,1,edits,plugin,null,true,expected));
        var live=Map();live["data"]![0]=2816;w.WriteFile("data/Map001.json",live.ToJsonString());
        await Assert.ThrowsAsync<IOException>(()=>runtime.PublishAsync(w.RootPath,1,edits,plugin,expectedEntry:expected));
        Assert.False(File.Exists(Path.Combine(w.RootPath,"js/plugins/"+FusionMapRuntimeService.PluginName+".js")));
    }
    [Fact]
    public async Task MakerMustBeClosedToOpenWorkspace()
    {
        using var w=new TestWorkspace();var(service,p)=Setup(w,new(){Running=true});
        Assert.Equal(ProjectWriteFailure.RpgMakerActive,(await Assert.ThrowsAsync<ProjectWriteException>(()=>Open(service,p))).Failure);
        Assert.False(Directory.Exists(Path.Combine(w.RootPath,".ziap")));
    }
    [Fact]
    public async Task MakerOpeningLocksAllOperations_ClosingRequiresRevalidationAndRetainsDirtyHistory()
    {
        using var w=new TestWorkspace();var maker=new FakeMaker();var(service,p)=Setup(w,maker);var doc=await Open(service,p);var s=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,s,1);
        s.Apply(1,[new(1,1,2,2,1)],doc.Tilesets,48,0);var entry=s.Entry(1).ToJsonString();maker.Running=true;
        Assert.True(service.Safety.Refresh().Blocked);Assert.False(s.CanUndo(1));
        Assert.Throws<ProjectWriteException>(()=>s.Apply(1,[new(2,2,2,2,2)],doc.Tilesets,48,s.Revision));
        Assert.Throws<ProjectWriteException>(()=>s.Undo(1,doc.Tilesets,48));Assert.Throws<ProjectWriteException>(()=>s.Redo(1,doc.Tilesets,48));
        await Assert.ThrowsAsync<ProjectWriteException>(()=>service.LoadMapAsync(doc,s,2));
        Assert.Equal(DocumentSaveStatus.Failed,(await service.SaveAsync(doc,s)).Status);Assert.False(File.Exists(Path.Combine(w.RootPath,MapDrawingSession.RelativePath)));
        maker.Running=false;var closed=service.Safety.Refresh();Assert.True(closed.Blocked);Assert.True(closed.CanSave);
        Assert.Equal(DocumentSaveStatus.Saved,(await service.SaveAsync(doc,s)).Status);Assert.False(s.CanUndo(1));
        var native=Map();native["events"]![1]!["name"]="New event";w.WriteFile("data/Map001.json",native.ToJsonString());
        await service.RevalidateAsync(doc,s);Assert.False(service.Safety.Refresh().Blocked);Assert.Equal(entry,s.Entry(1).ToJsonString());
        Assert.Equal("New event",s.Native(1)["events"]![1]!["name"]!.GetValue<string>());Assert.True(s.CanUndo(1));Assert.True(s.Undo(1,doc.Tilesets,48));
    }
    [Fact]
    public async Task DetectionFailureLocksEditsAndDraftSaveUntilExplicitValidation()
    {
        using var w=new TestWorkspace();var maker=new FakeMaker();var(service,p)=Setup(w,maker);var doc=await Open(service,p);var s=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,s,1);
        s.Apply(1,[new(1,1,2,2,1)],doc.Tilesets,48,0);maker.Failure=true;
        Assert.True(service.Safety.Refresh().CheckFailed);Assert.False(service.Safety.Refresh().CanSave);
        Assert.Equal(ProjectWriteFailure.SafetyCheckUnavailable,Assert.Throws<ProjectWriteException>(()=>s.Undo(1,doc.Tilesets,48)).Failure);
        Assert.Equal(DocumentSaveStatus.Failed,(await service.SaveAsync(doc,s)).Status);Assert.True(s.IsDirty);
        maker.Failure=false;Assert.True(service.Safety.Refresh().Blocked);await service.RevalidateAsync(doc,s);Assert.True(s.CanUndo(1));
    }
    [Theory]
    [InlineData("geometry")][InlineData("tileset")][InlineData("engine")][InlineData("system")][InlineData("runtime")][InlineData("draft")]
    public async Task RevalidationRejectsChangedSourcesWithoutDiscardingWork(string changed)
    {
        using var w=new TestWorkspace();var maker=new FakeMaker();var(service,p)=Setup(w,maker);var doc=await Open(service,p);var s=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,s,1);
        s.Apply(1,[new(1,1,2,2,1)],doc.Tilesets,48,0);var expected=s.Entry(1).ToJsonString();maker.Running=true;service.Safety.Refresh();maker.Running=false;
        if(changed=="geometry"){var m=Map();m["data"]![0]=2816;w.WriteFile("data/Map001.json",m.ToJsonString());}
        if(changed=="tileset"){var ts=Sources();ts[2]!["flags"]![1]=0;w.WriteFile("data/Tilesets.json",ts.ToJsonString());}
        if(changed=="engine")w.WriteFile("js/rmmz_core.js","// changed");
        if(changed=="system")w.WriteFile("data/System.json","{\"tileSize\":48,\"hasEncryptedImages\":true}");
        if(changed=="runtime")w.WriteFile(FusionMapRuntimeService.DataPath,"{}");
        if(changed=="draft")w.WriteFile(MapDrawingSession.RelativePath,"{}");
        await Assert.ThrowsAnyAsync<IOException>(()=>service.RevalidateAsync(doc,s));Assert.True(service.Safety.Refresh().Blocked);
        Assert.Equal(expected,s.Entry(1).ToJsonString());Assert.True(s.IsDirty);
        Assert.Equal(changed=="draft"?DocumentSaveStatus.ExternalModification:DocumentSaveStatus.Saved,(await service.SaveAsync(doc,s)).Status);
    }
    [Fact]
    public async Task DraftCommitChecksMakerAgainAfterTemporaryFileValidation()
    {
        using var w=new TestWorkspace();var maker=new FakeMaker();var files=new FileSystemService();var coordinator=new ProjectWriteCoordinator(files,processMonitor:new RpgMakerProcessMonitor(maker));coordinator.OpenProject(w.RootPath);
        var safety=new MapDrawingSafetyGuard(maker,coordinator);var target=Path.Combine(w.RootPath,MapDrawingSession.RelativePath);
        await Assert.ThrowsAsync<ProjectWriteException>(()=>coordinator.WriteAsync(new(){ProjectRoot=w.RootPath,TargetPath=target,Operation=ProjectWriteOperation.CreateNew,
            Contents="{}"u8.ToArray(),BeforeCommitCheck=safety.AssertMakerClosed,Validator=(_,_)=>{maker.Running=true;return Task.CompletedTask;}}));
        Assert.False(File.Exists(target));Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!,"*.ziap-tmp-*"));
    }
    [Fact]
    public async Task PublicationIsBlockedWithMakerOpenEvenWhenBridgeIsAlreadyInstalled()
    {
        using var w=new TestWorkspace();var maker=new FakeMaker();var(service,p)=Setup(w,maker);var doc=await Open(service,p);var s=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,s,1);
        s.Apply(1,[new(1,1,2,2,1)],doc.Tilesets,48,0);await service.SaveAsync(doc,s);
        var plugin=File.ReadAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../src/ZiapStudio/Assets/MapRuntime/ZDP_FusionMaps.js")));
        Assert.Equal(DocumentSaveStatus.Saved,(await service.PublishAsync(doc,s,plugin)).Status);
        var tracked=new[]{FusionMapRuntimeService.DataPath,"js/plugins.js","js/plugins/"+FusionMapRuntimeService.PluginName+".js"};
        var hashes=tracked.Select(p=>File.ReadAllBytes(Path.Combine(w.RootPath,p))).ToArray();maker.Running=true;
        Assert.Equal(DocumentSaveStatus.Failed,(await service.PublishAsync(doc,s,plugin)).Status);
        for(var i=0;i<tracked.Length;i++)Assert.Equal(hashes[i],File.ReadAllBytes(Path.Combine(w.RootPath,tracked[i])));
        maker.Running=false;await service.RevalidateAsync(doc,s);Assert.False(service.Safety.Refresh().Blocked);
    }
    [Fact]
    public void ProcessObservedByCoordinatorDuringRevalidationInvalidatesItsGeneration()
    {
        using var w=new TestWorkspace();var maker=new FakeMaker();var monitor=new RpgMakerProcessMonitor(maker);var coordinator=new ProjectWriteCoordinator(new FileSystemService(),processMonitor:monitor);coordinator.OpenProject(w.RootPath);
        var guard=new MapDrawingSafetyGuard(maker,coordinator);guard.Refresh();guard.RequireValidation();var generation=guard.Refresh().Generation;
        // Simulates a launch/closure caught by the application while the drawing tab is unloaded.
        maker.Running=true;monitor.Refresh();maker.Running=false;monitor.Refresh();
        Assert.Equal(ProjectWriteFailure.RevalidationRequired,Assert.Throws<ProjectWriteException>(()=>guard.CompleteValidation(generation)).Failure);
        Assert.True(guard.Refresh().Blocked);
    }
    [Fact]
    public async Task AppliedComparisonIsIndependentOfDraftAndUpdatesOnlyAfterPublication()
    {
        using var w=new TestWorkspace();var(service,p)=Setup(w);var initial=FusionMapRuntimeService.Compile(Map(),Sources(),48,[new(1,1,0,2,2816)]);
        w.WriteFile(FusionMapRuntimeService.DataPath,new JsonObject{["schema"]=FusionMapRuntimeService.Schema,["maps"]=new JsonObject{["1"]=initial}}.ToJsonString());
        var doc=await Open(service,p);var session=await service.LoadDraftAsync(doc);var loaded=await service.LoadMapAsync(doc,session,1);
        Assert.True(loaded.Comparison!.HasAppliedMap);Assert.Null(loaded.Comparison.Error);var applied=loaded.Comparison.AppliedEntry!.ToJsonString();
        session.Apply(1,[new(2,2,3,2,1)],doc.Tilesets,48,session.Revision);Assert.NotEqual(applied,session.Entry(1).ToJsonString());
        Assert.Equal(DocumentSaveStatus.Saved,(await service.SaveAsync(doc,session)).Status);Assert.Equal(applied,session.Comparison(1,doc.Tilesets,48).AppliedEntry!.ToJsonString());
        var plugin=File.ReadAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../src/ZiapStudio/Assets/MapRuntime/ZDP_FusionMaps.js")));
        var published=await service.PublishAsync(doc,session,plugin);Assert.Equal(DocumentSaveStatus.Saved,published.Status);
        Assert.Equal(session.Entry(1).ToJsonString(),session.Comparison(1,doc.Tilesets,48).AppliedEntry!.ToJsonString());
        loaded.Comparison.AppliedEntry["cells"]=new JsonArray();Assert.NotEmpty(session.Comparison(1,doc.Tilesets,48).AppliedEntry!["cells"]!.AsArray());
        Assert.Equal(Map().ToJsonString(),File.ReadAllText(Path.Combine(w.RootPath,"data/Map001.json")));
    }
    [Fact]
    public async Task RestoreOriginalPreservesExcludedLayersAndOutsideTilesAsOneUndo()
    {
        using var w=new TestWorkspace();var(service,p)=Setup(w);var map=Map();map["data"]![7]=2816+34;map["data"]![4*36+7]=5;map["data"]![5*36+7]=232;w.WriteFile("data/Map001.json",map.ToJsonString());
        var doc=await Open(service,p);var session=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,session,1);
        session.Apply(1,[new(1,1,0,2,2816),new(1,1,1,2,1),new(1,1,2,2,2),new(1,1,3,2,3),new(2,1,0,2,2817)],doc.Tilesets,48,session.Revision);
        var before=session.Entry(1).ToJsonString();var revision=session.Revision;session.RestoreOriginal(1,1,1,1,1,[0,3],doc.Tilesets,48,revision);
        var restored=session.Entry(1).ToJsonString();Assert.NotEqual(before,restored);Assert.Equal(revision+1,session.Revision);
        var remaining=MapDrawingSession.ReadCells(session.Entry(1));Assert.DoesNotContain(remaining,c=>c.X==1&&c.Y==1&&c.Layer is 0 or 3);Assert.Contains(remaining,c=>c.X==2&&c.Y==1&&c.TileId==2817);Assert.Contains(remaining,c=>c.X==1&&c.Y==1&&c.Layer==1);Assert.Contains(remaining,c=>c.Layer==2);
        Assert.Equal(map.ToJsonString(),session.Native(1).ToJsonString());Assert.Equal(map.ToJsonString(),File.ReadAllText(Path.Combine(w.RootPath,"data/Map001.json")));
        Assert.True(session.Undo(1,doc.Tilesets,48));Assert.Equal(before,session.Entry(1).ToJsonString());Assert.True(session.Redo(1,doc.Tilesets,48));Assert.Equal(restored,session.Entry(1).ToJsonString());
        var current=session.Revision;Assert.Throws<InvalidOperationException>(()=>session.RestoreOriginal(1,5,5,int.MaxValue,1,[0],doc.Tilesets,48,current));Assert.Throws<InvalidOperationException>(()=>session.RestoreOriginal(1,0,0,1,1,[0,0],doc.Tilesets,48,current));Assert.Throws<InvalidOperationException>(()=>session.RestoreOriginal(1,0,0,1,1,[0],doc.Tilesets,48,current-1));Assert.Equal(restored,session.Entry(1).ToJsonString());
    }
    [Fact]
    public async Task CorruptOrStaleAppliedComparisonIsReportedWithoutReplacingTheDraft()
    {
        using var w=new TestWorkspace();var(service,p)=Setup(w);var doc=await Open(service,p);var session=await service.LoadDraftAsync(doc);await service.LoadMapAsync(doc,session,1);var before=session.Entry(1).ToJsonString();
        session.CaptureApplied(System.Text.Encoding.UTF8.GetBytes("{broken"));Assert.NotNull(session.Comparison(1,doc.Tilesets,48).Error);Assert.Equal(before,session.Entry(1).ToJsonString());
        var entry=FusionMapRuntimeService.Compile(Map(),Sources(),48,[new(1,1,0,2,2816)]);entry["geometryHash"]="changed";
        session.CaptureApplied(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new JsonObject{["schema"]=FusionMapRuntimeService.Schema,["maps"]=new JsonObject{["1"]=entry}}));Assert.NotNull(session.Comparison(1,doc.Tilesets,48).Error);
        session.CaptureApplied(null);Assert.False(session.Comparison(1,doc.Tilesets,48).HasAppliedMap);Assert.Null(session.Comparison(1,doc.Tilesets,48).Error);
    }
    private sealed class FakeMaker : IRpgMakerProcessProvider
    {
        public bool Running,Failure;
        public bool IsRpgMakerRunning()=>Failure?throw new UnauthorizedAccessException("Process enumeration denied"):Running;
    }
}
