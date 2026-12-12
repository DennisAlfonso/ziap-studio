using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Collisions;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class CollisionRuntimeTests
{
    private static readonly byte[] Plugin = Encoding.UTF8.GetBytes("/* fusion.collisions/v1 test source */");
    private static (CollisionRuntimeService Runtime, ProjectWriteCoordinator Coordinator, CollisionWorkspaceService Workspace, ZiapProject Project) Setup(TestWorkspace w)
    {
        w.WriteFile("data/MapInfos.json", "[null,{\"id\":22,\"name\":\"Lab\"}]");
        w.WriteFile("data/System.json", "{\"tileSize\":48}"); w.WriteFile("data/Tilesets.json", "[null,{\"id\":1}]");
        w.WriteFile("data/Map022.json", new JsonObject { ["width"]=2,["height"]=2,["tilesetId"]=1,["events"]=new JsonArray((JsonNode?)null),["data"]=new JsonArray(Enumerable.Repeat(0,24).Select(n=>(JsonNode?)JsonValue.Create(n)).ToArray()) }.ToJsonString());
        w.WriteFile("js/plugins.js", "// keep header\nvar $plugins=[{\"name\":\"Alpha_ABSZ\",\"status\":true,\"extra\":{\"keep\":1},\"parameters\":{}},{\"name\":\"Alpha_ABSZ_Ext_GridFreeMovement\",\"status\":true,\"parameters\":{}}];\n// keep tail");
        w.WriteFile("js/plugins/Alpha_ABSZ.js", "alpha"); w.WriteFile("js/plugins/Alpha_ABSZ_Ext_GridFreeMovement.js", "grid");
        var files=new FileSystemService();var coordinator=new ProjectWriteCoordinator(files);coordinator.OpenProject(w.RootPath);
        return (new(files,coordinator),coordinator,new(files,new(files),new AtomicJsonFileWriter(files,coordinator)),
            new() { Id="runtime",Name="Fusion",Path=w.RootPath,ProjectType=KnownProjectTypes.RpgMakerMz });
    }
    private static async Task<CollisionWorkspaceDocument> Open(CollisionWorkspaceService service,ZiapProject project) => await service.LoadAsync(project,new() {Id=new("collisions"),DisplayName="Collisioni",ResourceId=new("collisions://workspace/")});
    private static JsonObject Variant() => JsonNode.Parse("{\"shapes\":[{\"id\":\"fossa\",\"label\":\"Fossa\",\"channels\":[\"movement\"],\"shape\":{\"type\":\"rect\",\"x\":12,\"y\":12,\"width\":1,\"height\":48}}],\"groundOverrides\":[]}")!.AsObject();

    [Fact]
    public async Task InstallPreservesRegistryUnknownFieldsExistingRuntimeAndIsIdempotent()
    {
        using var w=new TestWorkspace();var (runtime,_,_,_)=Setup(w);
        await runtime.InstallAsync(w.RootPath,Plugin);
        var registry=File.ReadAllText(Path.Combine(w.RootPath,"js/plugins.js"));
        Assert.StartsWith("// keep header",registry);Assert.EndsWith("// keep tail",registry);Assert.Contains("\"keep\":1",registry);
        Assert.True(registry.IndexOf(CollisionRuntimeService.PluginName,StringComparison.Ordinal)>registry.IndexOf("Alpha_ABSZ_Ext_GridFreeMovement",StringComparison.Ordinal));
        var data=w.WriteFile(CollisionRuntimeService.DataPath,"{\"schema\":\"fusion.collisions/v1\",\"maps\":{},\"future\":true}");
        var before=File.ReadAllBytes(data);await runtime.InstallAsync(w.RootPath,Plugin);
        Assert.Equal(before,File.ReadAllBytes(data));Assert.Equal(registry,File.ReadAllText(Path.Combine(w.RootPath,"js/plugins.js")));
        Assert.Equal(Plugin,File.ReadAllBytes(Path.Combine(w.RootPath,CollisionRuntimeService.PluginPath)));
    }
    [Fact]
    public async Task PublishRequiresSavedDraftAndInstalledBridgeThenAtomicallyWritesRuntime()
    {
        using var w=new TestWorkspace();var (runtime,_,service,project)=Setup(w);
        var document=await Open(service,project);var draft=await service.LoadDraftAsync(document);var map=await service.LoadMapAsync(document,22);
        draft.Apply(map,1,48,48,Variant(),0);
        Assert.Equal(DocumentSaveStatus.ValidationFailed,(await service.PublishDraftAsync(document,draft)).Status);
        Assert.Equal(DocumentSaveStatus.Saved,(await service.SaveDraftAsync(document,draft)).Status);
        Assert.Equal(DocumentSaveStatus.Failed,(await service.PublishDraftAsync(document,draft)).Status);
        // Install precedes authoring in production; create a fresh draft under the new registry identity.
        File.Delete(Path.Combine(w.RootPath,CollisionDraftSession.RelativePath));
        await runtime.InstallAsync(w.RootPath,Plugin);document=await Open(service,project);draft=await service.LoadDraftAsync(document);
        draft.Apply(map,1,48,48,Variant(),0);await service.SaveDraftAsync(document,draft);
        var original=File.ReadAllBytes(Path.Combine(w.RootPath,"data/Map022.json"));
        Assert.Equal(DocumentSaveStatus.Saved,(await service.PublishDraftAsync(document,draft)).Status);Assert.True(draft.IsPublished);
        var published=JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,CollisionRuntimeService.DataPath)))!;
        Assert.Equal("fusion.collisions/v1",published["schema"]!.GetValue<string>());Assert.Equal(draft.ContentHash,published["draftHash"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(draft.Working["maps"],published["maps"]));Assert.Equal(original,File.ReadAllBytes(Path.Combine(w.RootPath,"data/Map022.json")));
        var reopened=await service.LoadDraftAsync(document);Assert.True(reopened.IsPublished);
        Assert.True(draft.Undo(22));Assert.False(draft.IsPublished);await service.SaveDraftAsync(document,draft);
        await service.PublishDraftAsync(document,draft);Assert.Empty(JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,CollisionRuntimeService.DataPath)))!["maps"]!.AsObject());
    }
    [Fact]
    public async Task ExternalRuntimeOrSourceChangeNeverGetsOverwrittenByPublish()
    {
        using var w=new TestWorkspace();var (runtime,_,service,project)=Setup(w);await runtime.InstallAsync(w.RootPath,Plugin);
        var doc=await Open(service,project);var draft=await service.LoadDraftAsync(doc);var map=await service.LoadMapAsync(doc,22);
        draft.Apply(map,1,48,48,Variant(),0);await service.SaveDraftAsync(doc,draft);
        var path=Path.Combine(w.RootPath,CollisionRuntimeService.DataPath);var external=File.ReadAllText(path)+"\n";File.WriteAllText(path,external);
        Assert.Equal(DocumentSaveStatus.ExternalModification,(await service.PublishDraftAsync(doc,draft)).Status);Assert.Equal(external,File.ReadAllText(path));Assert.False(draft.IsPublished);
        draft=await service.LoadDraftAsync(doc);File.AppendAllText(Path.Combine(w.RootPath,"data/Map022.json"),"\n");
        Assert.NotEqual(DocumentSaveStatus.Saved,(await service.PublishDraftAsync(doc,draft)).Status);Assert.Equal(external,File.ReadAllText(path));
    }
}
