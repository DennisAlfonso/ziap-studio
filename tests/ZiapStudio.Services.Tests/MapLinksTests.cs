using System.Text;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class MapLinksTests
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool Running; public bool IsRpgMakerRunning() => Running; }
    private static JsonObject Command(int code, params int[] args) => new() { ["code"] = code, ["indent"] = 0, ["parameters"] = new JsonArray(args.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray()) };
    private static JsonObject Event(int id, int x, int y, params JsonObject[] commands) => new() { ["id"] = id, ["name"] = "Porta " + id, ["note"] = "keep", ["x"] = x, ["y"] = y,
        ["pages"] = new JsonArray(new JsonObject { ["trigger"] = 1, ["conditions"] = new JsonObject { ["switch1Valid"] = true, ["switch1Id"] = 1 }, ["list"] = new JsonArray(commands.Select(c => (JsonNode)c).ToArray()) }) };
    private static JsonObject Map(params JsonObject[] events) => new() { ["width"] = 6, ["height"] = 4, ["tilesetId"] = 1, ["scrollType"] = 0, ["note"] = "unaltered geometry", ["data"] = new JsonArray(Enumerable.Repeat(0, 144).Select(n => (JsonNode?)JsonValue.Create(n)).ToArray()),
        ["events"] = new JsonArray(new JsonNode?[] { null }.Concat(events).ToArray()) };
    private static (MapLinksService Service, Maker Maker) Setup(TestWorkspace w, bool reciprocal = false)
    {
        w.WriteFile("data/MapInfos.json", "[null,{\"id\":1,\"name\":\"Casa\"},{\"id\":2,\"name\":\"Piazza\"},{\"id\":4,\"name\":\"Assente\"}]");
        w.WriteFile("data/System.json", "{\"switches\":[\"\",\"Cancello\"],\"variables\":[\"\",\"Mappa\",\"X\",\"Y\"]}");
        var commands = new[] { Command(201, 0, 2, 2, 2, 4, 0), Command(201, 0, 2, 9, 0, 2, 0), Command(201, 0, 4, 0, 0, 2, 0), Command(201, 1, 1, 2, 3, 0, 0), Command(117, 1),
            new JsonObject { ["code"] = 355, ["parameters"] = new JsonArray("if (true) {") }, new JsonObject { ["code"] = 655, ["parameters"] = new JsonArray("$gamePlayer.reserveTransfer(2, 0, 0); }") } };
        w.WriteFile("data/Map001.json", Map(Event(1, 1, 1, commands)).ToJsonString());
        var target = Map(reciprocal ? [Event(1, 2, 2, Command(201, 0, 1, 1, 1, 2, 0))] : []);
        w.WriteFile("data/Map002.json", target.ToJsonString());
        w.WriteFile("data/CommonEvents.json", new JsonArray(null,
            new JsonObject { ["id"] = 1, ["name"] = "A", ["trigger"] = 0, ["list"] = new JsonArray(Command(117, 2)) },
            new JsonObject { ["id"] = 2, ["name"] = "B", ["trigger"] = 0, ["list"] = new JsonArray(Command(201, 0, 2, 4, 3, 2, 0), Command(117, 1)) },
            new JsonObject { ["id"] = 3, ["name"] = "Unused", ["trigger"] = 0, ["list"] = new JsonArray(Command(201, 0, 1, 2, 3, 0, 0)) }).ToJsonString());
        var maker = new Maker(); var files = new FileSystemService(); var coordinator = new ProjectWriteCoordinator(files, processMonitor: new RpgMakerProcessMonitor(maker)); coordinator.OpenProject(w.RootPath);
        return (new(files, coordinator), maker);
    }
    private static Task<MapLinksWorkspaceDocument> Load(MapLinksService s, TestWorkspace w) => s.LoadAsync(w.RootPath, new() { DisplayName = "Links", ResourceId = new("maplinks://workspace/") });
    private static JsonObject First(MapLinksWorkspaceDocument doc) => doc.Catalog["links"]!.AsArray().OfType<JsonObject>().First(l => l["id"]!.GetValue<string>() == "m1/e1/p1/0");
    private static JsonObject Return() => new() { ["name"] = "Ritorno a casa", ["eventX"] = 3, ["eventY"] = 2, ["returnX"] = 1, ["returnY"] = 2, ["trigger"] = 0, ["direction"] = 8 };

    [Fact]
    public async Task IndexDistinguishesFixedVariableScriptAndCommonContextWithCycles()
    {
        using var w = new TestWorkspace(); var (s, _) = Setup(w); var before = Directory.GetFiles(w.RootPath, "*", SearchOption.AllDirectories);
        var doc = await Load(s, w); var links = doc.Catalog["links"]!.AsArray().OfType<JsonObject>().ToArray();
        Assert.Equal(7, links.Length); Assert.Equal(2, links.Count(l => l["issues"]!.AsArray().Count > 0));
        var variable = Assert.Single(links.Where(l => l["kind"]!.GetValue<string>() == "variable")); Assert.Null(variable["targetMapId"]); Assert.Equal("[1,2,3]", variable["variables"]!.ToJsonString());
        Assert.Single(links.Where(l => l["kind"]!.GetValue<string>() == "script"));
        var nested = Assert.Single(links.Where(l => l["commonEventId"]!.GetValue<int>() == 2)); Assert.Equal(1, nested["sourceMapId"]!.GetValue<int>()); Assert.Equal(1, nested["eventId"]!.GetValue<int>());
        Assert.Contains("Cancello", nested["conditions"]!.GetValue<string>()); Assert.True(nested["nested"]!.GetValue<bool>());
        Assert.Contains(doc.Catalog["diagnostics"]!.AsArray(), n => n!.GetValue<string>().Contains("ciclico"));
        Assert.Single(links.Where(l => l["sourceMapId"]!.GetValue<int>() == 0)); Assert.Equal(links.Length, links.Select(l => l["id"]!.GetValue<string>()).Distinct().Count());
        Assert.Equal(before, Directory.GetFiles(w.RootPath, "*", SearchOption.AllDirectories));
    }
    [Fact]
    public async Task NearbyReciprocalTransfersAreCandidatesWithoutAssumingTheyAreRequired()
    {
        using var w = new TestWorkspace(); var (s, _) = Setup(w, true); var doc = await Load(s, w);
        Assert.Single(First(doc)["returnCandidates"]!.AsArray());
        Assert.Empty(First(doc)["issues"]!.AsArray());
    }
    [Fact]
    public async Task MapOnDiskOutsideMapInfosRemainsNavigableAndIsReported()
    {
        using var w = new TestWorkspace(); var (s, _) = Setup(w); w.WriteFile("data/Map003.json", Map().ToJsonString());
        var doc = await Load(s, w);
        Assert.Contains(doc.Catalog["maps"]!.AsArray(), m => m!["id"]!.GetValue<int>() == 3 && m["exists"]!.GetValue<bool>());
        Assert.Contains(doc.Catalog["diagnostics"]!.AsArray(), m => m!.GetValue<string>().Contains("Map003.json presente"));
    }
    [Fact]
    public async Task ProposalIsReadOnlyAndCommitAppendsAnMZEventPreservingNativeBytesAndHoles()
    {
        using var w = new TestWorkspace(); var (s, _) = Setup(w);
        var target = Map(Event(1, 0, 0, Command(0))); target["events"]!.AsArray().Add(null);
        var originalText = "{\r\n\"events\": " + target["events"]!.ToJsonString() + ",\r\n\"width\":6,\"height\":4,\"note\":\"keep exact\",\"tilesetId\":1,\"data\":" + target["data"]!.ToJsonString() + "\r\n}";
        var bytes = Encoding.UTF8.Preamble.ToArray().Concat(Encoding.UTF8.GetBytes(originalText)).ToArray(); w.WriteBytes("data/Map002.json", bytes);
        var doc = await Load(s, w); var proposal = await s.PrepareReturnAsync(doc, First(doc)["id"]!.GetValue<string>(), Return());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(w.RootPath, "data/Map002.json"))); Assert.Equal(3, proposal.EventId);
        Assert.Equal("[0,1,1,2,8,0]", proposal.Event["pages"]![0]!["list"]![0]!["parameters"]!.ToJsonString());
        await s.CommitReturnAsync(doc, proposal);
        var saved = await File.ReadAllBytesAsync(Path.Combine(w.RootPath, "data/Map002.json")); Assert.True(saved.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        var restored = JsonNode.Parse(Encoding.UTF8.GetString(saved.AsSpan(3)))!.AsObject(); restored["events"]!.AsArray().RemoveAt(3);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(originalText), restored));
        var newText = Encoding.UTF8.GetString(saved.AsSpan(3)); var appended = ",\r\n" + proposal.Event.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        Assert.Equal(originalText, newText.Replace(appended, ""));
        var reopened = await Load(s, w); Assert.Single(First(reopened)["returnCandidates"]!.AsArray());
    }
    [Theory]
    [InlineData("eventX", 6)] [InlineData("returnY", 4)] [InlineData("trigger", 3)] [InlineData("direction", 5)]
    public async Task InvalidReturnDoesNotWrite(string key, int value)
    {
        using var w = new TestWorkspace(); var (s, _) = Setup(w); var doc = await Load(s, w); var r = Return(); r[key] = value;
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.PrepareReturnAsync(doc, First(doc)["id"]!.GetValue<string>(), r));
    }
    [Fact]
    public async Task RejectsOccupiedTilesAndImmediateTouchReturnLoops()
    {
        using var w = new TestWorkspace(); var (s, _) = Setup(w, true); var doc = await Load(s, w); var r = Return(); r["eventX"] = 2;
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.PrepareReturnAsync(doc, First(doc)["id"]!.GetValue<string>(), r));
        r["trigger"] = 1;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => s.PrepareReturnAsync(doc, First(doc)["id"]!.GetValue<string>(), r)); Assert.Contains("subito", error.Message);
        r["eventX"] = 3; r["returnY"] = 1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.PrepareReturnAsync(doc, First(doc)["id"]!.GetValue<string>(), r));
        r["trigger"] = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.PrepareReturnAsync(doc, First(doc)["id"]!.GetValue<string>(), r));
    }
    [Theory]
    [InlineData("data/Map001.json")] [InlineData("data/Map002.json")] [InlineData("data/CommonEvents.json")] [InlineData("data/MapInfos.json")]
    public async Task SourceChangesInvalidatePreparedReturn(string path)
    {
        using var w = new TestWorkspace(); var (s, _) = Setup(w); var doc = await Load(s, w); var proposal = await s.PrepareReturnAsync(doc, First(doc)["id"]!.GetValue<string>(), Return());
        await File.AppendAllTextAsync(Path.Combine(w.RootPath, path), " "); var before = await File.ReadAllBytesAsync(Path.Combine(w.RootPath, "data/Map002.json"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.CommitReturnAsync(doc, proposal)); Assert.Equal(before, await File.ReadAllBytesAsync(Path.Combine(w.RootPath, "data/Map002.json")));
    }
    [Fact]
    public async Task MakerMayBeOpenForReadingButBlocksNativeEventCreation()
    {
        using var w = new TestWorkspace(); var (s, maker) = Setup(w); maker.Running = true; var doc = await Load(s, w);
        var proposal = await s.PrepareReturnAsync(doc, First(doc)["id"]!.GetValue<string>(), Return());
        await Assert.ThrowsAsync<ProjectWriteException>(() => s.CommitReturnAsync(doc, proposal));
        maker.Running = false;
        await Assert.ThrowsAsync<ProjectWriteException>(() => s.CommitReturnAsync(doc, proposal));
        await s.RevalidateAsync(doc); await s.CommitReturnAsync(doc, proposal);
    }
}
