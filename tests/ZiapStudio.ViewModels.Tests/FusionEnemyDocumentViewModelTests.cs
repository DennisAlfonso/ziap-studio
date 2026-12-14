using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Enemies;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Fusion.Enemies;
using ZiapStudio.Services.Integrations;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class FusionEnemyDocumentViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ziap-studio-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task List_GroupsFiltersAndSearches()
    {
        var viewModel = await CreateAsync();

        Assert.Equal(new[] { "Umbra", "Vermiglio", "Guardia" }, viewModel.Rows.Select(row => row.Name));
        Assert.Equal("Vermiglio", viewModel.SelectedRow!.Name);
        Assert.Equal("2 nemici · 1 collegati a Fusion · 1 slot liberi", viewModel.SummaryText);

        viewModel.SelectedFilter = viewModel.Filters.Single(filter => filter.Value == FusionEnemyDocumentViewModel.FilterFree);
        Assert.Equal(new[] { "Slot libero" }, viewModel.Rows.Select(row => row.Name));

        viewModel.SelectedFilter = viewModel.Filters[0];
        viewModel.SearchText = "umbra";
        Assert.Equal(new[] { "Vermiglio" }, viewModel.Rows.Select(row => row.Name));
        viewModel.SearchText = "#3";
        Assert.Equal(new[] { "Guardia" }, viewModel.Rows.Select(row => row.Name));
    }

    [Fact]
    public async Task Typing_ReachesTheSessionOnCommitAndMarksTheRow()
    {
        var viewModel = await CreateAsync();
        var name = viewModel.IdentityFields[0];

        name.Text = "Vermiglio Furioso";
        Assert.False(viewModel.Session.IsDirty);
        Assert.True(viewModel.HasPendingEdits);
        Assert.True(viewModel.CommitPendingEdits());

        Assert.True(viewModel.Session.IsDirty);
        Assert.False(viewModel.HasPendingEdits);
        Assert.True(name.IsModified);
        Assert.Equal("Vermiglio Furioso", viewModel.Title);
        Assert.True(viewModel.SelectedRow!.IsModified);
        Assert.Equal("Da salvare: FusionCombat.json, Enemies.json", viewModel.DirtyFilesText);

        Assert.True(viewModel.Session.Undo());
        Assert.Equal("Vermiglio", name.Text);
        Assert.False(viewModel.SelectedRow!.IsModified);
    }

    [Fact]
    public async Task InvalidPendingInputRemainsVisibleToTheShutdownGuard()
    {
        var viewModel = await CreateAsync();
        var tab = DocumentTabViewModel.CreateFusionEnemy(viewModel.Document, viewModel);
        var field = viewModel.StatFields.First();
        field.Text = "not a number";
        viewModel.CommitPendingEdits();
        Assert.True(field.HasError);
        Assert.True(viewModel.HasPendingEdits);
        Assert.True(tab.HasPendingEdits);
        Assert.True(tab.IsDirty);
    }

    [Fact]
    public async Task Create_SelectsTheNewEnemyAndUndoRemovesItEverywhere()
    {
        var viewModel = await CreateAsync();
        Assert.Equal("vermiglioCorazzato2", FusionEnemyDocumentViewModel.SuggestEntityId("Vermiglio Corazzàto 2"));
        Assert.Equal(new[] { "2", "3" }, viewModel.ModelChoices.Select(choice => choice.Value));
        Assert.Equal("#4 · sotto «Umbra»", viewModel.FreeSlotChoices.Single().Label);

        var result = viewModel.Create(new FusionEnemyCreationDraft
        {
            Name = "Vermiglio Corazzato",
            EntityId = "gruntArmored",
            ModelEnemyId = 2,
            Tags = ["enemy", "umbra"],
        });

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(4, viewModel.SelectedRow!.Entry.EnemyId);
        Assert.Equal("Fusion · evocabile", viewModel.StateLabel);
        Assert.True(viewModel.HasMessage);
        Assert.Equal(new[] { "enemy", "umbra" }, viewModel.Tags.Select(tag => tag.Tag));
        Assert.Contains(viewModel.InheritedRewards, line => line.Label == "Tag «umbra»");
        Assert.Empty(viewModel.FreeSlotChoices);

        Assert.True(viewModel.Session.Undo());
        Assert.False(viewModel.Session.IsDirty);
        Assert.DoesNotContain(viewModel.Rows, row => row.Entry.EntityId == "gruntArmored");
        Assert.Single(viewModel.FreeSlotChoices);
    }

    [Fact]
    public async Task Rules_SayWhoIsAffectedAndLinkingAnEnemyExtendsThem()
    {
        var viewModel = await CreateAsync();

        viewModel.ShowRules();
        Assert.True(viewModel.IsRulesSelected);
        Assert.Equal(new[] { "Tutti i nemici", "Tag «umbra»" }, viewModel.Rules.Select(rule => rule.Label));
        viewModel.SelectedRule = viewModel.Rules[1];
        Assert.Equal("Ogni modifica vale per 1 nemico: Vermiglio.", viewModel.RuleAffectedText);
        Assert.Single(viewModel.RuleRewards!.Drops);

        viewModel.Select(3);
        Assert.True(viewModel.CanLink);
        Assert.Equal("guardia", viewModel.LinkKeyText);
        viewModel.LinkTagsText = "enemy, umbra";
        viewModel.LinkToFusion();

        Assert.False(viewModel.HasLinkError, viewModel.LinkError);
        Assert.True(viewModel.HasEntity);
        viewModel.ShowRules();
        viewModel.SelectedRule = viewModel.Rules[1];
        Assert.Equal("Ogni modifica vale per 2 nemici: Vermiglio, Guardia.", viewModel.RuleAffectedText);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private async Task<FusionEnemyDocumentViewModel> CreateAsync()
    {
        Write("data/Enemies.json",
            "[\nnull,\n" + Enemy(1, "--> Umbra", "") + ",\n" + Enemy(2, "Vermiglio", "<ABS>\\nviewRadius:40\\n</ABS>") + ",\n" +
            Enemy(3, "Guardia", "") + ",\n" + Enemy(4, "", "") + "\n]");
        Write("data/Map021.json",
            "{\n\"height\":2,\"width\":3,\n\"events\":[\nnull,\n" +
            "{\"id\":1,\"name\":\"Vermiglio\",\"note\":\"\",\"pages\":[{\"image\":{\"characterName\":\"Umbra\",\"characterIndex\":6,\"direction\":2,\"pattern\":1},\"list\":[{\"code\":108,\"indent\":0,\"parameters\":[\"<ABS:2>\"]}]}],\"x\":0,\"y\":0}\n]\n}");
        Write("data/Items.json", "[null,{\"id\":75,\"name\":\"Scheggia\"}]");
        Write("data/FusionCombat.json",
            """
            {
              "schemaVersion": 1,
              "scalingProfiles": { "standard": {} },
              "rewardRules": {
                "global": { "tp": 25, "drops": [] },
                "tags": { "umbra": { "drops": [ { "type": "item", "dataId": 75, "quantity": 1, "chance": 0.35 } ] } }
              },
              "enemies": {
                "grunt": {
                  "name": "Vermiglio",
                  "identity": { "tags": [ "enemy", "umbra" ] },
                  "rewards": { "exp": 2, "gold": 0, "drops": [], "flyingBonuses": [] },
                  "abs": { "enemyId": 2, "spawnPrefabId": 1, "spawnAdapter": "alphaABS" },
                  "spawn": { "provider": "mapPrefab", "sourceMapId": 21, "prefabId": 1, "adapter": "alphaABS" }
                }
              },
              "bosses": {}
            }
            """);
        var fileSystem = new FileSystemService();
        var document = await new FusionEnemyWorkspaceService(fileSystem, new RpgMakerPluginRegistryService(fileSystem)).LoadAsync(
            new ZiapProject
            {
                Id = "test",
                Name = "Test",
                ProjectType = KnownProjectTypes.RpgMakerMz,
                Path = _root,
                IsZiapInitialized = true,
            },
            new DocumentDescriptor
            {
                Id = new DocumentId("test:database:enemies"),
                DisplayName = "Nemici",
                Kind = DocumentKind.RpgMakerDatabase,
                ResourceId = new Uri(FusionEnemyWorkspaceService.ResourceUri),
            });
        return new FusionEnemyDocumentViewModel(document, new FusionBossEditSession(document.EditSources()));
    }

    private void Write(string relativePath, string contents)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private static string Enemy(int id, string name, string note) =>
        $"{{\"id\":{id},\"actions\":[],\"battlerHue\":0,\"battlerName\":\"\",\"dropItems\":[],\"exp\":2,\"traits\":[{{\"code\":22,\"dataId\":0,\"value\":0.95}}],\"gold\":0,\"name\":\"{name}\",\"note\":\"{note}\",\"params\":[72,0,20,10,10,10,10,10]}}";
}
