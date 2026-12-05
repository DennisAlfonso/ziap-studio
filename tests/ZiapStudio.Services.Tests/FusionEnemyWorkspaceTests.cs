using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Core.Fusion.Enemies;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Enemies;
using ZiapStudio.Services.Integrations;

namespace ZiapStudio.Services.Tests;

public sealed class FusionEnemyWorkspaceTests
{
    [Fact]
    public async Task Load_JoinsRpgMakerRecordsFusionEntriesPrefabsAndUsages()
    {
        using var fixture = await EnemyFixture.CreateAsync();
        var roster = fixture.Roster();

        Assert.Equal(21, fixture.Document.SpawnMapId);
        Assert.True(fixture.Document.Plugins.FusionCombat);
        Assert.False(fixture.Document.Plugins.EnemyLevels);
        Assert.Equal("BonusGreen · vita 32|V", fixture.Document.Lookups.FlyingBonuses[1]);

        var header = roster.Single(entry => entry.EnemyId == 1);
        Assert.Equal(FusionEnemyLinkState.Header, header.State);
        Assert.Equal("Umbra", header.Name);

        var grunt = roster.Single(entry => entry.EnemyId == 2);
        Assert.Equal(FusionEnemyLinkState.Spawnable, grunt.State);
        Assert.Equal("grunt", grunt.EntityId);
        Assert.Equal("Umbra", grunt.Group);
        Assert.Equal(2, grunt.Prefab!.EventId);
        Assert.Contains(grunt.Usages, usage => usage.Kind == "Mappa" && usage.Detail == "2 eventi");
        Assert.Contains(grunt.Usages, usage => usage.Kind == "Scontro" && usage.Detail == "Ondata «adds»");
        Assert.Contains(grunt.Diagnostics, item => item.Code == "enemy.level-tags-inert");
        Assert.Contains(grunt.Diagnostics, item => item.Code == "rewards.legacy-bonuses");

        var manual = roster.Single(entry => entry.EnemyId == 3);
        Assert.Equal(FusionEnemyLinkState.RpgMakerOnly, manual.State);
        Assert.Contains(manual.Diagnostics, item => item.Code == "enemy.not-linked");

        Assert.Equal(FusionEnemyLinkState.EmptySlot, roster.Single(entry => entry.EnemyId == 4).State);

        var broken = roster.Single(entry => entry.EntityId == "ghost");
        Assert.Contains(broken.Diagnostics, item => item.Code == "entity.record-missing");
    }

    [Fact]
    public async Task Roster_ReportsAPrefabThatSpawnsAnotherEnemy()
    {
        using var fixture = await EnemyFixture.CreateAsync(workspace =>
            workspace.WriteFile("data/Map021.json", EnemyFixture.SpawnMap.Replace("<ABS:2>", "<ABS:3>")));

        var grunt = fixture.Roster().Single(entry => entry.EnemyId == 2);

        Assert.Equal(FusionEnemyLinkState.Linked, grunt.State);
        Assert.Contains(grunt.Diagnostics, item => item.Code == "spawn.event-mismatch");
    }

    [Fact]
    public void Note_EditsOnlyTheLinesItNeeds()
    {
        const string note = "Soldato Umbra.\n<ABS>\nviewRadius:40\n</ABS>\n<Maximum Level: 5>\n";

        var changed = FusionEnemyNote.SetAbsValue(note, "viewRadius", "12");
        var added = FusionEnemyNote.SetAbsValue(changed, "noApproach", "1");
        var removed = FusionEnemyNote.SetAbsValue(added, "viewRadius", "");
        var flagged = FusionEnemyNote.SetFlag(removed, "fhdNoTelegraph", true);

        Assert.Equal("Soldato Umbra.\n<ABS>\nviewRadius:12\n</ABS>\n<Maximum Level: 5>\n", changed);
        Assert.Equal("Soldato Umbra.\n<ABS>\nviewRadius:12\nnoApproach:1\n</ABS>\n<Maximum Level: 5>\n", added);
        Assert.Equal("Soldato Umbra.\n<ABS>\nnoApproach:1\n</ABS>\n<Maximum Level: 5>\n", removed);
        Assert.Equal("Soldato Umbra.\n<ABS>\nnoApproach:1\n</ABS>\n<Maximum Level: 5>\n<fhdNoTelegraph>\n", flagged);
        Assert.Equal(removed, FusionEnemyNote.SetFlag(flagged, "fhdNoTelegraph", false));
        Assert.Equal(new[] { "<Maximum Level: 5>" }, FusionEnemyNote.ReadLevelTags(note));
    }

