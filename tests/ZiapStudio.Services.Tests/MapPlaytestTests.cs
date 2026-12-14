using System.Text.Json.Nodes;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.Services.Tests;

public sealed class MapPlaytestTests
{
    private static void Setup(TestWorkspace w)
    {
        w.WriteFile("data/System.json", "{\"partyMembers\":[2],\"switches\":[\"\",\"Porta aperta\",\"Notte\"],\"variables\":[\"\",\"Capitolo\",\"Ora\"]}");
        w.WriteFile("data/Actors.json", "[null,{\"id\":1,\"name\":\"A\"},{\"id\":2,\"name\":\"B\"}]");
        w.WriteFile("js/plugins.js", "var $plugins = [{\"name\":\"zenkaiDevPlugins/ZDP_ZiapArenaPlaytest\",\"status\":true,\"parameters\":{}}];");
        w.WriteFile("js/plugins/zenkaiDevPlugins/ZDP_ZiapArenaPlaytest.js", "// ZIAP_MAP_PLAYTEST_V1");
        w.WriteFile("data/Map001.json", "{\"width\":8,\"height\":6,\"note\":\"original\"}");
    }
    private static JsonObject Request() => new() { ["mapId"] = 1, ["x"] = 7, ["y"] = 5, ["direction"] = 4, ["actorId"] = 2,
        ["switches"] = new JsonObject { ["1"] = false, ["2"] = true }, ["variables"] = new JsonObject { ["1"] = -3, ["2"] = 0 } };

    [Fact]
    public async Task CatalogIsReadOnlyAndPresetsSurviveReopenEditAndDelete()
    {
        using var w = new TestWorkspace(); Setup(w); var service = new MapPlaytestService();
        var catalog = await service.LoadAsync(w.RootPath); Assert.False(File.Exists(Path.Combine(w.RootPath, MapPlaytestService.RelativePath)));
        Assert.Equal(2, catalog["defaultActorId"]!.GetValue<int>()); Assert.Equal(2, catalog["actors"]!.AsArray().Count);
        var request = Request(); request["name"] = "Notte"; request["hash"] = catalog["hash"]?.DeepClone();
        var saved = await service.SavePresetAsync(w.RootPath, request); var id = saved["presets"]![0]!["id"]!.GetValue<string>();
        var reopened = await new MapPlaytestService().LoadAsync(w.RootPath);
        Assert.True(JsonNode.DeepEquals(request["switches"], reopened["presets"]![0]!["switches"]));
        Assert.True(JsonNode.DeepEquals(request["variables"], reopened["presets"]![0]!["variables"]));
        request["id"] = id; request["hash"] = reopened["hash"]!.DeepClone(); request["name"] = "Porta chiusa";
        saved = await service.SavePresetAsync(w.RootPath, request); Assert.Single(saved["presets"]!.AsArray());
        request["hash"] = saved["hash"]!.DeepClone(); saved = await service.SavePresetAsync(w.RootPath, request, true); Assert.Empty(saved["presets"]!.AsArray());
    }
    [Fact]
    public async Task StaleEditorCannotOverwriteAnotherEditorsPresets()
    {
        using var w = new TestWorkspace(); Setup(w); var service = new MapPlaytestService();
        var request = Request(); request["name"] = "Uno"; var result = await service.SavePresetAsync(w.RootPath, request);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SavePresetAsync(w.RootPath, request));
        Assert.Single((await service.LoadAsync(w.RootPath))["presets"]!.AsArray());
        request["hash"] = result["hash"]!.DeepClone();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SavePresetAsync(w.RootPath, request)); // duplicate name
    }
    [Theory]
    [InlineData("switches", "0", "true")]
    [InlineData("switches", "3", "true")]
    [InlineData("switches", "1", "1")]
    [InlineData("variables", "1", "\"test\"")]
    [InlineData("variables", "01", "2")]
    [InlineData("variables", "1", "1.5")]
    public async Task InvalidPresetDoesNotCreateOrChangeFiles(string group, string id, string value)
    {
        using var w = new TestWorkspace(); Setup(w); var request = Request(); request["name"] = "Bad"; request[group]![id] = JsonNode.Parse(value);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new MapPlaytestService().SavePresetAsync(w.RootPath, request));
        Assert.False(File.Exists(Path.Combine(w.RootPath, MapPlaytestService.RelativePath)));
    }
    [Fact]
    public async Task SnapshotUsesTemporaryFilesAndPreservesNativeMapDatabaseAndPreset()
    {
        using var w = new TestWorkspace(); using var output = new TestWorkspace(); Setup(w);
        var original = Directory.GetFiles(w.RootPath, "*", SearchOption.AllDirectories).ToDictionary(p => p, File.ReadAllText);
        var scene = new MapPlaytestScene(1, new() { ["width"] = 8, ["height"] = 6, ["note"] = "unsaved lighting" },
            new() { ["schema"] = "fusion.maps/v1", ["maps"] = new JsonObject { ["1"] = new JsonObject { ["cells"] = new JsonArray(new JsonArray(1, 2, 0, 3, 5)) } } });
        var path = await new MapPlaytestService().PrepareAsync(w.RootPath, Request(), scene, w.RootPath, output.RootPath);
        var session = JsonNode.Parse(await File.ReadAllTextAsync(path))!; var preview = session["mapPreview"]!;
        Assert.Equal("mapOnly", session["mode"]!.GetValue<string>()); Assert.Null(session["loadout"]); Assert.Null(session["variableOverrides"]);
        Assert.Equal(2, preview["actorId"]!.GetValue<int>()); Assert.False(preview["switches"]!["1"]!.GetValue<bool>());
        Assert.True(JsonNode.DeepEquals(scene.Map, JsonNode.Parse(await File.ReadAllTextAsync(preview["mapPath"]!.GetValue<string>()))));
        Assert.True(JsonNode.DeepEquals(scene.Maps, JsonNode.Parse(await File.ReadAllTextAsync(preview["mapsPath"]!.GetValue<string>()))));
        Assert.Equal(original.Count, Directory.GetFiles(w.RootPath, "*", SearchOption.AllDirectories).Length);
        foreach (var (file, text) in original) Assert.Equal(text, await File.ReadAllTextAsync(file));
    }
    [Theory]
    [InlineData("x", 8)] [InlineData("y", -1)] [InlineData("mapId", 2)] [InlineData("actorId", 3)] [InlineData("direction", 5)]
    public async Task InvalidLaunchIsRejectedBeforeWritingSession(string key, int value)
    {
        using var w = new TestWorkspace(); using var output = new TestWorkspace(); Setup(w); var request = Request(); request[key] = value;
        await Assert.ThrowsAsync<InvalidOperationException>(() => new MapPlaytestService().PrepareAsync(w.RootPath, request, new(1, new() { ["width"] = 8, ["height"] = 6 }), w.RootPath, output.RootPath));
        Assert.Empty(Directory.GetFiles(output.RootPath, "*", SearchOption.AllDirectories));
    }
}
