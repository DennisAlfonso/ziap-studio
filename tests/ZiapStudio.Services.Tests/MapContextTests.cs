using System.Text.Json.Nodes;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.Services.Tests;

public sealed class MapContextTests
{
    private static JsonObject Context(int mapId = 1) => new() { ["schema"] = MapContextCoordinator.Schema, ["mapId"] = mapId, ["centerX"] = 14.25, ["centerY"] = 10.75, ["focusX"] = 13.5, ["focusY"] = 9.5, ["zoom"] = 1.6,
        ["selection"] = new JsonObject { ["area"] = new JsonObject { ["x"] = 12, ["y"] = 8, ["width"] = 3, ["height"] = 3 } } };
    [Fact]
    public void HandoffPreservesFractionalCameraSelectionFalseZeroAndScopedSelfSwitches()
    {
        var broker = new MapContextCoordinator(); var c = Context();
        c["scenario"] = new JsonObject { ["actorId"] = 2, ["hour"] = 18.5, ["playerX"] = 5.25, ["playerY"] = 6.5, ["direction"] = 4,
            ["switches"] = new JsonObject { ["1"] = false }, ["variables"] = new JsonObject { ["2"] = 0 }, ["selfSwitches"] = new JsonObject { ["3:A"] = true, ["1,4,B"] = false, ["2,8,C"] = true } };
        var saved = broker.Publish("project-a", c); c["centerX"] = 99;
        Assert.Equal(14.25, MapContextCoordinator.Number(saved,"centerX")); Assert.Equal(1.6, MapContextCoordinator.Number(saved,"zoom")); Assert.True(JsonNode.DeepEquals(Context()["selection"], saved["selection"]));
        Assert.False(saved["scenario"]!["switches"]!["1"]!.GetValue<bool>()); Assert.Equal(0, saved["scenario"]!["variables"]!["2"]!.GetValue<int>());
        Assert.True(saved["scenario"]!["selfSwitches"]!["3,A"]!.GetValue<bool>()); Assert.False(saved["scenario"]!["selfSwitches"]!["4,B"]!.GetValue<bool>()); Assert.Null(saved["scenario"]!["selfSwitches"]!["8,C"]);
        saved["scenario"]!["switches"]!["1"] = true; Assert.False(broker.Latest("project-a")!["scenario"]!["switches"]!["1"]!.GetValue<bool>());
    }
    [Fact]
    public void DrawingAndStoryDoNotEraseScenarioFieldsAndMapsAndProjectsAreIsolated()
    {
        var broker = new MapContextCoordinator(); var lighting = Context(); lighting["scenario"] = new JsonObject { ["hour"] = 21, ["skillId"] = 7, ["switches"] = new JsonObject { ["1"] = true } };
        broker.Publish("project-a", lighting); var drawing = broker.Publish("project-a", Context()); Assert.Equal(21, MapContextCoordinator.Number(drawing["scenario"]!.AsObject(),"hour"));
        Assert.Null(broker.Publish("project-a",Context(2))["scenario"]!["hour"]); Assert.Null(broker.Publish("project-b",Context())["scenario"]!["hour"]);
        var clear = Context(); clear["scenario"] = new JsonObject { ["switches"] = new JsonObject(), ["skillId"] = null };
        var updated = broker.Publish("project-a", clear); Assert.Empty(updated["scenario"]!["switches"]!.AsObject()); Assert.Null(updated["scenario"]!["skillId"]); Assert.Equal(21,MapContextCoordinator.Number(updated["scenario"]!.AsObject(),"hour"));
    }
    [Theory]
    [InlineData("zoom", 0)] [InlineData("zoom", 25)] [InlineData("mapId", 0)] [InlineData("mapId", 1.5)] [InlineData("centerX", 1000001)]
    public void InvalidContextDoesNotReplaceLastAcceptedValue(string key, double value)
    {
        var broker = new MapContextCoordinator(); var good = broker.Publish("project", Context()); var bad = Context(); bad[key] = value;
        Assert.Throws<InvalidOperationException>(() => broker.Publish("project", bad)); Assert.True(JsonNode.DeepEquals(good,broker.Latest("project")));
    }
    [Fact]
    public void PixelInspectionZoomAndLoopMapCameraAreNotRoundedOrClampedToMapEdges()
    {
        var c=Context(); c["zoom"]=24; c["centerX"]=-3.25; c["centerY"]=257.125;
        var result=MapContextCoordinator.Normalize(c);Assert.Equal(24,MapContextCoordinator.Number(result,"zoom"));Assert.Equal(-3.25,MapContextCoordinator.Number(result,"centerX"));Assert.Equal(257.125,MapContextCoordinator.Number(result,"centerY"));
    }
}