    [Fact]
    public void Note_ClosesAnAbsTagThatHadNoBlock()
    {
        var note = FusionEnemyNote.SetAbsValue("Boss\r\n<ABS>\r\n<Level: 1>", "heavy", "1");

        Assert.Equal("Boss\r\n<ABS>\r\nheavy:1\r\n</ABS>\r\n<Level: 1>", note);
        Assert.Equal("1", FusionEnemyNote.ReadAbsValue(note, "heavy"));
        Assert.Equal("<ABS>\nheavy:1\n</ABS>", FusionEnemyNote.SetAbsValue("", "heavy", "1"));
    }

    [Fact]
    public async Task Editor_RenamesBothFilesInOneUndoStepAndRejectsBadValues()
    {
        using var fixture = await EnemyFixture.CreateAsync();
        var editor = fixture.Editor;

        Assert.Null(editor.SetName(2, "Vermiglio Furioso"));
        Assert.Equal("Vermiglio Furioso", editor.ReadEntityText("grunt", "name"));
        Assert.True(fixture.Session.Undo());
        Assert.False(fixture.Session.IsDirty);

        Assert.NotNull(editor.SetName(2, "  "));
        Assert.NotNull(editor.SetAbs(2, "viewRadius", "tanto"));
        Assert.NotNull(editor.SetAbs(2, "heavy", "2"));
        Assert.NotNull(editor.SetScalingProfile("grunt", "inesistente"));
        Assert.NotNull(editor.SetActions(2, [new FusionEnemyAction(0, 5)]));
        Assert.False(fixture.Session.IsDirty);

        Assert.Null(editor.SetAbs(2, "viewRadius", "9"));
        Assert.Equal("9", editor.ReadAbs(2, "viewRadius"));
        Assert.Null(editor.SetAttackElement(2, 3));
        Assert.Equal(3, editor.ReadAttackElement(2));
        Assert.Null(editor.SetActions(2, [new FusionEnemyAction(5, 7), new FusionEnemyAction(6, 3)]));
        Assert.Equal(new[] { new FusionEnemyAction(5, 7), new FusionEnemyAction(6, 3) }, editor.ReadActions(2));
    }

    [Fact]
    public async Task Rules_ShowWhereRewardsComeFromAndWhoARuleTouches()
    {
        using var fixture = await EnemyFixture.CreateAsync();
        var editor = fixture.Editor;

        var sources = editor.RewardSources("grunt");

        Assert.Equal(new[] { "global", "tag:umbra", "enemy:grunt" }, sources.Select(source => source.Id));
        Assert.Equal(25, sources[0].Tp);
        Assert.Equal(75, sources[1].Drops.Single().DataId);
        Assert.Equal(new[] { "grunt" }, editor.EntitiesAffectedBy(FusionEnemyEditor.TagRulePointer("umbra"), "umbra"));
        Assert.Equal(2, editor.EntitiesAffectedBy(FusionEnemyEditor.GlobalRulePointer, null).Count);

        Assert.Null(editor.SetRuleDrops(FusionEnemyEditor.TagRulePointer("umbra"), [new FusionBossDrop("item", 1, 2, 0.5)]));
        Assert.NotNull(editor.SetRuleDrops(FusionEnemyEditor.GlobalRulePointer, [new FusionBossDrop("item", 1, 1, 2)]));
        Assert.NotNull(editor.AddTagRule("umbra"));
        Assert.Null(editor.AddTagRule("boss"));
        Assert.Contains("boss", editor.RuleTags());
        Assert.Null(editor.RemoveTagRule("boss"));
        Assert.DoesNotContain("boss", editor.RuleTags());
    }

