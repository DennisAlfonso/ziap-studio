using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Collisions;
using ZiapStudio.Services.Documents;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Providers;

namespace ZiapStudio.Services.Tests;

public sealed class CollisionWorkspaceTests
{
    private static ZiapProject Project(string root) => new() { Id = "collision-test", Name = "Collision test", Path = root, ProjectType = KnownProjectTypes.RpgMakerMz };
    private static CollisionWorkspaceService Service() { var files = new FileSystemService(); return new(files, new(files)); }
    private static void Setup(TestWorkspace w)
    {
        w.WriteFile("data/System.json", "{\"gameTitle\":\"Test\"}");
        w.WriteFile("data/Tilesets.json", "[null,{\"id\":1,\"name\":\"Floor\",\"flags\":[0]}]");
        w.WriteFile("data/MapInfos.json", "[null,{\"id\":1,\"name\":\"First\",\"parentId\":0,\"order\":1},{\"id\":3,\"name\":\"Missing\",\"parentId\":1,\"order\":2}]");
        w.WriteFile("data/Map001.json", "{\"width\":1,\"height\":1,\"tilesetId\":1,\"data\":[0,0,0,0,0,0],\"events\":[null],\"custom\":{\"keep\":true}}");
        w.WriteFile("data/Map002.json", "{\"width\":1,\"height\":1,\"data\":[0,0,0,0,0,0],\"events\":[null]}");
        w.WriteFile("js/rmmz_objects.js", "// engine");
        w.WriteFile("js/plugins.js", "var $plugins=[{\"name\":\"Alpha_ABSZ_Ext_GridFreeMovement\",\"status\":true,\"parameters\":{\"movementGridSize:int\":\"12\"}},{\"name\":\"OcRam_Movement\",\"status\":false,\"parameters\":{}}];");
        w.WriteFile("js/plugins/OcRam_Movement.js", "// disabled");
    }

