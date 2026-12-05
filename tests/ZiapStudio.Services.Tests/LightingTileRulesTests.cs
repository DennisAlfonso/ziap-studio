using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Lighting;
using ZiapStudio.Services.Lighting;

namespace ZiapStudio.Services.Tests;

public sealed class LightingTileRulesTests
{
    private static LightingMapSession Session()
    {
        var root=new JsonObject { ["width"]=12,["height"]=10,["note"]="",["data"]=new JsonArray(Enumerable.Range(0,720).Select(_=>JsonValue.Create(0) as JsonNode).ToArray()),["events"]=new JsonArray((JsonNode?)null) };
        return new(8,root,new DocumentSourceSnapshot(),"cl");
    }
    private static readonly LightingTileSettings Region = new("region","light",200,true,"#ffe599",96);

    [Fact]
    public void NewRule_IsNativeParallelAndMaskSupport_AtomicHistoryAndNoEventSourcePollution()
    {
        var session=Session();var before=session.OriginalState;var key=session.AddTileRule(Region);
        var rule=Assert.Single(session.GetTileRules());Assert.Equal(key,rule.Key);Assert.True(rule.Managed);Assert.False(rule.Legacy);
        Assert.Equal("<cl: light 0 #000000>",session.WorkingState["events"]![1]!["note"]!.GetValue<string>());
        Assert.Equal(4,session.WorkingState["events"]![1]!["pages"]![0]!["trigger"]!.GetValue<int>());
        Assert.Equal(new[]{108,357,112,230,413,0},session.WorkingState["events"]![1]!["pages"]![0]!["list"]!.AsArray().Select(c=>c!["code"]!.GetValue<int>()));
        Assert.Equal(1,session.WorkingState["events"]![1]!["pages"]![0]!["list"]![3]!["indent"]!.GetValue<int>());
        Assert.Empty(session.GetSources());Assert.Equal("tileLight",Assert.Single(session.GetCommands()).Command);
        Assert.True(session.Undo());Assert.False(session.IsDirty);Assert.True(JsonNode.DeepEquals(before,session.WorkingState));Assert.True(session.Redo());
        var patched=LightingJsonPatcher.Apply(System.Text.Encoding.UTF8.GetBytes(before.ToJsonString()),session.WorkingState);Assert.True(JsonNode.DeepEquals(JsonNode.Parse(patched),session.WorkingState));
    }

    [Fact]
    public void ExistingRule_EditChangesOnlyArguments_PreservesStoryAndBrightness()
    {
        var session=Session();var key=session.AddTileRule(Region);var ev=session.WorkingState["events"]![1]!;
        ev["name"]="Cutscene";ev["pages"]![0]!["list"]![1]!["parameters"]![3]!["brightness"]="75";
        ev["pages"]![0]!["list"]!.AsArray().Insert(2,new JsonObject{["code"]=101,["indent"]=0,["parameters"]=new JsonArray("Dialogo")});
        var before=session.WorkingState.DeepClone();Assert.False(session.GetTileRules()[0].Managed);
        session.SetTileRule(key,Region with{Color="#ff3300",LightType="fire",Radius=150},"gesture");
        var expected=before.DeepClone();var args=expected["events"]![1]!["pages"]![0]!["list"]![1]!["parameters"]![3]!;args["color"]="#ff3300";args["lightType"]="fire";args["radius"]="150";
        Assert.True(JsonNode.DeepEquals(expected,session.WorkingState));Assert.Equal("75",session.GetTileRules()[0].Arguments["brightness"]!.GetValue<string>());
        Assert.Throws<InvalidOperationException>(()=>session.RemoveTileRule(key));
    }

    [Fact]
    public void ManagedRemoval_KeepsIdsAndRejectsModifiedControllers()
    {
        var session=Session();var key=session.AddTileRule(Region);session.AddLight(2,2);
        session.RemoveTileRule(key);Assert.Null(session.WorkingState["events"]![1]);Assert.Equal(2,session.WorkingState["events"]![2]!["id"]!.GetValue<int>());
        Assert.True(session.Undo());session.WorkingState["events"]![1]!["pages"]![0]!["list"]![3]!["parameters"]![0]=1;
        Assert.False(session.GetTileRules()[0].Managed);Assert.Throws<InvalidOperationException>(()=>session.RemoveTileRule(key));
    }