    [Fact]
    public async Task Create_BuildsRecordEntryAndPrefabAsOneUndoStep()
    {
        using var fixture = await EnemyFixture.CreateAsync();

        var result = fixture.Create("Vermiglio Corazzato", "gruntArmored");

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(4, result.EnemyId);
        Assert.Equal(4, result.PrefabEventId);
        var created = fixture.Roster().Single(entry => entry.EnemyId == 4);
        Assert.Equal(FusionEnemyLinkState.Spawnable, created.State);
        Assert.Equal("gruntArmored", created.EntityId);
        Assert.Equal(0, created.ErrorCount);
        Assert.Equal(72d, fixture.Editor.Bosses.ReadStat(4, 0));
        Assert.Equal("gruntArmored", fixture.Editor.ReadEntityText("gruntArmored", "integrations/statisticsTag"));
        Assert.Null(fixture.Session.GetValue(FusionBossDataSource.Combat, "/enemies/gruntArmored/integrations/encyclopediaEnemyId"));
        Assert.Equal(4d, fixture.Editor.ReadEntityNumber("gruntArmored", "spawn/prefabId"));

        // Modifica dentro il nemico appena creato, poi annulla e ripeti tutto: nulla si perde.
        Assert.Null(fixture.Editor.Bosses.SetExperience("gruntArmored", 40));
        Assert.True(fixture.Session.Undo());
        Assert.True(fixture.Session.Undo());
        Assert.False(fixture.Session.IsDirty);
        Assert.True(fixture.Session.Redo());
        Assert.True(fixture.Session.Redo());
        Assert.Equal(40d, fixture.Editor.Bosses.ReadReward("gruntArmored", "exp"));
    }

    [Fact]
    public async Task Create_RefusesTakenKeysAndModelsWithoutAPrefab()
    {
        using var fixture = await EnemyFixture.CreateAsync();

        Assert.False(fixture.Create("Doppione", "grunt").Succeeded);
        Assert.False(fixture.Create("Senza chiave", "9lives").Succeeded);
        Assert.False(fixture.Create("Senza prefab", "manualCopy", modelEnemyId: 3).Succeeded);
        Assert.False(fixture.Session.IsDirty);

        var withoutPrefab = fixture.Create("Senza prefab", "manualCopy", modelEnemyId: 3, createPrefab: false);
        Assert.True(withoutPrefab.Succeeded, withoutPrefab.Error);
        Assert.Equal(FusionEnemyLinkState.Linked, fixture.Roster().Single(entry => entry.EnemyId == 4).State);
        Assert.False(fixture.Session.IsSourceDirty(FusionBossDataSource.SpawnMap));
    }

    [Fact]
    public async Task Save_TouchesOnlyTheNewLinesOfRpgMakerFiles()
    {
        using var fixture = await EnemyFixture.CreateAsync();
        var enemiesBefore = File.ReadAllLines(fixture.EnemiesPath);
        var mapBefore = File.ReadAllText(fixture.MapPath);
        Assert.True(fixture.Create("Vermiglio Corazzato", "gruntArmored").Succeeded);
        Assert.Null(fixture.Editor.Bosses.SetStat(2, 0, 90));

        var result = await fixture.Authoring.SaveAsync(fixture.Session);

        Assert.Equal(DocumentSaveStatus.Saved, result.Status);
        Assert.False(fixture.Session.IsDirty);
        var enemiesAfter = File.ReadAllLines(fixture.EnemiesPath);
        Assert.Equal(enemiesBefore.Length, enemiesAfter.Length);
        var changedLines = Enumerable.Range(0, enemiesBefore.Length).Where(index => enemiesBefore[index] != enemiesAfter[index]).ToArray();
        Assert.Equal(new[] { 3, 5 }, changedLines);
        Assert.Contains("\"params\":[90,0,20,10,10,10,10,10]", enemiesAfter[3]);
        Assert.Contains("\"name\":\"Vermiglio Corazzato\"", enemiesAfter[5]);

        var mapAfter = File.ReadAllText(fixture.MapPath);
        var tail = "\n]\n}";
        Assert.EndsWith(tail, mapAfter);
        Assert.StartsWith(mapBefore[..^tail.Length], mapAfter);
        var inserted = mapAfter[(mapBefore.Length - tail.Length)..^tail.Length];
        Assert.StartsWith(",\n{\"id\":4,\"name\":\"Vermiglio Corazzato\"", inserted);
        Assert.Contains("<ABS:4>", inserted);
        Assert.DoesNotContain("<ABS:2>", inserted);

        using var reloaded = await EnemyFixture.OpenAsync(fixture.Workspace);
        Assert.Equal(FusionEnemyLinkState.Spawnable, reloaded.Roster().Single(entry => entry.EnemyId == 4).State);
        fixture.KeepWorkspace();
    }

