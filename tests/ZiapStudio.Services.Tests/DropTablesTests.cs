using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Drops;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Drops;
using ZiapStudio.Services.Fusion.Prismatic;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class DropTablesTests
{
    private const string Catalog = """
    {"schemaVersion":1,"defaultText":"%amt %icon %name","extra":{"keep":42},
    "synthChests":[{"itemId":2,"tableId":"outer"},{"itemId":3,"tableId":"draft"}],
    "tables":[{"id":"leaf","enabled":true,"entries":[
      {"kind":"item","id":1,"weight":3,"amount":1,"variance":2},
      {"kind":"gold","currencyId":"","weight":7,"amount":50,"variance":0}]},
      {"id":"outer","entries":[{"kind":"table","tableId":"leaf","weight":93}]},
      {"id":"draft","enabled":false,"entries":[]}]}
    """;
    private static (ZiapProject Project, DropTablesService Service, DocumentDescriptor Descriptor) Setup(TestWorkspace w, bool editorRunning = false)
    {
        w.WriteFile("data/FHD_DropTables.json", Catalog);
        w.WriteFile("data/Items.json", """
        [null,{"id":1,"name":"Frammento","iconIndex":10,"note":"<Categories>sintocassa</Categories>"},
        {"id":2,"name":"Cassa comune","iconIndex":20,"note":"<Category: Sintocassa>"},
        {"id":3,"name":"Cassa rara","iconIndex":30,"note":"<Category: Sintocassa>"},
        {"id":4,"name":"Cassa nuova","iconIndex":40,"note":"<Category: Sintocassa>"}]
        """);
        w.WriteFile("data/Weapons.json", "[null,{\"id\":1,\"name\":\"Arma\"}]"); w.WriteFile("data/Armors.json", "[null]");
        w.WriteFile("js/plugins.js", """
        var $plugins = [
        {"name":"CGMZ_DropTables","status":true,"parameters":{"Drop Tables":"[]"}},
        {"name":"zenkaiDevPlugins/FHD_DropTables","status":true,"parameters":{}},
        {"name":"zenkaiDevPlugins/FHD_PrismaticConverter","status":true,"parameters":{}},
        {"name":"zenkaiDevPlugins/FHD_InventoryCore","status":true,"parameters":{"synthChestMappings":"[]"}}];
        """);
        var project = new ZiapProject { Id = "drops-test", Name = "Drops", Path = w.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz };
        var fs = new FileSystemService(); var coordinator = new ProjectWriteCoordinator(fs, processMonitor: new RpgMakerProcessMonitor(new Processes(editorRunning))); coordinator.OpenProject(project.Path);
        return (project, new DropTablesService(fs, new AtomicJsonFileWriter(fs, coordinator)), new DocumentDescriptor { ResourceId = new Uri(DropTablesIntegrationProvider.ResourceUri), Kind = DocumentKind.ProjectIntegration });
    }
    [Fact]
    public async Task CentralCatalogRecognizesRealChestsAndNestedTablesWithoutLegacyParameters()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w); var doc = await service.LoadAsync(project, descriptor);
        Assert.True(doc.PluginActive); Assert.Equal(20, doc.Items.Single(i => i.Kind == "item" && i.Id == 2).IconIndex);
        Assert.False(DropTablesCatalog.IsChest(doc, doc.Catalog, 1)); Assert.True(DropTablesCatalog.IsChest(doc, doc.Catalog, 4));
        var analysis = DropTablesCatalog.Analyze(doc.Catalog, doc.Items); Assert.DoesNotContain(analysis.Diagnostics, d => d.IsError);
        Assert.True(analysis.UsableTableIds.SetEquals(new[] { "leaf", "outer" }));
        Assert.Contains(analysis.Diagnostics, d => d.Path == "items.4"); Assert.Equal(new[] { 2, 3 }, await service.ReadBindingIdsAsync(project));
    }
    [Theory]
    [InlineData("empty")][InlineData("cycle")][InlineData("missingReward")][InlineData("missingTable")]
    [InlineData("negativeWeight")][InlineData("amount")][InlineData("duplicate")][InlineData("draftReference")][InlineData("noPositiveWeight")]
    public async Task InvalidEnabledTablesCannotBeSaved(string fault)
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w); var doc = await service.LoadAsync(project, descriptor);
        var next = doc.Catalog.DeepClone().AsObject(); var leaf = next["tables"]![0]!; var outer = next["tables"]![1]!;
        switch (fault)
        {
            case "empty": leaf["nothingChance"] = 0; break;
            case "cycle": outer["entries"]![0]!["tableId"] = "outer"; break;
            case "missingReward": leaf["entries"]![0]!["id"] = 999; break;
            case "missingTable": outer["entries"]![0]!["tableId"] = "missing"; break;
            case "negativeWeight": leaf["entries"]![0]!["weight"] = -1; break;
            case "amount": leaf["entries"]![0]!["amount"] = 0; break;
            case "duplicate": next["tables"]!.AsArray().Add(leaf.DeepClone()); break;
            case "draftReference": outer["entries"]![0]!["tableId"] = "draft"; break;
            case "noPositiveWeight": leaf["entries"]![0]!["weight"] = 0; leaf["entries"]![1]!["weight"] = 0; break;
        }
        Assert.Equal(DocumentSaveStatus.ValidationFailed, (await service.SaveAsync(doc, next)).Status); Assert.Equal(Catalog, File.ReadAllText(doc.Snapshot.SourcePath));
    }
    [Fact]
    public async Task AtomicSaveKeepsDraftsAndUnknownFieldsAndRejectsStaleWrites()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w); var doc = await service.LoadAsync(project, descriptor);
        var next = doc.Catalog.DeepClone().AsObject(); next["tables"]![0]!["entries"]![0]!["weight"] = 4.5;
        Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveAsync(doc, next)).Status);
        Assert.Equal(42, JsonNode.Parse(File.ReadAllText(doc.Snapshot.SourcePath))!["extra"]!["keep"]!.GetValue<int>());
        Assert.Equal(DocumentSaveStatus.ExternalModification, (await service.SaveAsync(doc, next)).Status);
    }
    [Fact]
    public async Task SaveUsesExistingRpgMakerCoexistenceGuard()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w, true); var doc = await service.LoadAsync(project, descriptor);
        Assert.Equal(DocumentSaveStatus.Failed, (await service.SaveAsync(doc, doc.Catalog)).Status); Assert.Equal(Catalog, File.ReadAllText(doc.Snapshot.SourcePath));
    }
    [Fact]
    public async Task ExplorerAndPreflightRemainAvailableWithDisabledRuntime()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w); w.WriteFile("js/plugins.js", "var $plugins=[];");
        Assert.True(await new DropTablesIntegrationProvider(new FileSystemService()).IsAvailableAsync(project));
        Assert.False((await service.LoadAsync(project, descriptor)).PluginActive);
        Assert.NotEmpty(await new DropTablesPreflightProvider(new FileSystemService(), service).ScanAsync(project));
    }
    [Fact]
    public async Task ConverterUsesOnlyCentralBindingsAndReadyTablesWhenCatalogExists()
    {
        using var w = new TestWorkspace(); var (project, _, _) = Setup(w);
        w.WriteFile("data/FHD_PrismaticConverter.json", "{\"schemaVersion\":1,\"recipes\":[],\"categories\":[],\"ingredientGroups\":[]}");
        w.WriteFile("data/System.json", "{\"switches\":[],\"variables\":[]}");
        var fs = new FileSystemService(); var service = new PrismaticConverterService(fs, new AtomicJsonFileWriter(fs));
        var doc = await service.LoadAsync(project, new DocumentDescriptor { ResourceId = new Uri(PrismaticConverterIntegrationProvider.ResourceUri), Kind = DocumentKind.ProjectIntegration });
        Assert.True(doc.UsableSynthChests.SetEquals(new[] { 2 }));
    }
    private sealed class Processes(bool running) : IRpgMakerProcessProvider { public bool IsRpgMakerRunning() => running; }
    [Fact]
    public async Task DepthLimitDoesNotDependOnTableOrdering()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w); var doc = await service.LoadAsync(project, descriptor);
        var tables = doc.Catalog["tables"]!.AsArray();
        tables.Add(JsonNode.Parse("{\"id\":\"depth0\",\"entries\":[{\"kind\":\"item\",\"id\":1,\"amount\":1,\"variance\":0,\"weight\":1}]}"));
        for (var i = 1; i <= 65; i++) tables.Add(new JsonObject { ["id"] = "depth" + i, ["entries"] = new JsonArray(new JsonObject { ["kind"] = "table", ["tableId"] = "depth" + (i - 1), ["weight"] = 1 }) });
        var analysis = DropTablesCatalog.Analyze(doc.Catalog, doc.Items); Assert.Contains("depth64", analysis.UsableTableIds); Assert.DoesNotContain("depth65", analysis.UsableTableIds);
        Assert.Contains(analysis.Diagnostics, d => d.IsError && d.TableId == "depth65");
    }
}
