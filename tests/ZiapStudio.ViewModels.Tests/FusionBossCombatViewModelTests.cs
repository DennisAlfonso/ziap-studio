using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.Integrations;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class FusionBossCombatViewModelTests
{
    [Fact]
    public async Task Opening_ListsBossShieldAndHelpersAndSelectsTheBoss()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;

        Assert.True(combat.IsAvailable);
        Assert.Collection(
            combat.Entities,
            boss => Assert.Equal("Boss", boss.RoleLabel),
            shield => Assert.Equal("Scudo", shield.RoleLabel),
            helper => Assert.Equal("Nemico evocato", helper.RoleLabel));
        Assert.Equal("bossEntity", combat.SelectedEntityId);
        Assert.True(combat.IsBossSelected);
        Assert.True(combat.HasShield);
        Assert.Equal(2, combat.Bars.Count);
        Assert.False(fixture.Session.IsDirty);
    }

    [Fact]
    public async Task Stats_UseTheGameVocabularyAndShowTheCurrentValues()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var stats = fixture.ViewModel.Combat.StatFields;

        Assert.Equal(
            ["Punti Salute", "Punti Tecnica", "Potere", "Resistenza", "Attacco magico", "Difesa magica", "Agilità", "Recupero"],
            stats.Select(stat => stat.Label).ToArray());
        Assert.Equal("6000", stats[0].Text);
        Assert.Equal("135", stats[3].Text);
        Assert.Equal(["Tasso di Colpo", "Evasione"], fixture.ViewModel.Combat.RateFields.Select(rate => rate.Label).ToArray());
        Assert.Equal("100", fixture.ViewModel.Combat.RateFields[0].Text);
    }

    [Fact]
    public async Task TypingAStat_IsRegisteredOnCommitAndCanBeRevertedOnItsOwn()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        var health = combat.StatFields[0];
        var attack = combat.StatFields[2];

        health.Text = "8000";
        Assert.True(health.HasPendingChanges);
        Assert.False(fixture.Session.IsDirty);

        Assert.True(health.Commit());

        Assert.True(fixture.Session.IsDirty);
        Assert.True(health.IsModified);
        Assert.False(attack.IsModified);
        Assert.Equal(8000, fixture.Editor.ReadStat(1, 0));
        Assert.False(health.HasPendingChanges);

        health.Reset();

        Assert.Equal("6000", health.Text);
        Assert.False(health.IsModified);
        Assert.False(fixture.Session.IsDirty);
    }

    [Fact]
    public async Task AWrongNumber_ShowsWhyAndLeavesTheDataAlone()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var health = fixture.ViewModel.Combat.StatFields[0];

        health.Text = "abc";
        Assert.False(health.Commit());
        Assert.Contains("numero", health.Error);

        health.Text = "0";
        Assert.False(health.Commit());
        Assert.True(health.HasError);
        Assert.False(fixture.Session.IsDirty);

        // Correggere il testo toglie l'errore.
        health.Text = "6500";
        Assert.False(health.HasError);
        Assert.True(health.Commit());
        Assert.Equal(6500, fixture.Editor.ReadStat(1, 0));
    }

    [Fact]
    public async Task CommittingPendingEdits_SavesWhatWasTypedEvenWithoutLeavingTheField()
    {
        using var fixture = await CombatFixture.CreateAsync();
        fixture.ViewModel.Combat.StatFields[2].Text = "77";

        // È ciò che fa Ctrl+S: registra il testo digitato prima di controllare le modifiche.
        Assert.True(fixture.ViewModel.CommitPendingEdits());

        Assert.Equal(77, fixture.Editor.ReadStat(1, 2));
        Assert.True(fixture.ViewModel.EditorIsDirty);
    }

    [Fact]
    public async Task SwitchingEnemy_KeepsWhatWasTypedAndShowsTheOtherEnemyData()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        combat.StatFields[0].Text = "9100";

        combat.SelectedEntity = combat.Entities.Single(entity => entity.EntityId == "shieldEntity");

        Assert.Equal(9100, fixture.Editor.ReadStat(1, 0));
        Assert.Equal("500000", combat.StatFields[0].Text);
        Assert.False(combat.IsBossSelected);
        Assert.Empty(combat.Bars);
        Assert.Empty(combat.BossFields);
    }

    [Fact]
    public async Task HealthBars_CountAndColorsGoThroughTheSameSession()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        Assert.Equal(1, combat.BarCountIndex);
        Assert.Contains("3.000", combat.BarSummaryText.Replace(",", ".").Replace(" ", string.Empty).Replace(" ", string.Empty), StringComparison.Ordinal);

        combat.BarCountIndex = 2;

        Assert.Equal(3, combat.Bars.Count);
        Assert.Equal(3, fixture.Editor.ReadBarCount("testBoss"));
        Assert.Contains("3 barre", combat.BarSummaryText);

        Assert.True(combat.Bars[0].SetColor(false, "#010203"));
        Assert.Equal("#010203", combat.Bars[0].Color1);
        Assert.False(combat.Bars[0].SetColor(true, "blu"));
        Assert.True(combat.Bars[0].HasError);
        Assert.Equal("#f04b55", combat.Bars[0].Color2);
    }

    [Fact]
    public async Task HealthBars_LogicalLevelsKeepTheirColorsAndSupportNinetyNineBars()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        Assert.Equal(["Barra 1", "Barra 2"], combat.Bars.Select(bar => bar.Title).ToArray());
        Assert.Equal("#8f1327", combat.Bars[0].Color1);
        Assert.Contains("ultima", combat.Bars[0].Subtitle);
        combat.BarCount = 99;
        Assert.Equal(99, combat.Bars.Count);
        Assert.Equal("Barra 99", combat.Bars[^1].Title);
        Assert.Equal("#123e96", combat.Bars[^1].Color1);
        Assert.Equal("#8f1327", combat.Bars[0].Color1);
        combat.BarCount = 1;
        Assert.Equal("#8f1327", Assert.Single(combat.Bars).Color1);
        combat.BarCount = 100;
        Assert.True(combat.HasBarsError);
        Assert.Single(combat.Bars);
    }

    [Fact]
    public async Task Presets_ApplyBothColorsAsOneUndoStepAndManualColorsRemainAvailable()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        var bar = combat.Bars[0];
        bar.SelectedPreset = bar.PresetChoices.Single(preset => preset.Id == "bar3");
        Assert.Equal(("#123e96", "#3f87f5"), (bar.Color1, bar.Color2));
        Assert.True(fixture.Session.Undo());
        Assert.False(fixture.Session.IsDirty);
        Assert.Equal(("#8f1327", "#f04b55"), (bar.Color1, bar.Color2));

        bar.Color1Text = "#010203";
        bar.Color2Text = "#040506";
        fixture.ViewModel.CommitPendingEdits();
        Assert.Equal(("#010203", "#040506"), (bar.Color1, bar.Color2));
        Assert.Equal("Personalizzata", bar.SelectedPreset!.Name);
        Assert.True(fixture.Session.Undo());
        Assert.False(fixture.Session.IsDirty);
    }

    [Fact]
    public async Task CatalogChanges_AreSharedButDoNotRewriteExistingBossColors()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        var changed = combat.BarPresets.Presets.Select(preset => preset.Id == "bar1"
            ? preset with { Color1 = "#112233", Note = "Rosso alternativo" } : preset).ToArray();
        await combat.BarPresets.SaveAsync(changed);
        combat.RefreshBarPresets();
        Assert.False(fixture.Session.IsDirty);
        Assert.Equal("#8f1327", combat.Bars[0].Color1);
        var other = new FusionBossDocumentViewModel(fixture.ViewModel.Document, fixture.Session, combat.BarPresets);
        Assert.Contains(other.Combat.Bars[0].PresetChoices, preset => preset.Note == "Rosso alternativo");
        combat.Bars[0].SelectedPreset = combat.Bars[0].PresetChoices.Single(preset => preset.Id == "bar1");
        Assert.Equal("#112233", combat.Bars[0].Color1);
        Assert.True(fixture.Session.IsDirty);
        combat.BarCount = 4;
        Assert.Equal("#112233", combat.Bars[0].Color1);
        Assert.Equal("#123e96", combat.Bars[3].Color1);
    }

    [Fact]
    public async Task AUndoElsewhere_RefreshesTheFieldsOnScreen()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        var health = combat.StatFields[0];
        health.Text = "7000";
        health.Commit();
        combat.BarCountIndex = 0;
        Assert.Single(combat.Bars);

        Assert.True(fixture.Session.Undo());
        Assert.Equal(2, combat.Bars.Count);
        Assert.Equal(1, combat.BarCountIndex);

        Assert.True(fixture.Session.Undo());
        Assert.Equal("6000", health.Text);
        Assert.False(health.IsModified);
        Assert.True(fixture.Session.Redo());
        Assert.Equal("7000", health.Text);
    }

    [Fact]
    public async Task Rewards_MentionTheDifferenceWithTheRpgMakerDatabase()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        combat.SelectedEntity = combat.Entities.Single(entity => entity.EntityId == "shieldEntity");

        var experience = combat.RewardFields[0];
        Assert.Equal("Esperienza", experience.Label);
        Assert.Equal("0", experience.Text);
        // Nel database lo scudo ha 7: il gioco ne userà uno solo, e il form lo dice.
        Assert.Contains("7", experience.Note);

        combat.SelectedEntity = combat.Entities.Single(entity => entity.EntityId == "bossEntity");
        Assert.Equal(string.Empty, combat.RewardFields[0].Note);
        Assert.Equal("Rod", combat.RewardFields[1].Label);
    }

    [Fact]
    public async Task Rewards_KeepTheTwoPlacesTogetherWhenTheyMatch()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var experience = fixture.ViewModel.Combat.RewardFields[0];

        experience.Text = "150";
        experience.Commit();

        Assert.Equal(150, fixture.Editor.ReadReward("bossEntity", "exp"));
        Assert.Equal(150, fixture.Editor.ReadNumber(FusionBossDataSource.Enemies, "/1/exp"));
        Assert.True(experience.IsModified);
        experience.Reset();
        Assert.Equal(90, fixture.Editor.ReadNumber(FusionBossDataSource.Enemies, "/1/exp"));
        Assert.False(experience.IsModified);
    }

    [Fact]
    public async Task Drops_ANewRowIsNotSavedUntilItIsComplete()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        var firstRow = Assert.Single(combat.Drops);
        Assert.Contains("Elisir", firstRow.SelectedItem!.Label);

        combat.AddDrop();
        Assert.Equal(2, combat.Drops.Count);
        Assert.False(combat.Drops[1].IsComplete);
        combat.CommitPending();
        Assert.False(fixture.Session.IsDirty);

        combat.Drops[1].SelectedItem = combat.Drops[1].Items.First(item => item.Label.StartsWith("Pozione", StringComparison.Ordinal));

        Assert.Equal(2, fixture.Editor.ReadDrops("bossEntity").Count);
        Assert.True(fixture.Session.IsDirty);
        Assert.Equal(2, combat.Drops.Count);

        combat.RemoveDrop(combat.Drops[1]);
        Assert.Single(fixture.Editor.ReadDrops("bossEntity"));
        Assert.False(fixture.Session.IsDirty);
    }

    [Fact]
    public async Task Drops_AnInvalidChanceBlocksTheWriteAndSaysWhy()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        var row = combat.Drops[0];

        row.ChanceText = "250";
        combat.CommitPending();

        Assert.True(row.HasError);
        Assert.Equal(0.35, fixture.Editor.ReadDrops("bossEntity")[0].Chance);
        Assert.False(fixture.Session.IsDirty);

        row.ChanceText = "20";
        combat.CommitPending();
        Assert.False(row.HasError);
        Assert.Equal(0.2, fixture.Editor.ReadDrops("bossEntity")[0].Chance);
    }

    [Fact]
    public async Task Tags_CanBeAddedAndRemovedButNeverEmptied()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        Assert.Equal(["enemy", "boss"], combat.Tags.Select(tag => tag.Tag).ToArray());

        combat.NewTagText = "no_drop_orb, umbra";
        combat.AddTags();

        Assert.Equal(["enemy", "boss", "no_drop_orb", "umbra"], combat.Tags.Select(tag => tag.Tag).ToArray());
        Assert.Equal(string.Empty, combat.NewTagText);

        combat.NewTagText = "tag con $";
        combat.AddTags();
        Assert.True(combat.HasTagsError);
        Assert.Equal(4, combat.Tags.Count);

        foreach (var tag in combat.Tags.ToArray())
        {
            combat.RemoveTag(tag);
        }
        Assert.Single(combat.Tags);
        Assert.True(combat.HasTagsError);
    }

    [Fact]
    public async Task AdvancedFields_AreOnlyForTheSelectedEnemyAndReachTheDatabaseNote()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;

        var note = combat.AdvancedFields.Single(field => field.IsMultiline);
        Assert.Contains("<ABS>", note.Text);
        note.Text = "<ABS>\n<Level: 5>";
        note.Commit();

        Assert.Equal("<ABS>\n<Level: 5>", fixture.Editor.ReadText(FusionBossDataSource.Enemies, "/1/note"));
        Assert.Contains(combat.InfoLines, line => line.Label == "Comportamento dichiarato" && line.HasNote);
        Assert.Contains(combat.InfoLines, line => line.Label == "Prefab di comparsa" && line.Value.Contains("#20"));
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public async Task ATextBoxEchoingLineBreaks_IsNotAnEdit(string newline)
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        var note = combat.AdvancedFields.Single(field => field.IsMultiline);
        Assert.Contains('\n', note.Text);

        // Una TextBox di WinUI restituisce \r al posto di \n: non deve sembrare una modifica.
        note.Text = note.Text.Replace("\n", newline, StringComparison.Ordinal);

        Assert.False(note.HasPendingChanges);
        Assert.False(fixture.ViewModel.CommitPendingEdits());
        Assert.False(fixture.Session.IsDirty);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void MultilineNotes_KeepAllLinesAndTheTrailingNewlineAcrossControlEchoAndEdits(string newline)
    {
        var saved = string.Join(newline, "<ABS>", "hitAnimationId:136", "</ABS>", "<Level: 1>", "");
        var current = saved;
        var writes = 0;
        var field = new FusionBossFieldViewModel(
            "Note", FusionBossFieldKind.MultilineText,
            read: () => current,
            write: text => { current = text; writes++; return null; },
            isModified: () => current != saved,
            reset: () => current = saved);

        field.Text = saved.Replace(newline, "\r", StringComparison.Ordinal);
        field.Refresh();
        Assert.False(field.Commit());
        Assert.Equal(0, writes);
        Assert.Equal(saved, current);

        field.Text = field.Text.Replace("Level: 1", "Level: 9", StringComparison.Ordinal);
        Assert.True(field.Commit());
        Assert.Equal(saved.Replace("Level: 1", "Level: 9", StringComparison.Ordinal), current);

        field.Reset();
        Assert.Equal(saved, current);
        Assert.False(field.HasPendingChanges);
        Assert.False(field.IsModified);
    }

    [Fact]
    public async Task EditingAMultilineNote_KeepsTheNewlineStyleOfTheFile()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var note = fixture.ViewModel.Combat.AdvancedFields.Single(field => field.IsMultiline);

        note.Text = "<ABS>\r<Level: 9>";
        Assert.True(note.Commit());

        Assert.Equal("<ABS>\n<Level: 9>", fixture.Editor.ReadText(FusionBossDataSource.Enemies, "/1/note"));
        Assert.True(fixture.Session.IsDirty);
    }

    [Fact]
    public async Task EveryEnemyAndField_StaysCleanWhenTheControlsEchoTheirValueBack()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;

        foreach (var entity in combat.Entities.ToArray())
        {
            combat.SelectedEntity = entity;
            var fields = combat.StatFields
                .Concat(combat.RateFields)
                .Concat(combat.RewardFields)
                .Concat(combat.AdvancedFields)
                .Concat(combat.BossFields)
                .Concat(combat.BossAdvancedFields)
                .Concat(combat.ShieldLabelField is null ? [] : [combat.ShieldLabelField])
                .ToArray();
            foreach (var field in fields)
            {
                field.Text = field.Text.Replace('\n', '\r');
            }
            fixture.ViewModel.CommitPendingEdits();
            Assert.False(fixture.Session.IsDirty);
        }
    }

    [Fact]
    public async Task BossFields_FlagDynamicNamesAndOfferTheExistingScalingProfiles()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combat = fixture.ViewModel.Combat;
        Assert.Equal("Il Boss", combat.BossFields[0].Text);
        Assert.False(combat.HasBossNameNote);

        combat.BossFields[0].Text = "{mdv[1].Nomi[78].name}";
        combat.BossFields[0].Commit();
        Assert.True(combat.HasBossNameNote);

        var profile = combat.BossAdvancedFields.Single(field => field.IsChoice);
        Assert.Contains(profile.Choices, choice => choice.Value == "story");
        Assert.All(combat.BossAdvancedFields.Where(field => field.Label.StartsWith("Livelli", StringComparison.Ordinal)),
            field => Assert.True(field.HasNote));
    }

    [Fact]
    public async Task ViewState_RemembersWhichEnemyWasOpenAcrossAReload()
    {
        using var fixture = await CombatFixture.CreateAsync();
        fixture.ViewModel.Combat.SelectEntity("shieldEntity");
        fixture.ViewModel.ShowSection(FusionBossSection.Boss);
        var state = fixture.ViewModel.CaptureViewState();

        var reloaded = fixture.CreateViewModel();
        reloaded.RestoreViewState(state);

        Assert.Equal(FusionBossSection.Boss, reloaded.ActiveSection);
        Assert.Equal("shieldEntity", reloaded.Combat.SelectedEntityId);
    }

    [Fact]
    public async Task Navigation_FromAControlOpensTheBossSectionOnTheRightEnemy()
    {
        using var fixture = await CombatFixture.CreateAsync();

        Assert.True(fixture.ViewModel.NavigateTo(new Uri("fusionboss://workspace/combat/enemies/addEntity")));

        Assert.Equal(FusionBossSection.Boss, fixture.ViewModel.ActiveSection);
        Assert.Equal("addEntity", fixture.ViewModel.Combat.SelectedEntityId);
        Assert.True(fixture.ViewModel.NavigateTo(new Uri("fusionboss://workspace/combat/bosses/testBoss")));
        Assert.False(fixture.ViewModel.NavigateTo(new Uri("fusionboss://workspace/combat/bosses/ghost")));
    }

    [Fact]
    public async Task WithoutCombatData_TheSectionExplainsWhyItIsUnavailable()
    {
        using var fixture = await CombatFixture.CreateAsync(deleteCombat: true);

        Assert.False(fixture.ViewModel.Combat.IsAvailable);
        Assert.Empty(fixture.ViewModel.Combat.Entities);
        Assert.Contains("FusionCombat.json", fixture.ViewModel.Combat.UnavailableText);
    }

    private sealed class CombatFixture : IDisposable
    {
        private readonly string _root;
        private readonly FusionBossWorkspaceDocument _document;

        private CombatFixture(string root, FusionBossWorkspaceDocument document)
        {
            _root = root;
            _document = document;
            Session = new FusionBossEditSession(document);
            Editor = new FusionBossCombatEditor(Session);
            ViewModel = new FusionBossDocumentViewModel(document, Session);
        }

        public FusionBossEditSession Session { get; }

        public FusionBossCombatEditor Editor { get; }

        public FusionBossDocumentViewModel ViewModel { get; }

        public FusionBossDocumentViewModel CreateViewModel() => new(_document, Session);

        public static async Task<CombatFixture> CreateAsync(bool deleteCombat = false)
        {
            var root = Path.Combine(Path.GetTempPath(), "ziap-studio-vm-tests", Guid.NewGuid().ToString("N"));
            WriteProject(root);
            if (deleteCombat)
            {
                File.Delete(Path.Combine(root, "data", "FusionCombat.json"));
            }
            var fileSystem = new FileSystemService();
            var service = new FusionBossWorkspaceService(
                fileSystem,
                new RpgMakerPluginRegistryService(fileSystem));
            var document = await service.LoadAsync(
                new ZiapProject
                {
                    Id = "test",
                    Name = "Test",
                    ProjectType = KnownProjectTypes.RpgMakerMz,
                    Path = root,
                    IsZiapInitialized = true,
                },
                new DocumentDescriptor
                {
                    Id = new DocumentId("test:integration:fusion-boss"),
                    DisplayName = "Fusion Boss Battle",
                    Kind = DocumentKind.ProjectIntegration,
                    ResourceId = new Uri("fusionboss://workspace/"),
                    SourcePath = Path.Combine(root, "data"),
                });
            return new CombatFixture(root, document);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        private static void WriteProject(string root)
        {
            Directory.CreateDirectory(Path.Combine(root, "js"));
            Directory.CreateDirectory(Path.Combine(root, "data"));
            File.WriteAllText(
                Path.Combine(root, "js", "plugins.js"),
                """
                var $plugins = [
                  {"name":"zenkaiDevPlugins/ZDP_FusionCombat","status":true,"parameters":{}},
                  {"name":"zenkaiDevPlugins/ZDP_FusionEncounter","status":true,"parameters":{}},
                  {"name":"zenkaiDevPlugins/ZDP_FusionArena","status":true,"parameters":{}}
                ];
                """);
            File.WriteAllText(
                Path.Combine(root, "data", "FusionCombat.json"),
                """
                {
                  "schemaVersion": 1,
                  "databaseVersion": "1.0.0",
                  "scalingProfiles": { "story": { "policy": "recommendedLevel", "recommendedLevel": 18 } },
                  "rewardRules": { "global": { "tp": 25, "drops": [], "flyingBonuses": [] }, "tags": {} },
                  "enemies": {
                    "bossEntity": {
                      "name": "Boss",
                      "identity": { "tags": [ "enemy", "boss" ] },
                      "rewards": {
                        "exp": 90,
                        "gold": 0,
                        "drops": [ { "type": "item", "dataId": 2, "quantity": 1, "chance": 0.35 } ],
                        "flyingBonuses": [ { "id": 1, "chance": 1 } ]
                      },
                      "abs": { "enemyId": 1, "spawnPrefabId": 20, "spawnAdapter": "alphaABS", "viewRadius": 25, "aggressive": true },
                      "scaling": { "profile": "story" }
                    },
                    "shieldEntity": {
                      "name": "Scudo",
                      "identity": { "tags": [ "enemy", "bossPart" ] },
                      "rewards": { "exp": 0, "gold": 0, "drops": [], "flyingBonuses": [] },
                      "abs": { "enemyId": 2 }
                    },
                    "addEntity": {
                      "name": "Aiuto",
                      "identity": { "tags": [ "enemy", "add" ] },
                      "rewards": { "exp": 5, "gold": 0, "drops": [], "flyingBonuses": [] },
                      "abs": { "enemyId": 3 }
                    }
                  },
                  "bosses": {
                    "testBoss": {
                      "enemy": "bossEntity",
                      "displayName": "Il Boss",
                      "healthBars": {
                        "count": 2,
                        "colors": [
                          { "id": "bar1", "color1": "#a84b0f", "color2": "#ff9f35" },
                          { "id": "bar2", "color1": "#8f1327", "color2": "#f04b55" }
                        ]
                      },
                      "shieldBar": {
                        "sourceRole": "shield",
                        "label": "Scudo",
                        "color": { "color1": "#5f6972", "color2": "#c6d0d6" }
                      },
                      "scaling": { "profile": "story", "minimumDelta": 0, "maximumDelta": 5 },
                      "presentation": { "bossTheme": "Brano 1" }
                    }
                  }
                }
                """);
            File.WriteAllText(
                Path.Combine(root, "data", "FusionEncounters.json"),
                """
                {
                  "schemaVersion": 1,
                  "databaseVersion": "1.0.0",
                  "encounters": {
                    "testEncounter": {
                      "displayName": "Scontro di prova",
                      "boss": "testBoss",
                      "initialPhase": "combat",
                      "waveProfiles": { "adds": { "composition": [ { "enemyId": "addEntity", "count": 2 } ] } },
                      "phases": { "combat": { "sequences": [ { "id": "main", "displayName": "Principale", "steps": [ [ "wait", 30 ] ] } ] } }
                    }
                  }
                }
                """);
            File.WriteAllText(
                Path.Combine(root, "data", "FusionArenas.json"),
                """
                {
                  "schemaVersion": 1,
                  "databaseVersion": "1.0.0",
                  "arenas": {
                    "testArena": {
                      "displayName": "Arena di prova",
                      "encounterId": "testEncounter",
                      "mapIds": [ 1 ],
                      "bindings": {
                        "boss": { "role": "boss", "entityId": "bossEntity" },
                        "shield": { "role": "shield", "entityId": "shieldEntity" }
                      },
                      "anchors": { "bossSpawn": { "count": 1 } },
                      "completionProfile": "complete"
                    }
                  },
                  "completionProfiles": { "complete": {} }
                }
                """);
            File.WriteAllText(
                Path.Combine(root, "data", "Enemies.json"),
                string.Join(
                    "\n",
                    "[",
                    "null,",
                    "{\"id\":1,\"actions\":[],\"battlerHue\":0,\"battlerName\":\"\",\"dropItems\":[],\"exp\":90,\"traits\":[{\"code\":22,\"dataId\":0,\"value\":1},{\"code\":22,\"dataId\":1,\"value\":0},{\"code\":31,\"dataId\":1,\"value\":0}],\"gold\":0,\"name\":\"Boss\",\"note\":\"<ABS>\\n<Level: 1>\",\"params\":[6000,300,16,135,10,135,10,10]},",
                    "{\"id\":2,\"actions\":[],\"battlerHue\":0,\"battlerName\":\"\",\"dropItems\":[],\"exp\":7,\"traits\":[{\"code\":22,\"dataId\":0,\"value\":1},{\"code\":31,\"dataId\":1,\"value\":0}],\"gold\":0,\"name\":\"Scudo\",\"note\":\"\",\"params\":[500000,0,10,10,10,10,10,10]},",
                    "{\"id\":3,\"actions\":[],\"battlerHue\":0,\"battlerName\":\"\",\"dropItems\":[],\"exp\":0,\"traits\":[],\"gold\":0,\"name\":\"Aiuto\",\"note\":\"\",\"params\":[30,0,14,10,10,10,10,10]}",
                    "]"));
            File.WriteAllText(
                Path.Combine(root, "data", "Items.json"),
                "[null,{\"id\":1,\"name\":\"Pozione\"},{\"id\":2,\"name\":\"Elisir\"}]");
            File.WriteAllText(Path.Combine(root, "data", "Weapons.json"), "[null,{\"id\":1,\"name\":\"Spada\"}]");
            File.WriteAllText(Path.Combine(root, "data", "Armors.json"), "[null,{\"id\":1,\"name\":\"Scudo di legno\"}]");
        }
    }
}