    [Fact]
    public async Task Save_WritesNothingWhenAnyFileChangedOutsideStudio()
    {
        using var fixture = await EnemyFixture.CreateAsync();
        Assert.True(fixture.Create("Vermiglio Corazzato", "gruntArmored").Succeeded);
        var mapBefore = File.ReadAllText(fixture.MapPath);
        var enemiesBefore = File.ReadAllText(fixture.EnemiesPath);
        // FusionCombat.json è l'ultimo a essere scritto: il conflitto deve fermare anche i primi due.
        File.WriteAllText(fixture.CombatPath, File.ReadAllText(fixture.CombatPath) + "\n");

        var result = await fixture.Authoring.SaveAsync(fixture.Session);

        Assert.Equal(DocumentSaveStatus.ExternalModification, result.Status);
        Assert.Equal(mapBefore, File.ReadAllText(fixture.MapPath));
        Assert.Equal(enemiesBefore, File.ReadAllText(fixture.EnemiesPath));
        Assert.True(fixture.Session.IsDirty);
    }

    [Fact]
    public void Appender_RefusesToRewriteExistingEvents()
    {
        var original = JsonNode.Parse(EnemyFixture.SpawnMap)!;
        var working = original.DeepClone();
        working["events"]![2]!["name"] = "Altro";

        Assert.Throws<InvalidOperationException>(() => RpgMakerMapEventAppender.AppendedEvents(original, working));
    }

    private sealed class EnemyFixture : IDisposable
    {
        public const string SpawnMap =
            "{\n\"autoplayBgm\":false,\"height\":2,\"width\":3,\"data\":[0,0,0,0,0,0],\n\"events\":[\nnull,\n" +
            "{\"id\":1,\"name\":\"Decorazione\",\"note\":\"\",\"pages\":[{\"image\":{\"characterName\":\"\",\"characterIndex\":0,\"direction\":2,\"pattern\":0},\"list\":[{\"code\":0,\"indent\":0,\"parameters\":[]}]}],\"x\":0,\"y\":0},\n" +
            "{\"id\":2,\"name\":\"Vermiglio\",\"note\":\"<FusionPrefab:grunt>\",\"pages\":[{\"image\":{\"characterName\":\"Enemies/Umbra\",\"characterIndex\":6,\"direction\":2,\"pattern\":1},\"list\":[{\"code\":108,\"indent\":0,\"parameters\":[\"<ABS:2>\"]},{\"code\":108,\"indent\":0,\"parameters\":[\"<deadSwitch:A>\"]},{\"code\":0,\"indent\":0,\"parameters\":[]}]}],\"x\":1,\"y\":0},\n" +
            "{\"id\":3,\"name\":\"Città\",\"note\":\"\",\"pages\":[{\"image\":{\"characterName\":\"\",\"characterIndex\":0,\"direction\":2,\"pattern\":0},\"list\":[{\"code\":0,\"indent\":0,\"parameters\":[]}]}],\"x\":2,\"y\":0}\n]\n}";

        private bool _keep;

        private EnemyFixture(TestWorkspace workspace, FusionEnemyWorkspaceDocument document)
        {
            Workspace = workspace;
            Document = document;
            Session = new FusionBossEditSession(document.EditSources());
            Editor = new FusionEnemyEditor(Session);
            var fileSystem = new FileSystemService();
            var snapshots = new DocumentSnapshotService(fileSystem);
            Authoring = new FusionEnemyAuthoringService(
                new ExternalModificationDetector(fileSystem, snapshots),
                new AtomicJsonFileWriter(fileSystem),
                snapshots,
                fileSystem);
        }

