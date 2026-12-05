using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Lighting;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Lighting;
using ZiapStudio.Services.Providers;

namespace ZiapStudio.Services.Tests;

public sealed class LightingWorkspaceTests
{
    private const string Map = """
        {"width":10,"height":10,"note":"personal map note","data":[],"extra":{"keep":true},"events":[null,
        {"id":1,"name":"Torch","note":"before\n<cl: Light 150 #ffe599 B25>\n<Other: retained>","x":2,"y":3,"pages":[
        {"trigger":0,"list":[{"code":108,"indent":0,"parameters":["Comment before"]},{"code":408,"indent":0,"parameters":["<cl: fire 80 #ff8800 B10>"]},{"code":408,"indent":0,"parameters":["Keep this comment"]},{"code":357,"indent":0,"parameters":["Community_Lighting_MZ","setTint","Set Tint",{"color":"#594d41","fadeSpeed":"0","unknown":"preserved"}]},{"code":0,"indent":0,"parameters":[]}]}]}]}
        """;
    private static LightingMapSession Session() => new(1, JsonNode.Parse(Map)!.AsObject(), new DocumentSourceSnapshot(), "cl");

    [Fact]
    public void EditingNote_PreservesOtherTagsAndSupportsHistory()
    {
        var session = Session();
        session.SetTag("1:note", "light 230 #ffffff B40 D4", "drag1");
        session.SetTag("1:note", "light 240 #ffffff B40 D4", "drag1");
        Assert.Contains("<Other: retained>", session.WorkingState["events"]![1]!["note"]!.GetValue<string>());
        Assert.True(session.Undo()); Assert.False(session.IsDirty); Assert.False(session.CanUndo);
        Assert.True(session.Redo()); Assert.Contains("240", session.GetSources()[0].Tag);
        Assert.True(session.IsDirty);
    }

    [Fact]
    public void EditingLeadingComment_KeepsItsSurroundingTextAndCommands()
    {
        var session = Session();
        session.SetTag("1:page:0", "fire 175 #ffaa55 D4");
        var list = session.WorkingState["events"]![1]!["pages"]![0]!["list"]!.AsArray();
        Assert.Equal("Comment before", list[0]!["parameters"]![0]!.GetValue<string>());
        Assert.Equal("<cl: fire 175 #ffaa55 D4>", list[1]!["parameters"]![0]!.GetValue<string>());
        Assert.Equal("Keep this comment", list[2]!["parameters"]![0]!.GetValue<string>());
        Assert.Equal(357, list[3]!["code"]!.GetValue<int>());
        Assert.Equal(0, list[^1]!["code"]!.GetValue<int>());
    }

