using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Lighting;
using ZiapStudio.Services.Lighting;

namespace ZiapStudio.Services.Tests;

public sealed class LightingConditionsTests
{
    private static LightingMapSession Session()
    {
        var map = new JsonObject { ["width"] = 10, ["height"] = 10, ["note"] = "", ["data"] = new JsonArray(), ["events"] = new JsonArray((JsonNode?)null) };
        var session = new LightingMapSession(8, map, new DocumentSourceSnapshot(), "cl");
        session.AddLight(2, 3); session.AddLight(4, 5);
        return new(8, session.WorkingState, new DocumentSourceSnapshot(), "cl");
    }
    private static readonly LightingCondition[] Rules = [new("switch", 1, "on"), new("variable", 1, "ge", 5), new("selfSwitch", 1, "on", Letter: "A")];

    [Fact]
    public void DedicatedLight_UsesNativeBranchesAndOriginalPluginCommands_RoundTripsWithAtomicHistory()
    {
        var session = Session(); var original = session.OriginalState;
        Assert.True(session.GetWhen("2:note").Supported);
        session.SetWhen("2:note", Rules, "D", true);
        var state = session.GetWhen("2:note");
        Assert.True(state.Supported); Assert.Equal(Rules, state.Conditions); Assert.StartsWith("ziap_8_2_", state.LightId);
        var ev = session.WorkingState["events"]![2]!;
        Assert.Equal(4, ev["pages"]![0]!["trigger"]!.GetValue<int>());
        var list = ev["pages"]![0]!["list"]!.AsArray();
        Assert.Equal(3, list.Count(c => c?["code"]?.GetValue<int>() == 111));
        Assert.Contains(list, c => c?["code"]?.GetValue<int>() == 111 && c["parameters"]![0]!.GetValue<int>() == 12 && c["parameters"]![1]!.GetValue<string>() == "$gameSelfSwitches.value([8,1,\"A\"]) === true");
        Assert.All(list.Where(c => c?["code"]?.GetValue<int>() == 357), c =>
        {
            Assert.Equal("Community_Lighting_MZ", c!["parameters"]![0]!.GetValue<string>());
            Assert.Equal("activateById", c["parameters"]![1]!.GetValue<string>());
            Assert.Equal(state.LightId, c["parameters"]![3]!["id"]!.GetValue<string>());
        });
        Assert.Empty(session.GetCommands()); // Generated controllers cannot be edited as ambient commands.
        Assert.True(JsonNode.DeepEquals(original["events"]![1], session.WorkingState["events"]![1]));
        var bytes = LightingJsonPatcher.Apply(System.Text.Encoding.UTF8.GetBytes(original.ToJsonString()), session.WorkingState);
        var reopened = new LightingMapSession(8, JsonNode.Parse(bytes)!.AsObject(), new DocumentSourceSnapshot(), "cl");
        Assert.Equal(Rules, reopened.GetWhen("2:note").Conditions);
        Assert.True(session.Undo()); Assert.False(session.IsDirty); Assert.True(JsonNode.DeepEquals(original, session.WorkingState));
        Assert.True(session.Redo()); Assert.Equal(state.LightId, session.GetWhen("2:note").LightId);
    }

    [Fact]
    public void EditingAndRemovingRules_PreservesLightSettingsAndUsesOneHistoryEntry()
    {
        var session = Session(); session.SetWhen("2:note", Rules);
        var id = session.GetWhen("2:note").LightId!;
        session.SetTag("2:note", "fire 210 #ffaabb B30 D4 night " + id);
        session.SetWhen("2:note", [new("switch", 4, "off")]);
        Assert.Equal(id, session.GetWhen("2:note").LightId);
        session.SetWhen("2:note", []);
        Assert.Equal("fire 210 #ffaabb B30 D4 night", session.GetSources().Single(s => s.Key == "2:note").Tag);
        Assert.Empty(session.GetWhen("2:note").Conditions); Assert.True(session.GetWhen("2:note").Supported);
        Assert.Equal(0, session.WorkingState["events"]![2]!["pages"]![0]!["trigger"]!.GetValue<int>());
        Assert.True(session.Undo()); Assert.Single(session.GetWhen("2:note").Conditions);
    }

    [Theory]
    [InlineData("commands")][InlineData("graphic")][InlineData("movement")][InlineData("route")]
    [InlineData("pages")][InlineData("pageCondition")][InlineData("otherTag")][InlineData("customId")]
    public void ExistingEventContents_CannotBeConvertedEvenWhenNamedZiap(string content)
    {
        var session = Session(); var ev = session.WorkingState["events"]![2]!; var page = ev["pages"]![0]!;
        ev["name"] = "ZIAP · Luce";
        switch (content)
        {
            case "commands": page["list"]!.AsArray().Insert(0, new JsonObject { ["code"] = 101, ["indent"] = 0, ["parameters"] = new JsonArray("", 0, 0, 2, "") }); break;
            case "graphic": page["image"]!["characterName"] = "People1"; break;
            case "movement": page["moveType"] = 1; break;
            case "route": page["moveRoute"]!["list"]!.AsArray().Insert(0, new JsonObject { ["code"] = 1, ["parameters"] = new JsonArray() }); break;
            case "pages": ev["pages"]!.AsArray().Add(page.DeepClone()); break;
            case "pageCondition": page["conditions"]!["switch1Valid"] = true; break;
            case "otherTag": ev["note"] = ev["note"]!.GetValue<string>() + "\n<Quest: 3>"; break;
            case "customId": ev["note"] = "<cl: light 150 #ffe599 B25 lantern>"; break;
        }
        session = new(8, session.WorkingState, new DocumentSourceSnapshot(), "cl");
        var before = session.WorkingState.DeepClone();
        Assert.False(session.GetWhen("2:note").Supported);
        Assert.Throws<InvalidOperationException>(() => session.SetWhen("2:note", Rules));
        Assert.True(JsonNode.DeepEquals(before, session.WorkingState)); Assert.False(session.IsDirty);
    }

