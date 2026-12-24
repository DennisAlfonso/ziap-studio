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
