using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class MapMaterialLibraryTests
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool Running; public bool IsRpgMakerRunning() => Running; }
    private static (MapMaterialLibraryService Service, JsonArray Tilesets, Maker Maker) Setup(TestWorkspace w)
    {
        var files = new FileSystemService(); var maker = new Maker();
        var sets = new JsonArray { null };
        for (var id = 1; id <= 2; id++)
        {
            sets.Add(new JsonObject { ["id"] = id, ["name"] = "Source " + id,
                ["tilesetNames"] = new JsonArray(Enumerable.Repeat("sheet" + id, 9).Select(n => (JsonNode?)JsonValue.Create(n)).ToArray()),
                ["flags"] = new JsonArray(Enumerable.Repeat(0, 8192).Select(n => (JsonNode?)JsonValue.Create(n)).ToArray()) });
            w.WriteFile($"img/tilesets/sheet{id}.png", "image");
        }
        w.WriteFile("data/Map001.json", "{\"events\":[null],\"note\":\"keep\"}");
        return (new(files, new(files), null, new(maker)), sets, maker);
    }
    private static JsonObject Stamp() => new() { ["schema"] = "ziap.map-clipboard/v1", ["width"] = 2, ["height"] = 1,
        ["layers"] = new JsonArray(new JsonObject { ["z"] = 0, ["cells"] = new JsonArray(new JsonArray(1, 2823), new JsonArray(1, 0)) },
            new JsonObject { ["z"] = 2, ["cells"] = new JsonArray(new JsonArray(2, 1), new JsonArray(1, 0)) }) };
    private static JsonObject Material() => new() { ["fixed"] = false, ["brush"] = new JsonArray(new JsonArray(new JsonArray(2, 1), new JsonArray(2, 2))) };
    private static JsonObject Add(MapMaterialLibrarySession s, string kind = "stamp") => new() { ["hash"] = s.Hash, ["operation"] = "add", ["kind"] = kind,
        ["name"] = kind == "stamp" ? "Ingresso rovine" : "Arredi", ["category"] = "Rovine", ["payload"] = kind == "stamp" ? Stamp() : Material() };
    private static JsonObject Edit(MapMaterialLibrarySession s, string id, string operation = "edit") => new() { ["hash"] = s.Hash, ["operation"] = operation, ["id"] = id };

    [Fact]
    public async Task OpeningCreatesNoFiles_StampsAndMaterialsSurviveReopenAndMetadataEdits()
    {
        using var w = new TestWorkspace(); var (service, tilesets, _) = Setup(w); var before = Directory.GetFiles(w.RootPath, "*", SearchOption.AllDirectories);
        var s = await service.LoadAsync(w.RootPath); Assert.Empty(s.Data["entries"]!.AsArray()); Assert.Equal(before, Directory.GetFiles(w.RootPath, "*", SearchOption.AllDirectories));
        await service.MutateAsync(w.RootPath, s, Add(s), tilesets); await service.MutateAsync(w.RootPath, s, Add(s, "material"), tilesets);
        var reopened = await service.LoadAsync(w.RootPath); Assert.True(JsonNode.DeepEquals(s.Data, reopened.Data));
        var stamp = reopened.Data["entries"]![0]!; Assert.True(JsonNode.DeepEquals(Stamp(), stamp["payload"])); Assert.NotNull(stamp["sourceNames"]!["2"]);
        Assert.True(reopened.Data["entries"]![1]!["favorite"]!.GetValue<bool>());
        var id = stamp["id"]!.GetValue<string>(); var change = Edit(reopened, id); change["name"] = "Ingresso antico"; change["category"] = "Esterni"; change["favorite"] = true;
        await service.MutateAsync(w.RootPath, reopened, change, tilesets);
        var saved = await service.LoadAsync(w.RootPath); Assert.Equal("Ingresso antico", saved.Data["entries"]![0]!["name"]!.GetValue<string>()); Assert.Equal("Esterni", saved.Data["entries"]![0]!["category"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(Stamp(), saved.Data["entries"]![0]!["payload"]));
        await service.MutateAsync(w.RootPath, saved, Edit(saved, id, "remove"), tilesets); Assert.Single((await service.LoadAsync(w.RootPath)).Data["entries"]!.AsArray());
        Assert.Equal("{\"events\":[null],\"note\":\"keep\"}", File.ReadAllText(Path.Combine(w.RootPath, "data/Map001.json")));
    }

    [Fact]
    public async Task StampsKeepTheirTraversalQuotesAndRejectOnesOutsideTheStamp()
    {
        using var w = new TestWorkspace(); var (service, tilesets, _) = Setup(w); var s = await service.LoadAsync(w.RootPath);
        var request = Add(s);
        request["payload"]!["quotes"] = JsonNode.Parse("{\"surfaces\":[{\"id\":\"piano-1\",\"z\":48,\"x\":0,\"y\":0,\"w\":2,\"h\":1}],\"walls\":[]}");
        await service.MutateAsync(w.RootPath, s, request, tilesets);
        Assert.NotNull((await service.LoadAsync(w.RootPath)).Data["entries"]![0]!["payload"]!["quotes"]);
        var outside = Add(s); outside["payload"]!["quotes"] = JsonNode.Parse("{\"surfaces\":[{\"id\":\"a\",\"z\":0,\"x\":1,\"y\":0,\"w\":2,\"h\":1}]}");
        await Assert.ThrowsAnyAsync<Exception>(() => service.MutateAsync(w.RootPath, s, outside, tilesets));
    }

    [Theory]
    [InlineData("duplicateLayer")][InlineData("badShape")][InlineData("unknownSource")][InlineData("name")][InlineData("raggedBrush")]
    public async Task InvalidRequestsNeverPartiallyMutateLibrary(string fault)
    {
        using var w = new TestWorkspace(); var (service, tilesets, _) = Setup(w); var s = await service.LoadAsync(w.RootPath); await service.MutateAsync(w.RootPath, s, Add(s), tilesets);
        var before = s.Data.ToJsonString(); var bytes = File.ReadAllBytes(Path.Combine(w.RootPath, MapMaterialLibraryService.RelativePath)); var request = Add(s);
        if (fault == "duplicateLayer") request["payload"]!["layers"]![1]!["z"] = 0;
        if (fault == "badShape") request["payload"]!["layers"]![0]!["cells"]![0]![1] = 4352 + 47;
        if (fault == "unknownSource") request["payload"]!["layers"]![1]!["cells"]![0]![0] = 9999;
        if (fault == "name") request["name"] = " ";
        if (fault == "raggedBrush") { request = Add(s, "material"); request["payload"]!["brush"]!.AsArray().Add(new JsonArray(new JsonArray(1, 1))); }
        await Assert.ThrowsAnyAsync<Exception>(() => service.MutateAsync(w.RootPath, s, request, tilesets));
        Assert.Equal(before, s.Data.ToJsonString()); Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(w.RootPath, MapMaterialLibraryService.RelativePath))); Assert.False(s.Saving);
    }

    [Fact]
    public async Task ConcurrentFileChangesAndOutdatedUiHashesRequireReload()
    {
        using var w = new TestWorkspace(); var (service, tilesets, _) = Setup(w); var s = await service.LoadAsync(w.RootPath); await service.MutateAsync(w.RootPath, s, Add(s), tilesets);
        var staleRequest = Add(s); await service.MutateAsync(w.RootPath, s, Add(s, "material"), tilesets);
        await Assert.ThrowsAsync<ExternalDocumentModificationException>(() => service.MutateAsync(w.RootPath, s, staleRequest, tilesets));
        var path = Path.Combine(w.RootPath, MapMaterialLibraryService.RelativePath); File.AppendAllText(path, " "); var bytes = File.ReadAllBytes(path);
        await Assert.ThrowsAsync<ExternalDocumentModificationException>(() => service.MutateAsync(w.RootPath, s, Add(s), tilesets)); Assert.Equal(bytes, File.ReadAllBytes(path));
        var fresh = await service.LoadAsync(w.RootPath); await service.MutateAsync(w.RootPath, fresh, Add(fresh), tilesets); Assert.Equal(3, fresh.Data["entries"]!.AsArray().Count);
    }

    [Fact]
    public async Task ChangedOrMissingSheetsArePerItemIssues_MetadataAndRemovalRemainAvailable()
    {
        using var w = new TestWorkspace(); var (service, tilesets, _) = Setup(w); var s = await service.LoadAsync(w.RootPath); await service.MutateAsync(w.RootPath, s, Add(s), tilesets);
        var id = s.Data["entries"]![0]!["id"]!.GetValue<string>();
        JsonNode? Issue() => JsonSerializer.SerializeToNode(service.State(w.RootPath, s, tilesets))!["issues"]![id];
        Assert.Null(Issue()); tilesets[1]!["tilesetNames"]![8] = "unused-change"; Assert.Null(Issue());
        tilesets[1]!["tilesetNames"]![1] = "changed"; Assert.Contains("cambiata", Issue()!.GetValue<string>());
        var metadata = Edit(s, id); metadata["name"] = "Da ricreare"; await service.MutateAsync(w.RootPath, s, metadata, tilesets);
        tilesets[1]!["tilesetNames"]![1] = "sheet1"; File.Delete(Path.Combine(w.RootPath, "img/tilesets/sheet2.png")); Assert.Contains("non trovato", Issue()!.GetValue<string>());
        Assert.Single((await service.LoadAsync(w.RootPath)).Data["entries"]!.AsArray());
        await service.MutateAsync(w.RootPath, s, Edit(s, id, "remove"), tilesets); Assert.Empty(s.Data["entries"]!.AsArray());
    }

    [Fact]
    public async Task MalformedLibraryAndMakerLockNeverOverwriteExistingData()
    {
        using var w = new TestWorkspace(); var (service, tilesets, maker) = Setup(w); var s = await service.LoadAsync(w.RootPath); maker.Running = true;
        await Assert.ThrowsAsync<ProjectWriteException>(() => service.MutateAsync(w.RootPath, s, Add(s), tilesets)); Assert.False(File.Exists(Path.Combine(w.RootPath, MapMaterialLibraryService.RelativePath)));
        var path = w.WriteFile(MapMaterialLibraryService.RelativePath, "{broken"); await Assert.ThrowsAnyAsync<JsonException>(() => service.LoadAsync(w.RootPath)); Assert.Equal("{broken", File.ReadAllText(path));
    }
}
