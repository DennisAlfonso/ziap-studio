using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services.Collisions;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class CollisionDraftTests
{
    private static JsonObject Variant(string channel = "movement") => JsonNode.Parse($$$"""
        {"shapes":[{"id":"pit","label":"Fossa","channels":["{{{channel}}}"],"shape":{"type":"rect","x":3,"y":7,"width":19,"height":11}}],"groundOverrides":[]}
        """)!.AsObject();
    private static CollisionMapData Map(int id = 1, string hash = "MAP") => new(id, new JsonObject { ["width"] = 2, ["height"] = 2 }, hash, []);
    private static CollisionDraftSession Session() => new(new JsonObject { ["schema"] = CollisionDraftSession.Schema, ["maps"] = new JsonObject() }, null, "TILESETS");

    [Fact]
    public void VariantsHistoryRevisionAndSaveCheckpointStayIndependent()
    {
        var s = Session(); s.Apply(Map(), 4, 48, 48, Variant(), 0);
        Assert.True(s.IsDirty); Assert.True(s.CanUndo(1)); Assert.False(s.CanUndo(2));
        s.Apply(Map(), 13, 48, 48, Variant("projectiles"), 1);
        Assert.Equal(2, s.Map(1)!["variants"]!.AsObject().Count);
        s.Apply(Map(2), 4, 48, 48, Variant("vision"), 2);
        Assert.True(s.Undo(1)); Assert.Null(s.Map(1)!["variants"]!["13"]); Assert.NotNull(s.Map(2));
        Assert.True(s.Redo(1)); s.AcceptSaved("HASH"); Assert.False(s.IsDirty);
        Assert.True(s.Undo(1)); Assert.True(s.IsDirty); Assert.True(s.Redo(1)); Assert.False(s.IsDirty);
        Assert.Throws<InvalidOperationException>(() => s.Apply(Map(), 4, 48, 48, Variant(), 0));
        s.BeginSave(); Assert.False(s.CanUndo(1)); Assert.False(s.Undo(1));
        Assert.Throws<InvalidOperationException>(() => s.Apply(Map(), 4, 48, 48, Variant(), s.Revision)); s.EndSave();
        Assert.Throws<InvalidOperationException>(() => s.Apply(Map(hash: "CHANGED"), 4, 48, 48, Variant(), s.Revision));
    }

    [Fact]
    public void UndoFirstStrokeRestoresCleanAbsenceAndNewEditClearsRedo()
    {
        var s = Session(); s.Apply(Map(), 4, 48, 48, Variant(), 0); s.Undo(1);
        Assert.False(s.IsDirty); Assert.Null(s.Map(1)); Assert.True(s.CanRedo(1));
        s.Apply(Map(), 4, 48, 48, Variant("vision"), s.Revision); Assert.False(s.CanRedo(1));
        s.Apply(Map(), 4, 48, 48, JsonNode.Parse("{\"shapes\":[],\"groundOverrides\":[]}")!.AsObject(), s.Revision);
        Assert.False(s.IsDirty); Assert.Null(s.Map(1));
    }

    [Theory]
    [InlineData("shape", "{\"type\":\"rect\",\"x\":90,\"y\":0,\"width\":8,\"height\":4}")]
    [InlineData("shape", "{\"type\":\"circle\",\"x\":3,\"y\":3,\"radius\":4}")]
    [InlineData("shape", "{\"type\":\"rect\",\"x\":0.5,\"y\":0,\"width\":8,\"height\":4}")]
    [InlineData("shape", "{\"type\":\"rect\",\"x\":0,\"y\":0,\"width\":0,\"height\":4}")]
    [InlineData("channels", "[]")]
    [InlineData("channels", "[\"movement\",\"movement\"]")]
    [InlineData("channels", "[\"damage\"]")]
    public void InvalidGeometryAndChannelsAreRejectedBeforeMutation(string field, string json)
    {
        var s = Session(); var v = Variant(); v["shapes"]![0]![field] = JsonNode.Parse(json);
        Assert.Throws<JsonException>(() => s.Apply(Map(), 4, 48, 48, v, 0)); Assert.False(s.IsDirty);
    }

    [Fact]
    public void DuplicateIdsAndGroundCellsAreRejected()
    {
        var v = Variant(); v["shapes"]!.AsArray().Add(v["shapes"]![0]!.DeepClone());
        Assert.Throws<JsonException>(() => CollisionDraftSession.ValidateVariant(v, 2, 2, 48, 48));
        v = Variant(); v["groundOverrides"] = JsonNode.Parse("[{\"x\":0,\"y\":0,\"channels\":[\"movement\"]},{\"x\":0,\"y\":0,\"channels\":[\"movement\"]}]");
        Assert.Throws<JsonException>(() => CollisionDraftSession.ValidateVariant(v, 2, 2, 48, 48));
    }

    private static async Task<(CollisionWorkspaceDocument Doc, CollisionWorkspaceService Service, CollisionMapData Map)> Setup(TestWorkspace w)
    {
        w.WriteFile("data/MapInfos.json", "[null,{\"id\":1,\"name\":\"Lab\"}]");
        w.WriteFile("data/Map001.json", "{\"width\":2,\"height\":2,\"tilesetId\":1,\"data\":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],\"events\":[null]}");
        w.WriteFile("data/Tilesets.json", "[null,{\"id\":1}]"); w.WriteFile("data/System.json", "{\"tileSize\":48}"); w.WriteFile("js/plugins.js", "var $plugins=[];");
        var doc = new CollisionWorkspaceDocument {
            Descriptor = new() { Id = new("draft"), DisplayName = "Collisioni", ResourceId = new("collisions://workspace/") },
            ProjectPath = w.RootPath, RegistryHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(w.RootPath, "js/plugins.js")))),
            Maps = [new(1, "Lab", 0, 0, true)], Plugins = []
        };
        var files = new FileSystemService(); var coordinator = new ProjectWriteCoordinator(files); coordinator.OpenProject(w.RootPath);
        var service = new CollisionWorkspaceService(files, new(files), new AtomicJsonFileWriter(files, coordinator));
        return (doc, service, await service.LoadMapAsync(doc, 1));
    }

    [Fact]
    public async Task AtomicRoundTripPreservesGameFilesAndUnknownDraftFields()
    {
        using var w = new TestWorkspace(); var (doc, service, map) = await Setup(w);
        var before = Directory.GetFiles(w.RootPath, "*", SearchOption.AllDirectories).ToDictionary(p => p, File.ReadAllBytes);
        var s = await service.LoadDraftAsync(doc); Assert.False(File.Exists(Path.Combine(w.RootPath, CollisionDraftSession.RelativePath)));
        s.Apply(map, 1, 48, 48, Variant(), 0); s.Working["future"] = new JsonObject { ["preserve"] = true };
        Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveDraftAsync(doc, s)).Status); Assert.False(s.IsDirty);
        var reopened = await service.LoadDraftAsync(doc); Assert.True(JsonNode.DeepEquals(s.Working, reopened.Working));
        var next = Variant("projectiles"); s.Apply(map, 1, 48, 48, next, s.Revision);
        Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveDraftAsync(doc, s)).Status);
        Assert.True(s.Working["future"]!["preserve"]!.GetValue<bool>());
        foreach (var (file, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task ConcurrentCreationAndExternalReplacementKeepUnsavedChanges()
    {
        using var w = new TestWorkspace(); var (doc, service, map) = await Setup(w);
        var a = await service.LoadDraftAsync(doc); var b = await service.LoadDraftAsync(doc);
        a.Apply(map, 1, 48, 48, Variant(), 0); b.Apply(map, 1, 48, 48, Variant("vision"), 0);
        Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveDraftAsync(doc, a)).Status);
        Assert.NotEqual(DocumentSaveStatus.Saved, (await service.SaveDraftAsync(doc, b)).Status); Assert.True(b.IsDirty);
        a.Apply(map, 1, 48, 48, Variant("projectiles"), a.Revision);
        var path = Path.Combine(w.RootPath, CollisionDraftSession.RelativePath); var external = File.ReadAllText(path) + "\n"; File.WriteAllText(path, external);
        Assert.NotEqual(DocumentSaveStatus.Saved, (await service.SaveDraftAsync(doc, a)).Status); Assert.True(a.IsDirty); Assert.Equal(external, File.ReadAllText(path));
    }

    [Fact]
    public async Task SourceChangesAllowPreservationButStillRejectStaleEditingAndUnknownSchema()
    {
        using var w = new TestWorkspace(); var (doc, service, map) = await Setup(w); var s = await service.LoadDraftAsync(doc);
        s.Apply(map, 1, 48, 48, Variant(), 0); w.WriteFile("data/Map001.json", File.ReadAllText(Path.Combine(w.RootPath, "data/Map001.json")) + "\n");
        Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveDraftAsync(doc, s)).Status); Assert.False(s.IsDirty); Assert.False(s.IsSaving);
        Assert.Throws<InvalidOperationException>(() => s.Apply(new(1,map.Map,"CHANGED",[]),1,48,48,Variant(),s.Revision));
        w.WriteFile(CollisionDraftSession.RelativePath, "{\"schema\":\"future/v9\",\"maps\":{}}");
        await Assert.ThrowsAsync<JsonException>(() => service.LoadDraftAsync(doc));
    }

    [Theory]
    [InlineData("data/Tilesets.json")]
    [InlineData("data/System.json")]
    [InlineData("js/plugins.js")]
    public async Task ChangedConfigurationAllowsSavingButRequiresReviewedRevalidation(string source)
    {
        using var w = new TestWorkspace(); var (doc, service, map) = await Setup(w); var s = await service.LoadDraftAsync(doc);
        s.Apply(map, 1, 48, 48, Variant(), 0); Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveDraftAsync(doc, s)).Status);
        s.Apply(map, 1, 48, 48, Variant("vision"), s.Revision);
        var path = Path.Combine(w.RootPath, source); File.AppendAllText(path, "\n");
        Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveDraftAsync(doc, s)).Status); Assert.False(s.IsDirty);
        // A newly opened workspace carries the current registry hash; the persisted draft still carries the old identity.
        var reopenedDoc = source == "js/plugins.js" ? doc with { RegistryHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) } : doc;
        var reopened = await service.LoadDraftAsync(reopenedDoc); Assert.NotNull(reopened.IdentityError);
        Assert.Throws<InvalidOperationException>(() => reopened.Apply(map, 1, 48, 48, Variant(), 0));
        var plan = await service.ReviewSourcesAsync(doc, reopened, null);
        var previous = reopened.Working.DeepClone();
        var backup = await service.CommitRevalidationAsync(reopened, plan);
        Assert.True(JsonNode.DeepEquals(previous,JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,backup)))));
        Assert.Null(reopened.IdentityError); Assert.False(reopened.IsDirty);
        reopened.Apply(await service.LoadMapAsync(plan.Workspace,1),1,48,48,Variant("projectiles"),reopened.Revision);
        Assert.True(reopened.IsDirty);
    }

    [Fact]
    public async Task ReviewedMapRecoveryPreservesGeometryAndRejectsLateSourceOrDraftEdits()
    {
        using var w = new TestWorkspace(); var (doc, service, map) = await Setup(w); var s = await service.LoadDraftAsync(doc);
        s.Apply(map,1,48,48,Variant(),0); await service.SaveDraftAsync(doc,s);
        var path = Path.Combine(w.RootPath,"data/Map001.json"); File.AppendAllText(path,"\n");
        var plan = await service.ReviewSourcesAsync(doc,s,1);
        File.AppendAllText(path,"\n");
        await Assert.ThrowsAsync<IOException>(()=>service.CommitRevalidationAsync(s,plan)); Assert.False(s.IsSaving);
        plan = await service.ReviewSourcesAsync(doc,s,1); s.Undo(1);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.CommitRevalidationAsync(s,plan)); s.Redo(1);
        plan = await service.ReviewSourcesAsync(doc,s,1); var before = s.Map(1)!["variants"]!.DeepClone();
        await service.CommitRevalidationAsync(s,plan);
        Assert.True(JsonNode.DeepEquals(before,s.Map(1)!["variants"])); Assert.False(s.CanUndo(1));
        Assert.Equal((await service.LoadMapAsync(plan.Workspace,1)).SourceHash,s.Map(1)!["sourceMapHash"]!.GetValue<string>());
        var exported = await service.ExportDraftAsync(plan.Workspace,s);
        var recovery = JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,exported)))!.AsObject();
        await service.RestoreDraftAsync(plan.Workspace,s,recovery); Assert.NotNull(s.IdentityError);
        await service.CommitRevalidationAsync(s,await service.ReviewSourcesAsync(plan.Workspace,s,null)); Assert.Null(s.IdentityError);
    }

    [Fact]
    public async Task ShrunkMapsRequireExplicitArchivalAndBackupKeepsRemovedGeometry()
    {
        using var w = new TestWorkspace(); var (doc, service, map) = await Setup(w); var s = await service.LoadDraftAsync(doc);
        var v=Variant();v["shapes"]![0]!["shape"]!["x"]=60;
        s.Apply(map,1,48,48,v,0);await service.SaveDraftAsync(doc,s);
        var root=map.Map.DeepClone().AsObject();root["width"]=1;
        w.WriteFile("data/Map001.json",root.ToJsonString());
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.ReviewSourcesAsync(doc,s,1));
        var plan=await service.ReviewSourcesAsync(doc,s,1,true);Assert.Equal(1,plan.ArchivedItems);
        var backup=await service.CommitRevalidationAsync(s,plan);
        Assert.Empty(s.Map(1)!["variants"]!["1"]!["shapes"]!.AsArray());
        Assert.Single(JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,backup)))!["maps"]!["1"]!["variants"]!["1"]!["shapes"]!.AsArray());
    }
    [Fact]
    public void ActorProfilesAndRuleOptionsAreValidatedAndPreservedByCompilation()
    {
        var s=Session();var profile=JsonNode.Parse("{\"body\":{\"type\":\"c\",\"radius\":10,\"dx\":0,\"dy\":12}}")!.AsObject();
        s.ApplyActor(1,profile,0);Assert.True(s.IsDirty);
        var v=Variant();v["shapes"]![0]!["movementGroups"]=new JsonArray("player","flying");v["shapes"]![0]!["condition"]=new JsonObject{["switchId"]=4,["value"]=false};
        s.Apply(Map(hash:new string('A',64)),1,48,48,v,s.Revision);
        var compiled=JsonNode.Parse(CollisionRuntimeService.Compile(s.Working,"draft"))!;
        Assert.True(JsonNode.DeepEquals(s.Working["actors"],compiled["actors"]));Assert.True(JsonNode.DeepEquals(s.Working["maps"],compiled["maps"]));
        profile["body"]!["radius"]=0;Assert.Throws<JsonException>(()=>s.ApplyActor(1,profile,s.Revision));
        v["shapes"]![0]!["movementGroups"]=new JsonArray("unknown");Assert.Throws<JsonException>(()=>s.Apply(Map(),1,48,48,v,s.Revision));
    }
    [Fact]
    public async Task StaleMapDoesNotBlockAnotherMapAndReviewDoesNotRebaseUnselectedMaps()
    {
        using var w=new TestWorkspace();var (doc,service,map)=await Setup(w);
        w.WriteFile("data/Map002.json",map.Map.ToJsonString());
        w.WriteFile("data/MapInfos.json","[null,{\"id\":1,\"name\":\"A\"},{\"id\":2,\"name\":\"B\"}]");
        doc=await service.RefreshWorkspaceAsync(doc);var s=await service.LoadDraftAsync(doc);
        s.Apply(map,1,48,48,Variant(),0);await service.SaveDraftAsync(doc,s);
        File.AppendAllText(Path.Combine(w.RootPath,"data/Map001.json"),"\n");
        s.Apply(await service.LoadMapAsync(doc,2),1,48,48,Variant("projectiles"),s.Revision);
        Assert.Equal(DocumentSaveStatus.Saved,(await service.SaveDraftAsync(doc,s)).Status);
        await service.CommitRevalidationAsync(s,await service.ReviewSourcesAsync(doc,s,2));
        var changed=await service.LoadMapAsync(doc,1);
        Assert.Throws<InvalidOperationException>(()=>CollisionDraftSession.ValidateIdentity(s.Map(1)!,changed));
        await service.CommitRevalidationAsync(s,await service.ReviewSourcesAsync(doc,s,null));
        CollisionDraftSession.ValidateIdentity(s.Map(1)!,changed);
    }
}
