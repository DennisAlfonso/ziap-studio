using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Lighting;
using ZiapStudio.Services.Lighting;

namespace ZiapStudio.Services.Tests;

public sealed class LightingSourceOperationsTests
{
    private static LightingMapSession Session()
    {
        var root = new JsonObject { ["width"] = 20, ["height"] = 20, ["note"] = "", ["data"] = new JsonArray(), ["events"] = new JsonArray((JsonNode?)null) };
        var session = new LightingMapSession(8, root, new DocumentSourceSnapshot(), "cl");
        session.AddLight(2, 3); session.AddLight(4, 5);
        return new(8, session.WorkingState, new DocumentSourceSnapshot(), "cl");
    }

    [Fact]
    public void Delete_PreservesSlotsOtherEventsAndBytes_AndSupportsUndoRedo()
    {
        var session = Session(); var before = session.OriginalState;
        Assert.True(session.GetSourceActions("1:note").CanDelete);
        session.DeleteLight("1:note");
        Assert.Null(session.WorkingState["events"]![1]); Assert.Equal(3, session.WorkingState["events"]!.AsArray().Count);
        Assert.True(JsonNode.DeepEquals(before["events"]![2], session.WorkingState["events"]![2]));
        var patched = LightingJsonPatcher.Apply(Encoding.UTF8.GetBytes(before.ToJsonString()), session.WorkingState);
        Assert.Contains(before["events"]![2]!.ToJsonString(), Encoding.UTF8.GetString(patched));
        Assert.True(session.Undo()); Assert.False(session.IsDirty); Assert.True(JsonNode.DeepEquals(before, session.WorkingState));
        Assert.True(session.Redo()); Assert.Null(session.WorkingState["events"]![1]);
        session.AddLight(7, 8); Assert.Equal(3, session.WorkingState["events"]![3]!["id"]!.GetValue<int>()); Assert.Null(session.WorkingState["events"]![1]);
    }

    [Fact]
    public void Ownership_SupportsRenamedAndLegacyZiapLights_ButNotUnownedEmptyEvents()
    {
        var session = Session(); session.WorkingState["events"]![1]!["name"] = "Lanterna rinominata";
        Assert.True(session.GetSourceActions("1:note").CanDelete);
        var ev = session.WorkingState["events"]![2]!;
        ev["pages"]![0]!["list"] = new JsonArray(new JsonObject { ["code"] = 0, ["indent"] = 0, ["parameters"] = new JsonArray() });
        Assert.True(session.GetSourceActions("2:note").CanDelete); // Legacy name + complete empty shape.
        ev["name"] = "Evento esistente";
        Assert.False(session.GetSourceActions("2:note").CanDelete);
        Assert.Throws<InvalidOperationException>(() => session.DeleteLight("2:note"));
    }

    [Theory]
    [InlineData("dialog")][InlineData("script")][InlineData("plugin")][InlineData("page")][InlineData("image")]
    [InlineData("note")][InlineData("route")][InlineData("customEventField")][InlineData("customPageField")]
    public void OwnershipMarkerOrZiapName_NeverOverridesOtherContents(string kind)
    {
        var session = Session(); var ev = session.WorkingState["events"]![1]!; var page = ev["pages"]![0]!;
        switch (kind)
        {
            case "dialog": AddCommand(101); break;
            case "script": AddCommand(355); break;
            case "plugin": AddCommand(357); break;
            case "page": ev["pages"]!.AsArray().Add(page.DeepClone()); break;
            case "image": page["image"]!["characterName"] = "People1"; break;
            case "note": ev["note"] = ev["note"]!.GetValue<string>() + "\n<Quest: 7>"; break;
            case "route": page["moveRoute"]!["list"]!.AsArray().Insert(0, new JsonObject { ["code"] = 1, ["parameters"] = new JsonArray() }); break;
            case "customEventField": ev["questData"] = new JsonObject { ["id"] = 7 }; break;
            case "customPageField": page["customScript"] = "doSomething();"; break;
        }
        var before = session.WorkingState.DeepClone();
        Assert.False(session.GetSourceActions("1:note").CanDelete);
        Assert.Throws<InvalidOperationException>(() => session.DeleteLight("1:note"));
        Assert.True(JsonNode.DeepEquals(before, session.WorkingState));
        void AddCommand(int code) => page["list"]!.AsArray().Insert(1, new JsonObject { ["code"] = code, ["indent"] = 0, ["parameters"] = new JsonArray("Other contents") });
    }