        public TestWorkspace Workspace { get; }

        public FusionEnemyWorkspaceDocument Document { get; }

        public FusionBossEditSession Session { get; }

        public FusionEnemyEditor Editor { get; }

        public FusionEnemyAuthoringService Authoring { get; }

        public string EnemiesPath => Path.Combine(Workspace.RootPath, "data", "Enemies.json");

        public string CombatPath => Path.Combine(Workspace.RootPath, "data", "FusionCombat.json");

        public string MapPath => Path.Combine(Workspace.RootPath, "data", "Map021.json");

        public IReadOnlyList<FusionEnemyRosterEntry> Roster() => FusionEnemyRoster.Build(Editor, Document);

        public FusionEnemyCreationResult Create(string name, string entityId, int modelEnemyId = 2, bool createPrefab = true) =>
            FusionEnemyCreation.Create(
                Editor,
                new FusionEnemyCreationDraft
                {
                    Name = name,
                    EntityId = entityId,
                    ModelEnemyId = modelEnemyId,
                    Tags = ["enemy", "umbra"],
                    CreatePrefab = createPrefab,
                },
                Document.SpawnMapId,
                Document.Usages.Keys.ToHashSet());

        /// <summary>Il workspace è condiviso con un secondo fixture che lo eliminerà.</summary>
        public void KeepWorkspace() => _keep = true;

        public static async Task<EnemyFixture> CreateAsync(Action<TestWorkspace>? customize = null)
        {
            var workspace = new TestWorkspace();
            WriteProject(workspace);
            customize?.Invoke(workspace);
            return await OpenAsync(workspace);
        }

        public static async Task<EnemyFixture> OpenAsync(TestWorkspace workspace)
        {
            var fileSystem = new FileSystemService();
            var service = new FusionEnemyWorkspaceService(fileSystem, new RpgMakerPluginRegistryService(fileSystem));
            var document = await service.LoadAsync(
                new ZiapProject
                {
                    Id = "test",
                    Name = "Test",
                    ProjectType = KnownProjectTypes.RpgMakerMz,
                    Path = workspace.RootPath,
                    IsZiapInitialized = true,
                },
                new DocumentDescriptor
                {
                    Id = new DocumentId("test:database:enemies"),
                    DisplayName = "Nemici",
                    Kind = DocumentKind.RpgMakerDatabase,
                    ResourceId = new Uri(FusionEnemyWorkspaceService.ResourceUri),
                });
            return new EnemyFixture(workspace, document);
        }

        public void Dispose()
        {
            if (!_keep)
            {
                Workspace.Dispose();
            }
        }

        private static string Enemy(int id, string name, string note, int hp, int exp) =>
            $"{{\"id\":{id},\"actions\":[{{\"conditionParam1\":0,\"conditionParam2\":0,\"conditionType\":0,\"rating\":5,\"skillId\":5}}],\"battlerHue\":0,\"battlerName\":\"\",\"dropItems\":[{{\"dataId\":1,\"denominator\":1,\"kind\":0}}],\"exp\":{exp},\"traits\":[{{\"code\":22,\"dataId\":0,\"value\":0.95}},{{\"code\":31,\"dataId\":1,\"value\":0}}],\"gold\":0,\"name\":\"{name}\",\"note\":\"{note}\",\"params\":[{hp},0,20,10,10,10,10,10]}}";