    [Fact]
    public void UnrelatedCommentOrArbitraryPath_CannotBeEditedAsLighting()
    {
        var session = Session();
        Assert.Throws<InvalidOperationException>(() => session.SetTag("1:page:99", "light 100 #fff"));
        Assert.Throws<InvalidOperationException>(() => session.SetTag("1:note", "<cl: light 100 #fff>"));
        Assert.Throws<InvalidOperationException>(() => session.SetCommandArguments("1:0:3", new JsonObject { ["newField"] = "invalid" }));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void CommandEdit_PreservesUnknownArgumentsAndOriginalOrder()
    {
        var session = Session();
        session.SetCommandArguments("1:0:3", new JsonObject { ["color"] = "#abcdef" });
        var command = Assert.Single(session.GetCommands());
        Assert.Equal("preserved", command.Arguments["unknown"]!.GetValue<string>());
        Assert.Equal("#abcdef", command.Arguments["color"]!.GetValue<string>());
        Assert.True(session.Undo()); Assert.False(session.IsDirty);
    }

    [Fact]
    public void NewLightAndAmbient_UseNativeEventsWithoutRenumberingExistingEvents()
    {
        var session = Session(); session.AddLight(4, 5); session.AddAmbient("#555566");
        var events = session.WorkingState["events"]!.AsArray();
        Assert.Equal(1, events[1]!["id"]!.GetValue<int>());
        Assert.Equal(2, events[2]!["id"]!.GetValue<int>());
        Assert.Equal(4, events[2]!["x"]!.GetValue<int>());
        Assert.Equal(3, events[3]!["pages"]![0]!["trigger"]!.GetValue<int>());
        Assert.Equal(214, events[3]!["pages"]![0]!["list"]![1]!["code"]!.GetValue<int>());
        Assert.Throws<InvalidOperationException>(() => session.AddLight(10, 0));
    }

    [Fact]
    public void ExistingEvent_GainsOnlyALightTagAndKeepsItsIdentityAndCommands()
    {
        var root=JsonNode.Parse(Map)!.AsObject();root["events"]![1]!["note"]="Personal note\n<Quest: keep>";
        var session=new LightingMapSession(1,root,new DocumentSourceSnapshot(),"cl");
        var key=session.AddLightToEvent(1);
        Assert.Equal("1:note",key);Assert.Equal(2,session.WorkingState["events"]!.AsArray().Count);
        var expected=(JsonObject)root.DeepClone();expected["events"]![1]!["note"]="Personal note\n<Quest: keep>\n<cl: light 150 #ffe599 B25>";
        Assert.True(JsonNode.DeepEquals(expected,session.WorkingState));
        Assert.True(session.Undo());Assert.False(session.IsDirty);Assert.True(JsonNode.DeepEquals(root,session.WorkingState));
        Assert.True(session.Redo());Assert.Equal(key,session.GetSources()[0].Key);
    }

    [Fact]
    public void ExistingEvent_PageLightPreservesTheWholeOriginalLeadingComment()
    {
        var root=JsonNode.Parse(Map)!.AsObject();root["events"]![1]!["pages"]![0]!["list"]![1]!["parameters"]![0]="Context to preserve";
        var session=new LightingMapSession(1,root,new DocumentSourceSnapshot(),"cl");
        var original=root["events"]![1]!["pages"]![0]!["list"]!.AsArray();
        Assert.Equal("1:page:0",session.AddLightToEvent(1,0));
        var list=session.WorkingState["events"]![1]!["pages"]![0]!["list"]!.AsArray();
        Assert.Equal(original.Count+1,list.Count);
        for(var i=0;i<3;i++)Assert.True(JsonNode.DeepEquals(original[i],list[i]));
        Assert.Equal(408,list[3]!["code"]!.GetValue<int>());
        Assert.Equal("<cl: light 150 #ffe599 B25>",list[3]!["parameters"]![0]!.GetValue<string>());
        for(var i=3;i<original.Count;i++)Assert.True(JsonNode.DeepEquals(original[i],list[i+1]));
        Assert.True(JsonNode.DeepEquals(root["events"]![1]!["note"],session.WorkingState["events"]![1]!["note"]));
    }

    [Fact]
    public void ExistingEvent_PageWithoutCommentGetsALeadingCommentAndNothingElseChanges()
    {
        var root=JsonNode.Parse(Map)!.AsObject();var original=root["events"]![1]!["pages"]![0]!["list"]!.AsArray();
        for(var i=0;i<3;i++)original.RemoveAt(0);
        var session=new LightingMapSession(1,root,new DocumentSourceSnapshot(),"cl");session.AddLightToEvent(1,0);
        var list=session.WorkingState["events"]![1]!["pages"]![0]!["list"]!.AsArray();
        Assert.Equal(108,list[0]!["code"]!.GetValue<int>());
        for(var i=0;i<original.Count;i++)Assert.True(JsonNode.DeepEquals(original[i],list[i+1]));
        Assert.True(session.Undo());Assert.True(JsonNode.DeepEquals(root,session.WorkingState));
    }

    [Fact]
    public void ExistingLightsAreSelectedWithoutDuplicationOrDirtyState()
    {
        var session=Session();Assert.Equal("1:note",session.AddLightToEvent(1));Assert.Equal("1:page:0",session.AddLightToEvent(1,0));
        Assert.False(session.IsDirty);Assert.False(session.CanUndo);Assert.Equal(2,session.GetSources().Count);
    }

    [Fact]
    public void ExistingEvent_RejectsConflictingTagsInvalidTargetsAndSaveInProgress()
    {
        var root=JsonNode.Parse(Map)!.AsObject();root["events"]![1]!["note"]="<cl: daynight>\n<Quest: keep>";
        var session=new LightingMapSession(1,root,new DocumentSourceSnapshot(),"cl");
        Assert.Throws<InvalidOperationException>(()=>session.AddLightToEvent(1));
        Assert.Throws<InvalidOperationException>(()=>session.AddLightToEvent(99));
        Assert.Throws<InvalidOperationException>(()=>session.AddLightToEvent(1,99));
        Assert.Throws<InvalidOperationException>(()=>session.AddLightToEvent(1,-1));
        session.BeginSave();Assert.Throws<InvalidOperationException>(()=>session.AddLightToEvent(1,0));session.EndSave();
        Assert.True(JsonNode.DeepEquals(root,session.WorkingState));Assert.False(session.IsDirty);
    }

    [Fact]
    public void ExistingEvent_TerraxModeUsesOnlyAnEmptyNoteAndTheConfiguredKeyIsHonored()
    {
        var root=JsonNode.Parse(Map)!.AsObject();root["events"]![1]!["note"]="";
        var legacy=new LightingMapSession(1,root,new DocumentSourceSnapshot(),"");legacy.AddLightToEvent(1);
        Assert.Equal("light 150 #ffe599 B25",legacy.WorkingState["events"]![1]!["note"]!.GetValue<string>());
        Assert.Throws<InvalidOperationException>(()=>legacy.AddLightToEvent(1,0));
        var custom=new LightingMapSession(1,root,new DocumentSourceSnapshot(),"lights");custom.AddLightToEvent(1);
        Assert.Equal("<lights: light 150 #ffe599 B25>",custom.WorkingState["events"]![1]!["note"]!.GetValue<string>());
    }

    [Fact]
    public void Daynight_UsesConfiguredNoteKeyAndPreservesPersonalNotes()
    {
        var session = Session(); session.SetDaynight(true);
        Assert.Equal("personal map note\n<cl: daynight>", session.WorkingState["note"]!.GetValue<string>());
        session.SetDaynight(false);
        Assert.Equal("personal map note\n", session.WorkingState["note"]!.GetValue<string>());
    }

    [Fact]
    public void ConservativeWriter_ChangesOnlyRequestedValuesAndAppendsEvents()
    {
        var session = Session();session.SetTag("1:note", "light 250 #fff");
        var bytes = Encoding.UTF8.GetBytes(Map);
        var patched = Encoding.UTF8.GetString(LightingJsonPatcher.Apply(bytes, session.WorkingState));
        Assert.Equal(Map.Replace("Light 150 #ffe599 B25", "light 250 #fff"), patched);
        session.AddLight(5, 5);
        var appended = Encoding.UTF8.GetString(LightingJsonPatcher.Apply(bytes, session.WorkingState));
        Assert.StartsWith(patched[..^2], appended);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(appended), session.WorkingState));
    }

    [Fact]
    public void ConservativeWriter_KeepsBomAndHandlesArraysWithChangedLength()
    {
        var bytes = new byte[] { 0xef,0xbb,0xbf }.Concat(Encoding.UTF8.GetBytes("{ \"items\": [1, 2], \"other\": true }\r\n")).ToArray();
        var next = JsonNode.Parse("{\"items\":[1],\"other\":true}")!;
        var output = LightingJsonPatcher.Apply(bytes, next);
        Assert.Equal(new byte[] { 0xef,0xbb,0xbf }, output[..3]);
        Assert.Equal("{ \"items\": [1], \"other\": true }\r\n", Encoding.UTF8.GetString(output[3..]));
    }

    [Fact]
    public void SaveLease_PreventsEditsFromBeingAccidentallyMarkedSaved()
    {
        var session=Session();session.SetTag("1:note","light 200 #fff");session.BeginSave();
        Assert.Throws<InvalidOperationException>(()=>session.SetTag("1:note","light 250 #fff"));
        Assert.Throws<InvalidOperationException>(()=>session.Discard());Assert.False(session.Undo());
        session.EndSave();Assert.True(session.Undo());Assert.False(session.IsDirty);
    }

    [Fact]
    public async Task Workspace_DetectsActualParametersAndPlacesPageUnderMaps()
    {
        using var workspace = Fixture(); var fs = new FileSystemService();
        var roots = await new ProjectProviderService(fs).BuildExplorerAsync(Project(workspace.RootPath));
        var maps = roots.Single(r=>r.Name=="World").Children.Single(n=>n.Name=="Mappe");
        Assert.Contains(maps.Children,n=>n.Document?.ResourceId.Scheme=="lighting");
        var doc = await Service(fs).LoadAsync(Project(workspace.RootPath), new DocumentDescriptor());
        Assert.Equal("4.6", doc.PluginVersion);Assert.Equal("1900", doc.Parameters["Screensize X"]);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(doc.PluginPath))), doc.PluginHash);
    }

    [Fact]
    public async Task Save_RejectsExternalMapChangesAndParameterChanges()
    {
        using var fixture = Fixture(); var fs = new FileSystemService();var service=Service(fs);
        var doc=await service.LoadAsync(Project(fixture.RootPath),new DocumentDescriptor());var map=await service.LoadMapAsync(doc,1);
        map.SetTag("1:note","light 190 #fff");
        fixture.WriteFile("data/Map001.json",Map+"\n");
        var result=await service.SaveAsync(doc,[map]);Assert.Equal(DocumentSaveStatus.ExternalModification,result.Status);Assert.True(map.IsDirty);
        fixture.WriteFile("data/Map001.json",Map);
        fixture.WriteFile("js/plugins/Community_Lighting_MZ.js","changed plugin");
        result=await service.SaveAsync(doc,[map]);Assert.Equal(DocumentSaveStatus.ExternalModification,result.Status);
        Assert.Equal(Map,await File.ReadAllTextAsync(Path.Combine(fixture.RootPath,"data/Map001.json")));
        fixture.WriteFile("js/plugins/Community_Lighting_MZ.js","Community.Lighting.version = 4.6;");
        await File.AppendAllTextAsync(Path.Combine(fixture.RootPath,"js/plugins.js"),"\n");
        result=await service.SaveAsync(doc,[map]);Assert.Equal(DocumentSaveStatus.ExternalModification,result.Status);Assert.True(map.IsDirty);
    }

    [Fact]
    public async Task Save_CommitsOnlyLightingPatchAndAcceptsNewSnapshot()
    {
        using var fixture=Fixture();var service=Service(new FileSystemService());
        var doc=await service.LoadAsync(Project(fixture.RootPath),new DocumentDescriptor());var map=await service.LoadMapAsync(doc,1);
        map.SetTag("1:note","light 190 #fff");var result=await service.SaveAsync(doc,[map]);
        Assert.Equal(DocumentSaveStatus.Saved,result.Status);Assert.False(map.IsDirty);Assert.False(map.CanUndo);
        Assert.Equal(Map.Replace("Light 150 #ffe599 B25","light 190 #fff"),await File.ReadAllTextAsync(map.SourceSnapshot.SourcePath));
    }
    private static LightingWorkspaceService Service(FileSystemService fs)=>new(fs,new(fs),new AtomicJsonFileWriter(fs));
    private static ZiapProject Project(string path)=>new(){Id="test",Name="test",ProjectType=KnownProjectTypes.RpgMakerMz,Path=path};
    private static TestWorkspace Fixture()
    {
        var f=new TestWorkspace(); f.WriteFile("data/System.json","{\"gameTitle\":\"Test\"}");f.WriteFile("data/Tilesets.json","[null]");f.WriteFile("data/MapInfos.json","[null,{\"id\":1,\"name\":\"Test map\",\"parentId\":0,\"order\":1}]");f.WriteFile("data/Map001.json",Map);
        f.WriteFile("js/plugins/Community_Lighting_MZ.js","Community.Lighting.version = 4.6;");
        f.WriteFile("js/plugins.js","var $plugins = [{\"name\":\"Community_Lighting_MZ\",\"status\":true,\"parameters\":{\"Note Tag Key\":\"cl\",\"Screensize X\":\"1900\"}}];");return f;
    }
}