    [Fact]
    public void ManagedConditions_AreRecognizedButModifiedControllersAreProtected()
    {
        var session = Session(); session.SetWhen("1:note", [new("switch", 1, "on")]);
        Assert.True(session.GetSourceActions("1:note").CanDelete);
        session.WorkingState["events"]![1]!["name"] = "Torcia";
        session.SetWhen("1:note", []); Assert.True(session.GetSourceActions("1:note").CanDelete);
        session.SetWhen("1:note", [new("switch", 1, "on")]);
        session.WorkingState["events"]![1]!["pages"]![0]!["list"]!.AsArray().Insert(1, new JsonObject { ["code"] = 355, ["indent"] = 0, ["parameters"] = new JsonArray("Other code") });
        Assert.False(session.GetSourceActions("1:note").CanDelete);
        Assert.Throws<InvalidOperationException>(() => session.DeleteLight("1:note"));
    }

    [Fact]
    public void CopyGameplayPage_TransfersOnlyTheLightTag_AndSnapshotsItAtCopyTime()
    {
        var session = Session(); var original = session.WorkingState["events"]![1]!;
        original["name"] = "NPC con dialogo"; original["note"] = "<Quest: 3>";
        original["pages"]![0]!["image"]!["characterName"] = "People1";
        original["pages"]![0]!["list"] = new JsonArray(
            new JsonObject { ["code"] = 108, ["indent"] = 0, ["parameters"] = new JsonArray("<cl: fire 210 #ffaa55 B30 D4 night shared>") },
            new JsonObject { ["code"] = 101, ["indent"] = 0, ["parameters"] = new JsonArray("Dialogo") },
            new JsonObject { ["code"] = 355, ["indent"] = 0, ["parameters"] = new JsonArray("doSomething();") },
            new JsonObject { ["code"] = 0, ["indent"] = 0, ["parameters"] = new JsonArray() });
        var copy = session.CaptureLightCopy("1:page:0");
        session.SetTag("1:page:0", "light 30 #ffffff"); var unchanged = original.DeepClone();
        Assert.Equal("3:note", session.PasteLight(copy, 7, 8));
        var ev = session.WorkingState["events"]![3]!;
        Assert.True(JsonNode.DeepEquals(unchanged, session.WorkingState["events"]![1]));
        Assert.Equal(7, ev["x"]!.GetValue<int>()); Assert.Equal(8, ev["y"]!.GetValue<int>());
        Assert.Equal("<cl: fire 210 #ffaa55 B30 D4 night shared>", ev["note"]!.GetValue<string>());
        Assert.Equal("", ev["pages"]![0]!["image"]!["characterName"]!.GetValue<string>());
        Assert.Equal(new[] { 108, 0 }, ev["pages"]![0]!["list"]!.AsArray().Select(c => c!["code"]!.GetValue<int>()));
        Assert.True(session.GetSourceActions("3:note").CanDelete);
        Assert.True(session.Undo()); Assert.Equal(3, session.WorkingState["events"]!.AsArray().Count);
        Assert.True(session.Redo()); Assert.Equal(4, session.WorkingState["events"]!.AsArray().Count);
    }