        private static void WriteProject(TestWorkspace workspace)
        {
            workspace.WriteFile(
                "data/Enemies.json",
                "[\nnull,\n" +
                Enemy(1, "--> Umbra", "", 100, 0) + ",\n" +
                Enemy(2, "Vermiglio", "Soldato.\\n<ABS>\\nbonusOnDeadIds:1,2\\n</ABS>\\n<Maximum Level: 5>", 72, 2) + ",\n" +
                Enemy(3, "Guardia", "<ABS>\\nviewRadius:6\\n</ABS>", 300, 0) + ",\n" +
                Enemy(4, "", "", 100, 0) + "\n]");
            workspace.WriteFile("data/Map021.json", SpawnMap);
            workspace.WriteFile(
                "data/Map005.json",
                "{\"events\":[null," +
                "{\"id\":1,\"pages\":[{\"list\":[{\"code\":108,\"parameters\":[\"<ABS:2>\"]}]}]}," +
                "{\"id\":2,\"pages\":[{\"list\":[{\"code\":108,\"parameters\":[\"<ABS:2>\"]},{\"code\":108,\"parameters\":[\"<ABS:3>\"]}]}]}]}");
            workspace.WriteFile("data/MapInfos.json", "[null,{\"id\":5,\"name\":\"Foresta\"},{\"id\":21,\"name\":\"Prefab\"}]");
            workspace.WriteFile("data/Items.json", "[null,{\"id\":1,\"name\":\"Pozione\"},{\"id\":75,\"name\":\"Scheggia\"}]");
            workspace.WriteFile("data/Skills.json", "[null,{\"id\":5,\"name\":\"Morso\"},{\"id\":6,\"name\":\"Urlo\"}]");
            workspace.WriteFile("data/System.json", "{\"elements\":[\"\",\"Fisico\",\"Fuoco\",\"Umbra\"]}");
            workspace.WriteFile(
                "data/FusionCombat.json",
                """
                {
                  "schemaVersion": 1,
                  "databaseVersion": "0.8.0",
                  "scalingProfiles": { "standard": { "policy": "partyAverageClamped" } },
                  "rewardRules": {
                    "global": { "tp": 25, "drops": [ { "type": "item", "dataId": 1, "quantity": 1, "chance": 0.15 } ] },
                    "tags": { "umbra": { "drops": [ { "type": "item", "dataId": 75, "quantity": 1, "chance": 0.35 } ] } }
                  },
                  "enemies": {
                    "grunt": {
                      "name": "Vermiglio",
                      "identity": { "tags": [ "enemy", "umbra" ] },
                      "rewards": { "exp": 2, "gold": 0, "drops": [], "flyingBonuses": [] },
                      "abs": { "enemyId": 2, "spawnPrefabId": 2, "spawnAdapter": "alphaABS" },
                      "scaling": { "profile": "standard" },
                      "integrations": { "encyclopediaEnemyId": 2, "statisticsTag": "grunt", "questTags": [ "add" ] },
                      "spawn": { "provider": "mapPrefab", "sourceMapId": 21, "prefabId": 2, "adapter": "alphaABS" }
                    },
                    "ghost": {
                      "name": "Fantasma",
                      "identity": { "tags": [ "enemy" ] },
                      "rewards": { "exp": 0, "gold": 0, "drops": [], "flyingBonuses": [] },
                      "abs": { "enemyId": 99 }
                    }
                  },
                  "bosses": {}
                }
                """);
            workspace.WriteFile(
                "data/FusionEncounters.json",
                "{\"encounters\":{\"test\":{\"displayName\":\"Prova\",\"waveProfiles\":{\"adds\":{\"composition\":[{\"enemyId\":\"grunt\",\"count\":3}]}}}}}");
            workspace.WriteFile(
                "js/plugins.js",
                "var $plugins =\n[\n" +
                "{\"name\":\"Alpha_ABSZ\",\"status\":true,\"description\":\"\",\"parameters\":{}},\n" +
                "{\"name\":\"Alpha_ABSZ_Ext_FlyingBonuses\",\"status\":true,\"description\":\"\",\"parameters\":{\"enemies_afterDeathBonuses:structA\":\"[\\\"{\\\\\\\"image:str\\\\\\\":\\\\\\\"BonusGreen\\\\\\\",\\\\\\\"hpGainE\\\\\\\":\\\\\\\"32|V\\\\\\\",\\\\\\\"mpGainE\\\\\\\":\\\\\\\"0\\\\\\\"}\\\"]\"}},\n" +
                "{\"name\":\"VisuMZ_3_EnemyLevels\",\"status\":false,\"description\":\"\",\"parameters\":{}},\n" +
                "{\"name\":\"zenkaiDevPlugins/ZDP_FusionCombat\",\"status\":true,\"description\":\"\",\"parameters\":{}}\n];\n");
        }
    }
}
