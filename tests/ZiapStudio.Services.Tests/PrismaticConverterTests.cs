using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Prismatic;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Prismatic;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class PrismaticConverterTests
{
    private const string Catalog = """
    {"schemaVersion":1,"title":{"it":"Convertitore"},"settings":{"maxBatch":99,"allowKeyItems":false},"ui":{},
    "categories":[{"id":"resources","name":"Risorse","visibleWhen":true}],
    "ingredientGroups":[{"id":"materials","name":"Materiali","members":[{"kind":"item","id":1}]}],
    "recipes":[{"id":"sample","categoryIds":["resources"],"results":[{"kind":"item","id":2,"quantity":1}],
    "ingredients":[{"item":{"kind":"item","id":1},"quantity":3,"consume":true}],"goldCost":50,
    "enabled":true,"hidden":false,"visibleWhen":true,"unlockWhen":true,"unlockMode":"dynamic","lockedPresentation":"visible","extra":{"keep":42}}]}
    """;

    private static (ZiapProject Project, PrismaticConverterService Service, DocumentDescriptor Descriptor) Setup(TestWorkspace workspace, bool editorRunning = false)
    {
        workspace.WriteFile("data/FHD_PrismaticConverter.json", Catalog);
        workspace.WriteFile("data/Items.json", "[null,{\"id\":1,\"name\":\"Materiale\"},{\"id\":2,\"name\":\"Risultato\"}]");
        workspace.WriteFile("data/Weapons.json", "[null]"); workspace.WriteFile("data/Armors.json", "[null]");
        workspace.WriteFile("data/System.json", "{\"switches\":[\"\",\"S1\",\"S2\"],\"variables\":[\"\",\"V1\",\"V2\"]}");
        var tables = JsonSerializer.Serialize(new[] { JsonSerializer.Serialize(new { Id = "sampleTable", Drops = "[]" }) });
        var mappings = JsonSerializer.Serialize(new[] { JsonSerializer.Serialize(new { itemId = "2", dropTableId = "sampleTable" }) });
        workspace.WriteFile("js/plugins.js", "var $plugins = " + JsonSerializer.Serialize(new[] {
            new { name = "zenkaiDevPlugins/FHD_PrismaticConverter", status = true, parameters = new Dictionary<string,string>() },
            new { name = "zenkaiDevPlugins/FHD_InventoryCore", status = true, parameters = new Dictionary<string,string>{{"synthChestMappings",mappings}} },
            new { name = "CGMZ_DropTables", status = true, parameters = new Dictionary<string,string>{{"Drop Tables",tables}} }
        }) + ";");
        var project = new ZiapProject { Id = "prism-test", Name = "Prismatic", Path = workspace.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz };
        var fs = new FileSystemService();
        var coordinator = new ProjectWriteCoordinator(fs, processMonitor: new RpgMakerProcessMonitor(new Processes(editorRunning))); coordinator.OpenProject(project.Path);
        var service = new PrismaticConverterService(fs, new AtomicJsonFileWriter(fs, coordinator));
        var descriptor = new DocumentDescriptor { ResourceId = new Uri(PrismaticConverterIntegrationProvider.ResourceUri), Kind = DocumentKind.ProjectIntegration };
        return (project, service, descriptor);
    }
    [Fact]
    public async Task LoadsActualDatabaseOptionsAndRewardMappings()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w);
        var doc = await service.LoadAsync(project, descriptor);
        Assert.Equal(2, doc.Items.Count); Assert.Contains(2, doc.UsableSynthChests);
        Assert.Empty(PrismaticConverterValidator.Validate(doc.Catalog, doc));
        Assert.Equal(42, doc.Catalog["recipes"]![0]!["extra"]!["keep"]!.GetValue<int>());
    }
    [Theory]
    [InlineData("reference")][InlineData("group")][InlineData("category")][InlineData("quantity")][InlineData("duplicate")][InlineData("condition")][InlineData("switch")][InlineData("nullRecipe")]
    public async Task InvalidCatalogIsRejectedBeforeWriting(string fault)
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w); var doc = await service.LoadAsync(project, descriptor);
        var next = doc.Catalog.DeepClone().AsObject(); var recipe = next["recipes"]![0]!;
        switch (fault)
        {
            case "reference": recipe["results"]![0]!["id"] = 999; break;
            case "group": recipe["ingredients"] = JsonNode.Parse("[{\"groupId\":\"missing\",\"quantity\":1}]"); break;
            case "category": recipe["categoryIds"] = JsonNode.Parse("[\"missing\"]"); break;
            case "quantity": recipe["results"]![0]!["quantity"] = -1; break;
            case "duplicate": next["recipes"]!.AsArray().Add(recipe.DeepClone()); break;
            case "condition": recipe["unlockWhen"] = JsonNode.Parse("{\"all\":[]}"); break;
            case "switch": recipe["unlockWhen"] = JsonNode.Parse("{\"switchId\":99}"); break;
            case "nullRecipe": next["recipes"]!.AsArray().Add(null); break;
        }
        var result = await service.SaveAsync(doc, next); Assert.Equal(DocumentSaveStatus.ValidationFailed, result.Status);
        Assert.Equal(Catalog, File.ReadAllText(doc.Snapshot.SourcePath));
    }
    [Fact]
    public async Task AtomicSavePreservesUnknownFieldsAndRejectsExternalEdits()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w); var doc = await service.LoadAsync(project, descriptor);
        var next = doc.Catalog.DeepClone().AsObject(); next["recipes"]![0]!["goldCost"] = 75;
        Assert.Equal(DocumentSaveStatus.Saved, (await service.SaveAsync(doc, next)).Status);
        Assert.Equal(42, JsonNode.Parse(File.ReadAllText(doc.Snapshot.SourcePath))!["recipes"]![0]!["extra"]!["keep"]!.GetValue<int>());
        Assert.Equal(DocumentSaveStatus.ExternalModification, (await service.SaveAsync(doc, next)).Status);
    }
    [Fact]
    public async Task SaveUsesRpgMakerCoexistenceGuard()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w, editorRunning: true); var doc = await service.LoadAsync(project, descriptor);
        Assert.Equal(DocumentSaveStatus.Failed, (await service.SaveAsync(doc, doc.Catalog)).Status);
        Assert.Equal(Catalog, File.ReadAllText(doc.Snapshot.SourcePath));
    }
    [Fact]
    public async Task MissingRewardsAndScriptsAreVisibleDiagnosticsRatherThanInventedRewards()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w); var doc = await service.LoadAsync(project, descriptor);
        doc.Catalog["recipes"]![0]!["requireUsableSynthChest"] = true;
        doc.Catalog["recipes"]![0]!["unlockWhen"] = JsonNode.Parse("{\"script\":\"return ctx.s(1) === true;\"}");
        var issues = PrismaticConverterValidator.Validate(doc.Catalog, doc with { UsableSynthChests = new HashSet<int>() });
        Assert.Equal(2, issues.Count); Assert.All(issues, i => Assert.False(i.IsError));
    }
    [Fact]
    public async Task ExplorerIntegrationExistsEvenIfRuntimePluginIsDisabled()
    {
        using var w = new TestWorkspace(); var (project, service, descriptor) = Setup(w);
        w.WriteFile("js/plugins.js", "var $plugins = [];");
        var provider = new PrismaticConverterIntegrationProvider(new FileSystemService()); Assert.True(await provider.IsAvailableAsync(project));
        var doc = await service.LoadAsync(project, descriptor); Assert.Contains(doc.CompatibilityWarnings, m => m.Contains("non è attivo"));
        var scan = await new PrismaticConverterPreflightProvider(new FileSystemService(), service).ScanAsync(project); Assert.NotEmpty(scan);
    }
    private sealed class Processes(bool running) : IRpgMakerProcessProvider { public bool IsRpgMakerRunning() => running; }
}
