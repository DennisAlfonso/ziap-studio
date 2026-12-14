using System.Text.Json.Nodes;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.Services.Tests;

public sealed partial class MapDrawingTests
{
    private static void ChangeTilesets(TestWorkspace w)
    {
        var tilesets = Sources();
        tilesets[1]!["flags"]![0] = 0;
        w.WriteFile("data/Tilesets.json", tilesets.ToJsonString());
    }

    private static string ChangedMap()
    {
        var map = Map();
        map["data"]![0] = 2816;
        return map.ToJsonString();
    }

    [Fact]
    public async Task BlockedDrawingSaysWhatChangedAndCanBeRealignedOrDiscarded()
    {
        using var w = new TestWorkspace();
        var (service, project) = Setup(w);
        var document = await Open(service, project);
        var session = await service.LoadDraftAsync(document);
        await service.LoadMapAsync(document, session, 1);
        await service.LoadMapAsync(document, session, 2);
        session.Apply(1, [new(1, 1, 0, 2, 2816)], document.Tilesets, 48, session.Revision);
        session.Apply(2, [new(1, 1, 0, 2, 2817)], document.Tilesets, 48, session.Revision);
        Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveAsync(document, session)).Status);

        // Someone else edits the map and the tileset: restarting Studio keeps the block.
        w.WriteFile("data/Map001.json", ChangedMap());
        ChangeTilesets(w);
        document = await Open(service, project);
        session = await service.LoadDraftAsync(document);
        var blocked = await service.LoadMapAsync(document, session, 1);
        Assert.Contains("la mappa è stata modificata", blocked.Error);
        Assert.Contains("Source 1", blocked.Error);

        var message = await service.RealignAsync(document, session, 1, keep: true);
        Assert.Contains("riallineato", message);
        Assert.Null(session.Error(1));
        Assert.Equal(2816, Assert.Single(MapDrawingSession.ReadCells(session.Entry(1))).TileId);
        Assert.Single(Directory.GetFiles(Path.Combine(w.RootPath, ".ziap", "backups", "maps")));

        Assert.NotNull((await service.LoadMapAsync(document, session, 2)).Error);
        await service.RealignAsync(document, session, 2, keep: false);
        Assert.Empty(MapDrawingSession.ReadCells(session.Entry(2)));
        Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveAsync(document, session)).Status);

        var plugin = File.ReadAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/ZiapStudio/Assets/MapRuntime/ZDP_FusionMaps.js")));
        Assert.Equal(DocumentSaveStatus.Saved, (await service.PublishAsync(document, session, plugin)).Status);
        session = await service.LoadDraftAsync(await Open(service, project));
        Assert.Null((await service.LoadMapAsync(document, session, 1)).Error);
    }

    [Fact]
    public async Task EmptyStaleEntriesFollowTheSourcesByThemselves()
    {
        using var w = new TestWorkspace();
        var (service, project) = Setup(w);
        var stale = FusionMapRuntimeService.Compile(Map(), Sources(), 48, []);
        stale["geometryHash"] = "old";
        w.WriteFile(".ziap/maps.draft.json", new JsonObject
        {
            ["schema"] = MapDrawingSession.Schema,
            ["maps"] = new JsonObject { ["1"] = stale.DeepClone(), ["2"] = stale.DeepClone() },
        }.ToJsonString());
        var document = await Open(service, project);
        var session = await service.LoadDraftAsync(document);

        Assert.Null((await service.LoadMapAsync(document, session, 1)).Error);
        // Map 2 is never opened: it must not stop saving or publication either.
        var plugin = File.ReadAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/ZiapStudio/Assets/MapRuntime/ZDP_FusionMaps.js")));
        Assert.Equal(DocumentSaveStatus.Saved, (await service.PublishAsync(document, session, plugin)).Status);
    }
}
