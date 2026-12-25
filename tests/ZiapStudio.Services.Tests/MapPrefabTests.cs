using System.Text.Json.Nodes;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class MapPrefabTests
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool Running; public bool IsRpgMakerRunning() => Running; }
    private const string Other = "{\"id\":1,\"name\":\"Porta\",\"note\":\"\",\"pages\":[{\"conditions\":{},\"list\":[{\"code\":0,\"parameters\":[]}]}],\"x\":1,\"y\":1}";
    private const string Map = "{\n\"width\":6,\"height\":4,\"note\":\"\",\"data\":[],\n\"events\":[\nnull,\n" + Other + "\n]\n}\n";

    private static (MapPrefabService Service, Maker Maker, Func<string> Disk) Setup(TestWorkspace w)
    {
        var files = new FileSystemService(); var maker = new Maker();
        w.WriteFile("data/Map001.json", Map);
        w.WriteFile("js/plugins.js", "var $plugins = [{\"name\":\"CGMZ_DungeonTools\",\"parameters\":{\"Hookshot Tools\":\"[\\\"{\\\\\\\"Range\\\\\\\":\\\\\\\"11\\\\\\\"}\\\"]\"}}];");
        return (new(files, new(files), null, new(maker)), maker, () => File.ReadAllText(Path.Combine(w.RootPath, "data", "Map001.json")));
    }

    [Fact]
    public async Task AddsMovesAndRemovesAHookshotTouchingOnlyItsOwnElement()
    {
        using var w = new TestWorkspace(); var (s, _, disk) = Setup(w);
        var map = await s.MapAsync(w.RootPath, 1); var id = MapPrefabService.FreeId(map); Assert.Equal(2, id);
        var hook = MapPrefabService.NewHookshot(id, "Hookshot", 3, 2, null);
        await s.WriteAsync(w.RootPath, 1, id, null, hook);
        Assert.StartsWith(Map[..Map.IndexOf("\n]\n}", StringComparison.Ordinal)] + ",\n{", disk());
        var item = Assert.Single(MapPrefabService.Hookshots(await s.MapAsync(w.RootPath, 1)));
        Assert.Equal((3, 2, (int?)null, true), (item.X, item.Y, item.SwitchId, item.Removable));
        var moved = MapPrefabService.Updated(hook, "Gancio alto", 4, 2, 12);
        await s.WriteAsync(w.RootPath, 1, id, hook, moved);
        Assert.Equal(12, Assert.Single(MapPrefabService.Hookshots(await s.MapAsync(w.RootPath, 1))).SwitchId);
        Assert.Contains(Other, disk());
        Assert.True(Assert.Single(MapPrefabService.Hookshots(await s.MapAsync(w.RootPath, 1))).Animated);
        Assert.False(MapPrefabService.Updated(moved, "Gancio alto", 4, 2, 12, false)["pages"]![0]!["stepAnime"]!.GetValue<bool>());
        await s.WriteAsync(w.RootPath, 1, id, moved, null);
        Assert.Equal(Map, disk());
    }

    [Fact]
    public async Task RefusesStaleEventsOutOfBoundsAndAnOpenEditor()
    {
        using var w = new TestWorkspace(); var (s, maker, disk) = Setup(w);
        await Assert.ThrowsAsync<ExternalDocumentModificationException>(() => s.WriteAsync(w.RootPath, 1, 1, null, MapPrefabService.NewHookshot(1, "h", 0, 0, null)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.WriteAsync(w.RootPath, 1, 2, null, MapPrefabService.NewHookshot(2, "h", 9, 0, null)));
        maker.Running = true;
        await Assert.ThrowsAnyAsync<Exception>(() => s.WriteAsync(w.RootPath, 1, 2, null, MapPrefabService.NewHookshot(2, "h", 0, 0, null)));
        Assert.Equal(Map, disk());
        Assert.Equal(11, await s.RangeAsync(w.RootPath));
    }
}
