using System.Text.Json.Nodes;
using ZiapStudio.Services.Traversal;

namespace ZiapStudio.Services.Tests;

public sealed class TraversalStampTests
{
    private static JsonObject Map() => JsonNode.Parse("""
        {"surfaces":[{"id":"suolo","z":0,"x":0,"y":0,"w":20,"h":20},{"id":"piano-1","z":96,"x":4,"y":4,"w":3,"h":2,"art":{"x":4,"y":4,"w":3,"h":3}}],
         "walls":[{"id":"piano-1-sotto","x":4,"y":4,"w":3,"h":2,"minZ":0,"maxZ":96},{"id":"lontana","x":15,"y":15,"w":1,"h":1,"minZ":0,"maxZ":48}]}
        """)!.AsObject();

    [Fact]
    public void ExtractsOnlyWhatIsWhollyInsideTheAreaWithRelativePositions()
    {
        var quotes = TraversalStamp.Extract(Map(), 3, 3, 5, 5)!;
        Assert.Equal("piano-1", Assert.Single(quotes["surfaces"]!.AsArray())!["id"]!.GetValue<string>());
        Assert.Equal(1, quotes["surfaces"]![0]!["x"]!.GetValue<long>()); Assert.Equal(1, quotes["surfaces"]![0]!["art"]!["y"]!.GetValue<long>());
        Assert.Equal("piano-1-sotto", Assert.Single(quotes["walls"]!.AsArray())!["id"]!.GetValue<string>());
        Assert.Null(TraversalStamp.Extract(Map(), 8, 8, 3, 3));
        Assert.Null(TraversalStamp.Extract(null, 0, 0, 3, 3));
    }

    [Fact]
    public void PlacesWithFreeNamesKeepingTheWallLinkedAndUndoRemovesOnlyThose()
    {
        var quotes = TraversalStamp.Extract(Map(), 3, 3, 5, 5)!;
        var plan = TraversalStamp.Plan(Map(), quotes, 9, 9, 20, 20);
        Assert.Equal("piano-2", plan.Surfaces[0]!["id"]!.GetValue<string>());
        Assert.Equal("piano-2-sotto", plan.Walls[0]!["id"]!.GetValue<string>());
        var placed = TraversalStamp.Add(Map(), plan, 20, 20)!;
        TraversalFile.ValidateEntry(placed, 20, 20);
        Assert.True(JsonNode.DeepEquals(Map(), TraversalStamp.Remove(placed, plan, existed: true, 20, 20)));
        // Sullo stesso punto non si duplica; fuori dal bordo si salta.
        Assert.Equal(0, TraversalStamp.Plan(Map(), quotes, 3, 3, 20, 20).Count);
        Assert.Equal(2, TraversalStamp.Plan(Map(), quotes, 18, 18, 20, 20).Skipped);
    }

    [Fact]
    public void HolesTravelWithTheirCorners()
    {
        var map = Map();
        map["holes"] = JsonNode.Parse("[{\"id\":\"buca-1\",\"points\":[[3,3],[5,3],[4,5]]}]");
        var quotes = TraversalStamp.Extract(map, 3, 3, 5, 5)!;
        Assert.Equal("[[0,0],[2,0],[1,2]]", quotes["holes"]![0]!["points"]!.ToJsonString());
        var plan = TraversalStamp.Plan(map, quotes, 9, 9, 20, 20);
        Assert.Equal("buca-2", plan.Holes[0]!["id"]!.GetValue<string>());
        var placed = TraversalStamp.Add(map, plan, 20, 20)!;
        Assert.Equal(2, placed["holes"]!.AsArray().Count);
        Assert.Single(TraversalStamp.Remove(placed, plan, true, 20, 20)!["holes"]!.AsArray());
    }

    [Fact]
    public void MovingPlatformsTravelWithAllTheirStops()
    {
        var map = Map();
        map["platforms"] = JsonNode.Parse("[{\"id\":\"piano-1b\",\"w\":2,\"h\":1,\"path\":[{\"x\":3,\"y\":6,\"z\":0},{\"x\":6,\"y\":6,\"z\":96}]}]");
        Assert.Null(TraversalStamp.Extract(map, 3, 6, 4, 1)?["platforms"]);                  // una tappa fuori dall'area
        var quotes = TraversalStamp.Extract(map, 3, 3, 5, 5)!;
        Assert.Equal("{\"x\":3,\"y\":3,\"z\":96}", quotes["platforms"]![0]!["path"]![1]!.ToJsonString());
        var plan = TraversalStamp.Plan(map, quotes, 9, 9, 20, 20);
        Assert.Equal("piano-1b-2", plan.Platforms[0]!["id"]!.GetValue<string>());
        Assert.Equal("{\"x\":12,\"y\":12,\"z\":96}", plan.Platforms[0]!["path"]![1]!.ToJsonString());
        var placed = TraversalStamp.Add(map, plan, 20, 20)!;
        TraversalFile.ValidateEntry(placed, 20, 20);
        Assert.True(JsonNode.DeepEquals(map, TraversalStamp.Remove(placed, plan, existed: true, 20, 20)));
        var alone = TraversalStamp.Plan(null, quotes, 0, 0, 20, 20);
        var without = TraversalStamp.Add(null, alone, 20, 20)!;
        Assert.Null(TraversalStamp.Remove(without, alone, existed: false, 20, 20));
    }

    [Fact]
    public void AMapWithoutQuotesGetsTheGroundAndUndoLeavesItWithoutQuotes()
    {
        var quotes = TraversalStamp.Extract(Map(), 3, 3, 5, 5)!;
        var plan = TraversalStamp.Plan(null, quotes, 0, 0, 10, 10);
        var placed = TraversalStamp.Add(null, plan, 10, 10)!;
        Assert.Equal("suolo", placed["surfaces"]![0]!["id"]!.GetValue<string>());
        TraversalFile.ValidateEntry(placed, 10, 10);
        Assert.Null(TraversalStamp.Remove(placed, plan, existed: false, 10, 10));
    }
}