    [Fact]
    public void CopyConditions_GetsIndependentIdsAndRemapsOnlyItsOwnSelfSwitch()
    {
        var session = Session();
        session.SetWhen("1:note", [new("switch", 1, "on"), new("variable", 1, "ge", 5), new("selfSwitch", 1, "on", Letter: "A"), new("selfSwitch", 2, "off", Letter: "B")], "D", true);
        var copy = session.CaptureLightCopy("1:note"); var before = session.WorkingState.DeepClone();
        session.PasteLight(copy, 7, 8, "D", true);
        var first = session.GetWhen("3:note");
        Assert.True(first.Supported); Assert.NotEqual(session.GetWhen("1:note").LightId, first.LightId);
        Assert.Equal(3, first.Conditions[2].TargetId); Assert.Equal(2, first.Conditions[3].TargetId);
        session.PasteLight(copy, 9, 10, "D", true); Assert.NotEqual(first.LightId, session.GetWhen("4:note").LightId);
        Assert.True(JsonNode.DeepEquals(before["events"]![1], session.WorkingState["events"]![1]));
        Assert.True(session.Undo()); Assert.True(session.Undo()); Assert.True(JsonNode.DeepEquals(before, session.WorkingState));
    }

    [Fact]
    public void CopyFlashlight_PreservesItsFollowEventDirectionWithoutCopyingGraphics()
    {
        var session = Session(); session.SetTag("1:note", "flashlight L8 W12 #ffeecc on D0");
        session.WorkingState["events"]![1]!["pages"]![0]!["image"]!["characterName"] = "People1";
        session.WorkingState["events"]![1]!["pages"]![0]!["image"]!["direction"] = 6;
        var copy = session.CaptureLightCopy("1:note"); Assert.Equal(6, copy.Direction);
        var key = session.PasteLight(copy, 8, 8);
        Assert.Equal(6, session.WorkingState["events"]![3]!["pages"]![0]!["image"]!["direction"]!.GetValue<int>());
        Assert.Equal("", session.WorkingState["events"]![3]!["pages"]![0]!["image"]!["characterName"]!.GetValue<string>());
        Assert.Equal("flashlight L8 W12 #ffeecc on D0", session.GetSources().Single(s => s.Key == key).Tag);
        Assert.Equal(8, session.CaptureLightCopy("1:note", 8).Direction); // Current runtime facing, if provided.
        Assert.Throws<InvalidOperationException>(() => session.CaptureLightCopy("1:note", 5));
    }

    [Fact]
    public void FailedPasteOrDelete_IsAtomicAndCannotRunWhileSaving()
    {
        var session = Session(); session.SetWhen("1:note", [new("selfSwitch", 2, "on")]);
        var copy = session.CaptureLightCopy("1:note"); session.DeleteLight("2:note"); var before = session.WorkingState.DeepClone();
        Assert.Throws<InvalidOperationException>(() => session.PasteLight(copy, 4, 4)); // Reference was deleted after copying.
        Assert.Throws<InvalidOperationException>(() => session.PasteLight(copy, 20, 4));
        Assert.Throws<InvalidOperationException>(() => session.PasteLight(copy with { MapId = 9 }, 4, 4));
        Assert.Throws<InvalidOperationException>(() => session.DeleteLight("99:note"));
        session.BeginSave();
        Assert.Throws<InvalidOperationException>(() => session.PasteLight(copy, 4, 4));
        Assert.Throws<InvalidOperationException>(() => session.DeleteLight("1:note"));
        session.EndSave(); Assert.True(JsonNode.DeepEquals(before, session.WorkingState));
        Assert.True(session.Undo()); Assert.NotNull(session.WorkingState["events"]![2]);
    }

    [Fact]
    public void ExportOperationsFixture_ForRealEngineIntegration()
    {
        var session = Session(); session.SetWhen("2:note", [new("switch", 1, "on"), new("variable", 1, "ge", 5), new("selfSwitch", 1, "on")], "D", true);
        var copy = session.CaptureLightCopy("2:note"); var copies = new JsonArray();
        for (var i = 0; i < 2; i++)
        {
            var key = session.PasteLight(copy, 7 + i, 8, "D", true); var index = int.Parse(key.Split(':')[0]);
            copies.Add(new JsonObject { ["event"] = session.WorkingState["events"]![index]!.DeepClone(), ["when"] = JsonSerializer.SerializeToNode(session.GetWhen(key), new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
            Assert.True(session.GetSourceActions(key).CanDelete);
        }
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "lighting-operations.fixture.json"), new JsonObject { ["controlledCopies"] = copies }.ToJsonString());
    }
}