    [Fact]
    public async Task MapsIncludeOrphansAndMissingEntries_PluginOrderAndActivityArePreserved_NoProjectWrites()
    {
        using var w = new TestWorkspace(); Setup(w);
        var before = Directory.GetFiles(w.RootPath, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
        var p = Project(w.RootPath); var descriptor = Assert.Single(await new CollisionIntegrationProvider(new()).GetDocumentsAsync(p));
        var doc = await Service().LoadAsync(p, descriptor);
        Assert.Equal(3, doc.Maps.Count); Assert.False(doc.Maps.Single(m => m.Id == 3).Exists);
        Assert.Contains("senza voce", doc.Maps.Single(m => m.Id == 2).Name);
        Assert.Equal(0, doc.Plugins[0].Order); Assert.True(doc.Plugins[0].Active); Assert.False(doc.Plugins[0].Exists);
        Assert.Equal("12", doc.Plugins[0].Parameters["movementGridSize:int"]);
        Assert.False(doc.Plugins[1].Active); Assert.True(doc.Plugins[1].Exists);
        var map = await Service().LoadMapAsync(doc, 1);
        Assert.True(map.Map["custom"]!["keep"]!.GetValue<bool>());
        Assert.NotEmpty(map.SourceHash); Assert.Contains(doc.Diagnostics, d => d.Contains("sorgente"));
        Assert.Equal(before.Keys.Order(), Directory.GetFiles(w.RootPath, "*", SearchOption.AllDirectories).Order());
        foreach (var (file, expected) in before) Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));
    }

    [Fact]
    public async Task CollisionDocumentIsUnderMapsAndRoutedBeforeGenericFiles()
    {
        using var w = new TestWorkspace(); Setup(w); var project = Project(w.RootPath);
        var roots = await new ProjectProviderService(new()).BuildExplorerAsync(project);
        var maps = roots.Single(n => n.Name == "World").Children.Single(n => n.Name == "Mappe");
        var collision = Assert.Single(maps.Children.Where(n => n.Document?.ResourceId.Scheme == "collisions"));
        Assert.Equal("Collisioni", collision.Name);
        var provider = new CollisionDocumentProvider(Service());
        Assert.True(provider.CanOpen(collision.Document!));
        Assert.IsType<CollisionWorkspaceDocument>(await provider.OpenAsync(project, collision.Document!));
        Assert.DoesNotContain(roots.Single(n => n.Name == "System").Children.SelectMany(n => n.Children), n => n.Document?.ResourceId.Scheme == "collisions");
    }

    [Fact]
    public async Task InvalidMapIdsIncompleteDataAndChangedRegistryAreRejected()
    {
        using var w = new TestWorkspace(); Setup(w); var p = Project(w.RootPath);
        var descriptor = Assert.Single(await new CollisionIntegrationProvider(new()).GetDocumentsAsync(p));
        var service = Service(); var doc = await service.LoadAsync(p, descriptor);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.LoadMapAsync(doc, -1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.LoadMapAsync(doc, 3));
        w.WriteFile("data/Map001.json", "{\"width\":2,\"height\":2,\"data\":[0],\"events\":[]}");
        await Assert.ThrowsAsync<JsonException>(() => service.LoadMapAsync(doc, 1));
        w.WriteFile("js/plugins.js", "var $plugins=[];");
        await Assert.ThrowsAsync<IOException>(() => service.LoadMapAsync(doc, 2));
    }

    [Fact]
    public async Task PluginTraversalIsRejectedBeforeReadingSource()
    {
        using var w = new TestWorkspace(); Setup(w);
        w.WriteFile("js/plugins.js", "var $plugins=[{\"name\":\"../../Movement-secret\",\"status\":true,\"parameters\":{}}];");
        var p = Project(w.RootPath); var descriptor = Assert.Single(await new CollisionIntegrationProvider(new()).GetDocumentsAsync(p));
        await Assert.ThrowsAsync<IOException>(() => Service().LoadAsync(p, descriptor));
    }

    [Fact]
    public async Task NativeMapsDoNotRequireDrawingDatabase_AndReloadDetectsItsAddition()
    {
        using var w = new TestWorkspace(); Setup(w); var project = Project(w.RootPath);
        var descriptor = Assert.Single(await new CollisionIntegrationProvider(new()).GetDocumentsAsync(project));
        var service = Service(); var workspace = await service.LoadAsync(project, descriptor);
        var native = await service.LoadMapAsync(workspace, 1);
        Assert.False(native.HasMapDrawingData);
        w.WriteFile("data/fusion/maps.json", "{\"schema\":\"fusion.maps/v1\",\"maps\":{}}");
        var reloaded = await service.LoadMapAsync(workspace, 1);
        Assert.True(reloaded.HasMapDrawingData);
        Assert.Equal(native.SourceHash, reloaded.SourceHash);
        Assert.True(JsonNode.DeepEquals(native.Map, reloaded.Map));
    }

    [Fact]
    public async Task RealProjectExportsTheProductionServicePayloadWhenRequested()
    {
        var root = Environment.GetEnvironmentVariable("ZIAP_COLLISION_PROJECT");
        if (string.IsNullOrEmpty(root)) return;
        var p = Project(root); var descriptor = Assert.Single(await new CollisionIntegrationProvider(new()).GetDocumentsAsync(p));
        var service = Service(); var workspace = await service.LoadAsync(p, descriptor);
        var maps = new Dictionary<int, CollisionMapData>();
        foreach (var id in new[] { 1, 21, 22, 24, 29, 30, 51, 56, 59, 91 }) if (workspace.Maps.Any(m => m.Id == id && m.Exists)) maps[id] = await service.LoadMapAsync(workspace, id);
        var output = Environment.GetEnvironmentVariable("ZIAP_COLLISION_FIXTURE") ?? Path.Combine(AppContext.BaseDirectory, "collision-workspace.fixture.json");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { workspace, maps }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.NotEmpty(maps); Assert.True(workspace.Maps.Count > 0);
    }
}