    [Fact]
    public void ModifiedManagedCommands_AndForgedMetadata_DoNotBypassContentProtection()
    {
        var session = Session(); session.SetWhen("2:note", Rules);
        var list = session.WorkingState["events"]![2]!["pages"]![0]!["list"]!.AsArray();
        list.Insert(1, new JsonObject { ["code"] = 355, ["indent"] = 0, ["parameters"] = new JsonArray("doSomething();") });
        Assert.False(session.GetWhen("2:note").Supported);
        Assert.Throws<InvalidOperationException>(() => session.SetWhen("2:note", []));
        list[0]!["parameters"]![0] = "ZIAP_LIGHT_CONDITIONS_V1 {\"lightId\":\"ziap_8_2_00000000000000000000000000000000\",\"conditions\":[{\"kind\":\"script\",\"targetId\":1,\"operator\":\"on\"}]}";
        Assert.False(session.GetWhen("2:note").Supported);
    }

    [Fact]
    public void InvalidReferencesAndKillSwitchAutoFeedback_AreRejectedWithoutEdits()
    {
        var session = Session();
        foreach (var condition in new[] { new LightingCondition("switch", 0, "on"), new("selfSwitch", 99, "on"), new("selfSwitch", 1, "on", Letter: "E"), new("variable", 1, "script"), new("script", 1, "on") })
            Assert.Throws<InvalidOperationException>(() => session.SetWhen("2:note", [condition]));
        Assert.Throws<InvalidOperationException>(() => session.SetWhen("2:note", [new("selfSwitch", 2, "on", Letter: "D")], "D", true));
        Assert.Throws<InvalidOperationException>(() => session.SetWhen("2:note", Enumerable.Repeat(Rules[0], 9).ToArray()));
        Assert.False(session.IsDirty);
        session.BeginSave(); Assert.Throws<InvalidOperationException>(() => session.SetWhen("2:note", Rules)); session.EndSave();
        session.SetWhen("2:note", [new("selfSwitch", 1, "on", Letter: "D")], "D", true); // Other events are only read.
        Assert.True(session.GetWhen("2:note").Supported);
    }

    [Fact]
    public void ReservedLightId_CannotBeChangedWhileConditionsAreActive()
    {
        var session = Session(); session.SetWhen("2:note", Rules); var before = session.WorkingState.DeepClone();
        Assert.Throws<InvalidOperationException>(() => session.SetTag("2:note", "light 150 #fff"));
        Assert.Throws<InvalidOperationException>(() => session.SetTag("2:note", "light 150 #fff otherid " + session.GetWhen("2:note").LightId));
        Assert.True(JsonNode.DeepEquals(before, session.WorkingState));
    }

    [Theory]
    [InlineData("light 150 #fff on")]
    [InlineData("light 150 #fff D4 day night")]
    [InlineData("flashlight L8 W12 #fff on off")]
    [InlineData("flashlight L8 W12 #fff B25")]
    public void TokensThatThePluginCouldTreatAsAnExistingId_AreNotConverted(string tag)
    {
        var session = Session(); session.SetTag("2:note", tag);
        Assert.False(session.GetWhen("2:note").Supported);
        Assert.Throws<InvalidOperationException>(() => session.SetWhen("2:note", Rules));
    }

    [Theory]
    [InlineData("fire 150 cycle #ff8800 60 #ff0000 40 B25 D4 night")]
    [InlineData("flashlight L8 W12 #fff on D2 night X0.5 Y-0.25")]
    public void FireCyclesAndFlashlights_CanUseManagedConditions(string tag)
    {
        var session = Session(); session.SetTag("2:note", tag); session.SetWhen("2:note", Rules);
        Assert.True(session.GetWhen("2:note").Supported);
        Assert.StartsWith(tag + " ", session.GetSources().Single(s => s.Key == "2:note").Tag);
    }

    [Fact]
    public void ExportNativeControllerFixture_ForRealEngineIntegration()
    {
        var session = Session(); session.SetWhen("2:note", Rules, "D", true);
        var versions = new JsonArray();
        LightingCondition switchOn = new("switch", 1, "on"), variable = new("variable", 1, "ge", 5), selfSwitch = new("selfSwitch", 1, "on");
        foreach (var rules in new LightingCondition[][] { [switchOn], [switchOn with { Operator = "off" }], [switchOn, switchOn], [switchOn, variable with { Value = 0 }], [switchOn, variable], [switchOn, variable, switchOn], Rules, [switchOn, variable, selfSwitch with { Operator = "off" }] }
            .Concat(new[] { "eq", "ne", "ge", "gt", "le", "lt" }.Select(op => new[] { switchOn, variable with { Operator = op }, selfSwitch }))) Export(rules);
        Export([]);
        var fixture = Environment.GetEnvironmentVariable("ZIAP_LIGHTING_CONDITIONS_FIXTURE") ?? Path.Combine(AppContext.BaseDirectory, "lighting-conditions.fixture.json");
        File.WriteAllText(fixture, new JsonObject { ["mapId"] = 8, ["versions"] = versions }.ToJsonString());
        void Export(LightingCondition[] rules)
        {
            session.SetWhen("2:note", rules, "D", true);
            Assert.True(session.GetWhen("2:note").Supported);
            versions.Add(new JsonObject { ["event"] = session.WorkingState["events"]![2]!.DeepClone(), ["when"] = JsonSerializer.SerializeToNode(session.GetWhen("2:note"), new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
        }
    }
}