    [Fact]
    public void RegionStroke_IsOneSparseUndoStep_ProtectsOtherRegionsAndLayers()
    {
        var session=Session();session.WorkingState["data"]![600+1]=42;session.WorkingState["data"]![1]=987;
        var before=session.WorkingState.DeepClone();var result=session.PaintRegions(200,[new(0,0),new(1,0),new(2,0),new(0,0)]);
        Assert.Equal(2,result.Changed);Assert.Equal(1,result.Protected);Assert.Equal(42,session.WorkingState["data"]![601]!.GetValue<int>());Assert.Equal(987,session.WorkingState["data"]![1]!.GetValue<int>());
        Assert.True(session.Undo());Assert.True(JsonNode.DeepEquals(before,session.WorkingState));Assert.False(session.CanUndo);Assert.True(session.Redo());
        session.PaintRegions(0,[new(0,0),new(1,0)],eraseOnly:200);Assert.Equal(42,session.WorkingState["data"]![601]!.GetValue<int>());
        session.PaintRegions(200,[new(1,0)],replaceExisting:true);Assert.Equal(200,session.WorkingState["data"]![601]!.GetValue<int>());
    }

    [Fact]
    public void LegacyConversion_ReplacesOnlyOneCommandAndKeepsOriginalIndent()
    {
        var session=Session();session.AddTileRule(Region);
        var list=session.WorkingState["events"]![1]!["pages"]![0]!["list"]!.AsArray();list[1]=new JsonObject{["code"]=356,["indent"]=2,["parameters"]=new JsonArray("TileLight 7 on #885500 75")};
        var before=session.WorkingState.DeepClone();var rule=Assert.Single(session.GetTileRules());Assert.True(rule.Legacy);Assert.False(rule.Managed);
        session.MigrateTileRule(rule.Key);var converted=Assert.Single(session.GetTileRules());Assert.False(converted.Legacy);Assert.Equal(2,converted.Indent);Assert.Equal("terrain",converted.Arguments["tileType"]!.GetValue<string>());Assert.Equal("75",converted.Arguments["radius"]!.GetValue<string>());
        Assert.True(session.Undo());Assert.True(JsonNode.DeepEquals(before,session.WorkingState));
    }

    [Theory]
    [InlineData("terrain",8,"light")][InlineData("region",0,"light")][InlineData("region",256,"fire")][InlineData("region",1,"script")][InlineData("tile",1,"glow")]
    public void InvalidRulesAreRejectedWithoutMutatingMap(string type,int id,string light)
    {
        var session=Session();Assert.Throws<InvalidOperationException>(()=>session.AddTileRule(new(type,light,id,true,"#fff",50)));Assert.False(session.IsDirty);
    }

    [Fact]
    public void InvalidStrokeAndSaving_AreAtomic()
    {
        var session=Session();Assert.Throws<InvalidOperationException>(()=>session.PaintRegions(200,[new(0,0),new(12,0)]));Assert.False(session.IsDirty);
        session.BeginSave();Assert.Throws<InvalidOperationException>(()=>session.AddTileRule(Region));Assert.Throws<InvalidOperationException>(()=>session.PaintRegions(200,[new(0,0)]));session.EndSave();
    }

    [Fact]
    public void ExportNativeFixture_ForBrowserAndFullGameChecks()
    {
        var session=Session();var key=session.AddTileRule(Region);var options=new JsonSerializerOptions(JsonSerializerDefaults.Web);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"lighting-tiles.fixture.json"),new JsonObject{["event"]=session.WorkingState["events"]![1]!.DeepClone(),["rule"]=JsonSerializer.SerializeToNode(Assert.Single(session.GetTileRules()),options)}.ToJsonString());
    }

    [Fact]
    public void CreationFromPickedCell_AssignsRegionAndHelperInOneUndoStep()
    {
        var session=Session();var before=session.OriginalState;session.AddTileRule(Region,new(3,4));
        Assert.Equal(200,session.WorkingState["data"]![(5*10+4)*12+3]!.GetValue<int>());Assert.Single(session.GetTileRules());
        Assert.True(session.Undo());Assert.True(JsonNode.DeepEquals(before,session.WorkingState));Assert.False(session.CanUndo);
        Assert.True(session.Redo());var protectedState=session.WorkingState.DeepClone();
        Assert.Throws<InvalidOperationException>(()=>session.AddTileRule(Region,new(3,4)));Assert.True(JsonNode.DeepEquals(protectedState,session.WorkingState));
    }
}
