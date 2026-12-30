using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Traversal;

namespace ZiapStudio.Services.Tests;

public sealed class TraversalTests
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool IsRpgMakerRunning() => false; }
    private const string File = "{\n  \"schema\": \"fhd.traversal/v1\",\n  \"nota\": \"mano\",\n  \"maps\": {\n    \"1\": {\n      \"tileCollision\": false,\n      \"surfaces\": [\n        {\"id\":\"suolo\",\"z\":0,\"x\":0,\"y\":0,\"w\":6,\"h\":4}\n      ],\n      \"walls\": [],\n      \"events\": {}\n    }\n  }\n}\n";

    private static (TraversalWorkspaceService Service, ZiapStudio.Core.Models.ZiapProject Project) Setup(TestWorkspace w, bool withFile = true)
    {
        w.WriteFile("data/MapInfos.json", "[null,{\"id\":1,\"name\":\"Prima\",\"order\":1},{\"id\":2,\"name\":\"Seconda\",\"order\":2}]");
        w.WriteFile("data/Map001.json", "{\"width\":6,\"height\":4,\"note\":\"<fusionTraversal:on>\",\"data\":[],\"events\":[null]}");
        w.WriteFile("data/Map002.json", "{\"width\":6,\"height\":4,\"note\":\"\",\"data\":[],\"events\":[null]}");
        w.WriteFile("js/plugins.js", "var $plugins = [{\"name\":\"zenkaiDevPlugins/FHD_TraversalMaps\",\"status\":true}];");
        if (withFile) w.WriteFile(TraversalFile.RelativePath, File);
        var files = new FileSystemService(); var coordinator = new ProjectWriteCoordinator(files, processMonitor: new RpgMakerProcessMonitor(new Maker())); coordinator.OpenProject(w.RootPath);
        return (new(files, new AtomicJsonFileWriter(files, coordinator)), new() { Id = "t", Name = "t", ProjectType = "rpgmaker-mz", Path = w.RootPath });
    }
    private static JsonObject Entry(string surfaces = "[{\"id\":\"a\",\"z\":0,\"x\":0,\"y\":0,\"w\":2,\"h\":2}]", string walls = "[]") =>
        JsonNode.Parse($"{{\"surfaces\":{surfaces},\"walls\":{walls}}}")!.AsObject();
    private static string Disk(TestWorkspace w) => System.IO.File.ReadAllText(Path.Combine(w.RootPath, "data", "fusion", "traversal.json"));

    [Fact]
    public async Task LoadsMapsNotesAndPlugin()
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        Assert.Equal(new[] { true, false }, doc.Maps.Select(m => m.Enabled));
        Assert.True(doc.RuntimeInstalled); Assert.NotNull(doc.ContentHash);
    }

    [Fact]
    public async Task SaveKeepsOtherMapsUnknownFieldsAndOneElementPerLine()
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        Assert.Equal(File, Encoding.UTF8.GetString(TraversalFile.Serialize(doc.Root)));
        var root = doc.Root.DeepClone().AsObject(); root["maps"]!["2"] = Entry();
        var hash = await s.SaveAsync(doc, root, doc.ContentHash);
        var text = Disk(w);
        Assert.Contains("\"nota\": \"mano\"", text); Assert.Contains("\"suolo\"", text);
        Assert.Contains("        {\"id\":\"a\",\"z\":0,\"x\":0,\"y\":0,\"w\":2,\"h\":2}\n", text);
        root["maps"]!.AsObject().Remove("2");
        await s.SaveAsync(doc, root, hash);
        Assert.Equal(File, Disk(w));
    }

    [Fact]
    public async Task CreatesTheFileAndRefusesToOverwriteExternalChanges()
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w, false);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        Assert.Null(doc.ContentHash);
        var root = doc.Root.DeepClone().AsObject(); root["maps"]!["1"] = Entry();
        var hash = await s.SaveAsync(doc, root, null);
        System.IO.File.AppendAllText(Path.Combine(w.RootPath, "data", "fusion", "traversal.json"), " ");
        var before = Disk(w);
        await Assert.ThrowsAnyAsync<Exception>(() => s.SaveAsync(doc, root, hash));
        Assert.Equal(before, Disk(w));
    }

    [Theory]
    [InlineData("[{\"id\":\"a\",\"x\":0,\"y\":0,\"w\":0,\"h\":1}]", "[]")]
    [InlineData("[{\"id\":\"a\",\"x\":5,\"y\":0,\"w\":2,\"h\":1}]", "[]")]
    [InlineData("[{\"id\":\"a\",\"x\":0,\"y\":0,\"w\":1,\"h\":1},{\"id\":\"a\",\"x\":0,\"y\":0,\"w\":1,\"h\":1}]", "[]")]
    [InlineData("[{\"id\":\"a\",\"x\":0,\"y\":0,\"w\":1,\"h\":1,\"ramp\":{\"axis\":\"z\",\"from\":0,\"to\":48}}]", "[]")]
    [InlineData("[{\"id\":\"a\",\"x\":0,\"y\":0,\"w\":\"2\",\"h\":1}]", "[]")]
    [InlineData("[]", "[{\"id\":\"p\",\"x\":0,\"y\":0,\"w\":1,\"h\":1,\"minZ\":48,\"maxZ\":48}]")]
    public async Task InvalidEntriesAreNotWritten(string surfaces, string walls)
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        var root = doc.Root.DeepClone().AsObject(); root["maps"]!["1"] = Entry(surfaces, walls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.SaveAsync(doc, root, doc.ContentHash));
        Assert.Equal(File, Disk(w));
    }

    [Theory]
    [InlineData("\"recovery\":{\"x\":9,\"y\":1}")]
    [InlineData("\"falls\":[{\"id\":\"f\",\"x\":0,\"y\":0,\"w\":2,\"h\":2}]")]
    [InlineData("\"falls\":[{\"id\":\"f\",\"x\":0,\"y\":0,\"w\":2,\"h\":2,\"to\":{\"mapId\":2,\"x\":5,\"y\":0,\"w\":2,\"h\":1}}]")]
    [InlineData("\"falls\":[{\"id\":\"f\",\"x\":0,\"y\":0,\"w\":2,\"h\":2,\"to\":{\"mapId\":7,\"x\":0,\"y\":0,\"w\":1,\"h\":1}}]")]
    [InlineData("\"falls\":[{\"id\":\"f\",\"x\":0,\"y\":0,\"w\":2,\"h\":2,\"theme\":\"lava\",\"to\":{\"mapId\":2,\"x\":0,\"y\":0,\"w\":1,\"h\":1}}]")]
    [InlineData("\"falls\":[{\"id\":\"f\",\"x\":0,\"y\":0,\"w\":2,\"h\":2,\"image\":\"../x\",\"to\":{\"mapId\":2,\"x\":0,\"y\":0,\"w\":1,\"h\":1}}]")]
    public async Task InvalidFallsAndSafePointsAreNotWritten(string extra)
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        var root = doc.Root.DeepClone().AsObject(); root["maps"]!["1"] = JsonNode.Parse("{\"surfaces\":[]," + extra + "}");
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.SaveAsync(doc, root, doc.ContentHash));
        Assert.Equal(File, Disk(w));
    }

    private const string Raft = "{\"id\":\"chiatta\",\"w\":2,\"h\":1,\"speed\":1.5,\"lift\":1.25,\"wait\":1.5,\"pingpong\":true,\"path\":[{\"x\":0,\"y\":0,\"z\":0},{\"x\":4,\"y\":3,\"z\":96,\"wait\":0}]}";

    [Fact]
    public async Task SavesAMovingPlatform()
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        var root = doc.Root.DeepClone().AsObject(); root["maps"]!["1"] = JsonNode.Parse("{\"surfaces\":[],\"platforms\":[" + Raft + "]}");
        await s.SaveAsync(doc, root, doc.ContentHash);
        Assert.Contains("        " + Raft + "\n", Disk(w));
    }

    [Fact]
    public async Task SavesThePlatformConditions()
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        var made = Raft.Replace("\"path\"", "\"when\":{\"switch\":12,\"variable\":3,\"atLeast\":2},\"path\"");
        var root = doc.Root.DeepClone().AsObject(); root["maps"]!["1"] = JsonNode.Parse("{\"surfaces\":[],\"platforms\":[" + made + "]}");
        await s.SaveAsync(doc, root, doc.ContentHash);
        Assert.Contains("        " + made + "\n", Disk(w));
    }

    [Theory]
    [InlineData("\"path\":[{\"x\":0,\"y\":0}]")]                                   // una tappa sola
    [InlineData("\"when\":5,\"path\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":0}]")]
    [InlineData("\"when\":{},\"path\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":0}]")]
    [InlineData("\"when\":{\"switch\":1.5},\"path\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":0}]")]
    [InlineData("\"when\":{\"variable\":3,\"atLeast\":\"due\"},\"path\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":0}]")]
    [InlineData("\"path\":[{\"x\":0,\"y\":0},{\"x\":5,\"y\":0}]")]                     // esce dalla mappa (6 caselle, larga 2)
    [InlineData("\"path\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":0,\"wait\":-1}]")]
    [InlineData("\"speed\":0,\"path\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":0}]")]
    [InlineData("\"wait\":-2,\"path\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":0}]")]
    [InlineData("\"pingpong\":\"sì\",\"path\":[{\"x\":0,\"y\":0},{\"x\":1,\"y\":0}]")]
    public async Task InvalidPlatformsAreNotWritten(string extra)
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        var root = doc.Root.DeepClone().AsObject();
        root["maps"]!["1"] = JsonNode.Parse("{\"surfaces\":[],\"platforms\":[{\"id\":\"m\",\"w\":2,\"h\":1," + extra + "}]}");
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.SaveAsync(doc, root, doc.ContentHash));
        Assert.Equal(File, Disk(w));
    }

    [Fact]
    public void HolesAreFreeShapesInsideTheMap()
    {
        JsonObject With(string hole) { var entry = Entry(); entry["holes"] = JsonNode.Parse($"[{hole}]"); return entry; }
        TraversalFile.ValidateEntry(With("{\"id\":\"buca-1\",\"points\":[[1,1],[5,1],[5,2],[2,2],[2,4],[1,4]]}"), 6, 4);
        foreach (var bad in new[]
        {
            "{\"id\":\"b\",\"points\":[[1,1],[2,1]]}",
            "{\"id\":\"b\",\"points\":[[1,1],[7,1],[2,2]]}",
            "{\"id\":\"b\",\"points\":[[1,1],[2],[2,2]]}",
            "{\"points\":[[1,1],[2,1],[2,2]]}",
        })
            Assert.Throws<InvalidOperationException>(() => TraversalFile.ValidateEntry(With(bad), 6, 4));
    }

    [Fact]
    public void PlatformNamesAreDifferentFromSurfaceNames()
    {
        var entry = JsonNode.Parse("{\"surfaces\":[{\"id\":\"chiatta\",\"x\":0,\"y\":0,\"w\":1,\"h\":1}],\"platforms\":[" + Raft + "]}")!.AsObject();
        Assert.Throws<InvalidOperationException>(() => TraversalFile.ValidateEntry(entry, 10, 10));
    }

    [Fact]
    public async Task SavesAFallTowardAnotherMap()
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        var root = doc.Root.DeepClone().AsObject();
        root["maps"]!["1"] = JsonNode.Parse("{\"surfaces\":[],\"recovery\":{\"x\":0.5,\"y\":0.5},\"falls\":[{\"id\":\"f\",\"x\":0,\"y\":0,\"w\":2,\"h\":2,\"to\":{\"mapId\":2,\"x\":1,\"y\":1,\"w\":2,\"h\":2,\"height\":420}}]}");
        await s.SaveAsync(doc, root, doc.ContentHash);
        Assert.Contains("\"to\":{\"mapId\":2", Disk(w));
    }

    [Fact]
    public async Task EnablingAMapTouchesOnlyItsNote()
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w);
        var path = Path.Combine(p.Path, "data", "Map001.json");
        var map = JsonNode.Parse(System.IO.File.ReadAllText(path))!.AsObject();
        map["note"] = "<altro>"; map["events"] = JsonNode.Parse("[null,{\"id\":1,\"note\":\"evento\"}]");
        var before = map.ToJsonString(); System.IO.File.WriteAllText(path, before);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        await s.EnableMapAsync(doc, 1);
        var after = System.IO.File.ReadAllText(path);
        var head = before.IndexOf("\"note\"", StringComparison.Ordinal);
        Assert.StartsWith(before[..head], after);
        Assert.EndsWith(before[before.IndexOf("\"events\"", StringComparison.Ordinal)..], after);
        Assert.Equal("<altro>\n<fusionTraversal:on>", JsonNode.Parse(after)!["note"]!.GetValue<string>());
        await s.EnableMapAsync(doc, 1);
        Assert.Equal(after, System.IO.File.ReadAllText(path));
    }

    private static void Engine(TestWorkspace w, string version) =>
        w.WriteFile("js/plugins/zenkaiDevPlugins/ZDP_FusionTraversal.js", $"(() => {{\n    const VERSION = \"{version}\";\n}})();\n");

    [Theory]
    [InlineData("0.28.0", false)]
    [InlineData("1.2.0", false)]
    [InlineData("0.27.1", true)]
    public async Task OnlyOlderEnginesNeedTheMapNote(string version, bool needsNote)
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w); Engine(w, version);
        Assert.Equal(needsNote, TraversalWorkspaceService.EngineNeedsNote(p.Path));
        var path = Path.Combine(p.Path, "data", "Map002.json"); var before = System.IO.File.ReadAllBytes(path);
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        Assert.Equal(needsNote, doc.EngineNeedsNote);
        Assert.Equal(new[] { true, !needsNote }, doc.Maps.Select(m => m.Enabled));
        await s.EnableMapAsync(doc, 2);
        Assert.Equal(needsNote, !before.AsSpan().SequenceEqual(System.IO.File.ReadAllBytes(path)));
    }

    [Fact]
    public void AnUnknownEngineKeepsTheNote()
    {
        using var w = new TestWorkspace(); var (_, p) = Setup(w);
        Assert.True(TraversalWorkspaceService.EngineNeedsNote(p.Path));
        w.WriteFile("js/plugins/zenkaiDevPlugins/ZDP_FusionTraversal.js", "// niente versione");
        Assert.True(TraversalWorkspaceService.EngineNeedsNote(p.Path));
    }

    [Fact]
    public async Task OpeningAFlatMapWritesNothingAndAnEmptyFloorIsRefused()
    {
        using var w = new TestWorkspace(); var (s, p) = Setup(w, false); Engine(w, "0.28.0");
        var maps = new[] { "Map001.json", "Map002.json" }.Select(n => Path.Combine(p.Path, "data", n)).ToArray();
        var before = maps.Select(System.IO.File.ReadAllText).ToArray();
        var doc = await s.LoadAsync(p, new() { DisplayName = "Quote", ResourceId = new("traversal://workspace/") });
        await s.MapAsync(doc, 2);
        Assert.Equal(before, maps.Select(System.IO.File.ReadAllText));
        Assert.False(System.IO.File.Exists(Path.Combine(p.Path, "data", "fusion", "traversal.json")));
        var root = doc.Root.DeepClone().AsObject(); root["maps"]!["2"] = Entry("[]");
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.SaveAsync(doc, root, doc.ContentHash));
        Assert.False(System.IO.File.Exists(Path.Combine(p.Path, "data", "fusion", "traversal.json")));
    }

    [Fact]
    public void RejectsAnotherSchema() => Assert.Throws<JsonException>(() => TraversalFile.Parse(Encoding.UTF8.GetBytes("{\"schema\":\"x\",\"maps\":{}}")));
}
