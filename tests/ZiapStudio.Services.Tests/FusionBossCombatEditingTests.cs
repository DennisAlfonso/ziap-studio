using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.Integrations;

namespace ZiapStudio.Services.Tests;

public sealed class FusionBossCombatEditingTests
{
    [Fact]
    public async Task Load_ExposesCombatDataTheEnemyDatabaseAndWhoTakesPartInTheEncounter()
    {
        using var fixture = await CombatFixture.CreateAsync();

        Assert.True(fixture.Document.CanEditCombat);
        Assert.NotNull(fixture.Document.EnemySourceRoot);
        Assert.Equal("Elisir", fixture.Document.Lookups.Items[2]);
        Assert.Equal("Spada", fixture.Document.Lookups.NameOf(FusionBossDropTypes.Weapon, 1));
        Assert.Equal("#9", fixture.Document.Lookups.NameOf(FusionBossDropTypes.Item, 9));
        Assert.Equal("Boss", fixture.Document.Lookups.Enemies[1]);

        var links = fixture.Document.EncounterEntities
            .Where(link => link.EncounterId == "testEncounter")
            .ToArray();
        Assert.Collection(
            links,
            boss =>
            {
                Assert.Equal("bossEntity", boss.EntityId);
                Assert.Equal(FusionBossEntityRole.Boss, boss.Role);
            },
            shield =>
            {
                Assert.Equal("shieldEntity", shield.EntityId);
                Assert.Equal(FusionBossEntityRole.Shield, shield.Role);
                Assert.Contains("Arena di prova", shield.Origin);
            },
            add =>
            {
                Assert.Equal("addEntity", add.EntityId);
                Assert.Equal(FusionBossEntityRole.Support, add.Role);
                Assert.Contains("adds", add.Origin);
            });
    }

    [Fact]
    public async Task Session_KeepsEachFileApartButSharesOneUndoHistory()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var session = fixture.Session;
        Assert.False(session.IsDirty);

        Assert.Null(fixture.Editor.SetStat(1, 0, 8000));
        Assert.Null(fixture.Editor.SetBarCount("testBoss", 3));

        Assert.True(session.IsSourceDirty(FusionBossDataSource.Enemies));
        Assert.True(session.IsSourceDirty(FusionBossDataSource.Combat));
        Assert.False(session.IsSourceDirty(FusionBossDataSource.Encounters));
        Assert.Equal(
            new[] { FusionBossDataSource.Combat, FusionBossDataSource.Enemies },
            session.DirtySources);

        // L'ultima modifica fatta, ovunque sia, è la prima ad annullarsi.
        Assert.True(session.Undo());
        Assert.False(session.IsSourceDirty(FusionBossDataSource.Combat));
        Assert.True(session.IsSourceDirty(FusionBossDataSource.Enemies));
        Assert.True(session.Undo());
        Assert.False(session.IsDirty);
        Assert.True(session.Redo());
        Assert.True(session.IsSourceDirty(FusionBossDataSource.Enemies));
    }

    [Fact]
    public async Task Session_CanRemoveAPropertyAndBringItBack()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var session = fixture.Session;
        var pointer = "/bosses/testBoss/displayName";

        Assert.True(session.RemoveValue(FusionBossDataSource.Combat, pointer));
        Assert.Null(session.GetValue(FusionBossDataSource.Combat, pointer));
        Assert.True(session.IsDirty);
        Assert.False(session.RemoveValue(FusionBossDataSource.Combat, pointer));

        Assert.True(session.Undo());
        Assert.Equal("Il Boss", FusionBossJson.AsString(session.GetValue(FusionBossDataSource.Combat, pointer)));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public async Task Session_ReportsTheOriginalValueSoTheEditorCanFlagChanges()
    {
        using var fixture = await CombatFixture.CreateAsync();

        fixture.Editor.SetStat(1, 2, 99);

        Assert.Equal(99, fixture.Editor.ReadStat(1, 2));
        Assert.Equal(
            16,
            FusionBossJson.AsNumber(fixture.Session.GetOriginalValue(FusionBossDataSource.Enemies, "/1/params/2")));
    }

    [Fact]
    public async Task SetStat_RejectsWrongValuesAndTreatsTheSameValueAsNoChange()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var editor = fixture.Editor;

        Assert.NotNull(editor.SetStat(1, 0, 0));
        Assert.NotNull(editor.SetStat(1, 3, -1));
        Assert.NotNull(editor.SetStat(1, 3, 1.5));
        Assert.NotNull(editor.SetStat(1, 3, double.NaN));
        Assert.NotNull(editor.SetStat(1, 3, FusionBossStats.Maximum + 1));
        Assert.NotNull(editor.SetStat(99, 3, 5));
        Assert.False(fixture.Session.IsDirty);

        // Riscrivere il valore che c'è già non sporca il documento.
        Assert.Null(editor.SetStat(1, 0, 6000));
        Assert.False(fixture.Session.IsDirty);

        Assert.Null(editor.SetStat(1, 0, 7500));
        Assert.Equal(7500, editor.ReadStat(1, 0));
        Assert.Equal(300, editor.ReadStat(1, 1));
        Assert.True(fixture.Session.IsSourceDirty(FusionBossDataSource.Enemies));
    }

    [Fact]
    public async Task SetRate_UpdatesAnExistingTraitOrAddsOneWithoutTouchingTheOthers()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var editor = fixture.Editor;

        Assert.Equal(100, editor.ReadRate(1, 0));
        Assert.Null(editor.SetRate(1, 0, 90));
        Assert.Equal(90, editor.ReadRate(1, 0));

        // Lo scudo non aveva il tratto «evasione»: viene aggiunto, gli altri restano.
        Assert.Null(editor.ReadRate(2, 1));
        Assert.Null(editor.SetRate(2, 1, 12.5));
        Assert.Equal(12.5, editor.ReadRate(2, 1));
        var traits = Assert.IsType<JsonArray>(fixture.Session.GetValue(FusionBossDataSource.Enemies, "/2/traits"));
        Assert.Equal(3, traits.Count);

        Assert.NotNull(editor.SetRate(1, 0, -5));
        Assert.NotNull(editor.SetRate(1, 0, 5000));
    }

    [Fact]
    public async Task SetExperience_UpdatesBothPlacesWhenTheyAgreeAndOnlyFusionWhenTheyDiffer()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var editor = fixture.Editor;

        // Boss: 90 in Fusion e 90 nel database → si muovono insieme, con un solo annulla.
        Assert.Null(editor.SetExperience("bossEntity", 120));
        Assert.Equal(120, editor.ReadReward("bossEntity", "exp"));
        Assert.Equal(120, editor.ReadNumber(FusionBossDataSource.Enemies, "/1/exp"));
        Assert.True(fixture.Session.Undo());
        Assert.Equal(90, editor.ReadReward("bossEntity", "exp"));
        Assert.Equal(90, editor.ReadNumber(FusionBossDataSource.Enemies, "/1/exp"));
        Assert.False(fixture.Session.CanUndo);

        // Scudo: 0 in Fusion e 7 nel database → i due valori sono diversi di proposito.
        Assert.Null(editor.SetExperience("shieldEntity", 10));
        Assert.Equal(10, editor.ReadReward("shieldEntity", "exp"));
        Assert.Equal(7, editor.ReadNumber(FusionBossDataSource.Enemies, "/2/exp"));

        // Aiuto: database a 0 → il valore del database non si inventa.
        Assert.Null(editor.SetExperience("addEntity", 9));
        Assert.Equal(0, editor.ReadNumber(FusionBossDataSource.Enemies, "/3/exp"));

        Assert.NotNull(editor.SetExperience("bossEntity", -3));
        Assert.NotNull(editor.SetExperience("bossEntity", 2.5));
        Assert.NotNull(editor.SetExperience("ghost", 1));
    }

    [Fact]
    public async Task SetGold_FollowsTheSameRule()
    {
        using var fixture = await CombatFixture.CreateAsync();

        Assert.Null(fixture.Editor.SetGold("bossEntity", 40));

        Assert.Equal(40, fixture.Editor.ReadReward("bossEntity", "gold"));
        // Il database aveva 0 monete: resta com'è.
        Assert.Equal(0, fixture.Editor.ReadNumber(FusionBossDataSource.Enemies, "/1/gold"));
    }

    [Fact]
    public async Task HealthBars_ChangingTheCountKeepsExistingColorsAndCompletesTheRest()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var editor = fixture.Editor;
        Assert.Equal(2, editor.ReadBarCount("testBoss"));
        Assert.Equal(("#a84b0f", "#ff9f35"), editor.ReadBarColors("testBoss", 0));

        Assert.Null(editor.SetBarCount("testBoss", 3));

        Assert.Equal(3, editor.ReadBarCount("testBoss"));
        Assert.Equal(("#a84b0f", "#ff9f35"), editor.ReadBarColors("testBoss", 1));
        Assert.Equal(("#8f1327", "#f04b55"), editor.ReadBarColors("testBoss", 2));
        // La nuova barra è il livello più alto, il primo a consumarsi.
        var added = FusionBossBarDefaults.For(3, 0);
        Assert.Equal(added, editor.ReadBarColors("testBoss", 0));
        var colors = Assert.IsType<JsonArray>(
            fixture.Session.GetValue(FusionBossDataSource.Combat, "/bosses/testBoss/healthBars/colors"));
        Assert.Equal("bar3", FusionBossJson.AsString(colors[0]!["id"]));

        Assert.Null(editor.SetBarCount("testBoss", 1));
        Assert.Single(Assert.IsType<JsonArray>(
            fixture.Session.GetValue(FusionBossDataSource.Combat, "/bosses/testBoss/healthBars/colors")));
        Assert.Equal(("#8f1327", "#f04b55"), editor.ReadBarColors("testBoss", 0));

        Assert.Null(editor.SetBarCount("testBoss", 99));
        Assert.Equal(99, editor.ReadBarCount("testBoss"));
        Assert.Equal(("#8f1327", "#f04b55"), editor.ReadBarColors("testBoss", 98));

        Assert.NotNull(editor.SetBarCount("testBoss", 0));
        Assert.NotNull(editor.SetBarCount("testBoss", 100));
        Assert.NotNull(editor.SetBarCount("ghost", 2));
    }

    [Fact]
    public async Task HealthBars_ColorsAreValidatedAndNormalized()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var editor = fixture.Editor;

        Assert.NotNull(editor.SetBarColor("testBoss", 0, false, "rosso"));
        Assert.NotNull(editor.SetBarColor("testBoss", 0, false, "#12345"));
        Assert.NotNull(editor.SetBarColor("testBoss", 5, false, "#112233"));
        Assert.False(fixture.Session.IsDirty);

        Assert.Null(editor.SetBarColor("testBoss", 1, true, "ABC"));
        Assert.Equal(("#8f1327", "#aabbcc"), editor.ReadBarColors("testBoss", 1));

        Assert.Null(editor.SetShieldColor("testBoss", false, "#102030"));
        Assert.Equal(("#102030", "#c6d0d6"), editor.ReadShieldColors("testBoss"));
        Assert.NotNull(editor.SetShieldColor("testBoss", false, "nero"));
    }

    [Theory]
    [InlineData("#abc", "#aabbcc")]
    [InlineData("AABBCC", "#aabbcc")]
    [InlineData("  #3F87F5 ", "#3f87f5")]
    public void Color_AcceptsShortLongAndUppercaseForms(string input, string expected)
    {
        Assert.True(FusionBossColor.TryNormalize(input, out var hex));
        Assert.Equal(expected, hex);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#gggggg")]
    [InlineData("#1234567")]
    public void Color_RejectsAnythingElse(string input) =>
        Assert.False(FusionBossColor.TryNormalize(input, out _));

    [Fact]
    public void HealthBars_DefaultsFollowTheHudProgressionAndEndOnRed()
    {
        Assert.Equal("#123e96", FusionBossBarDefaults.For(3, 0).First);
        Assert.Equal("#a84b0f", FusionBossBarDefaults.For(3, 1).First);
        Assert.Equal("#8f1327", FusionBossBarDefaults.For(3, 2).First);
        Assert.Equal("#a84b0f", FusionBossBarDefaults.For(2, 0).First);
        Assert.Equal("#8f1327", FusionBossBarDefaults.For(1, 0).First);
    }

    [Fact]
    public async Task Drops_AreReadAndWrittenAsAWholeList()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var editor = fixture.Editor;
        var drops = editor.ReadDrops("bossEntity");
        var original = Assert.Single(drops);
        Assert.Equal(new FusionBossDrop("item", 2, 1, 0.35), original);

        Assert.Null(editor.SetDrops("bossEntity", [original, new FusionBossDrop("weapon", 1, 2, 0.025)]));

        var saved = editor.ReadDrops("bossEntity");
        Assert.Equal(2, saved.Count);
        Assert.Equal(new FusionBossDrop("weapon", 1, 2, 0.025), saved[1]);

        Assert.NotNull(editor.SetDrops("bossEntity", [new FusionBossDrop("gem", 1, 1, 0.5)]));
        Assert.NotNull(editor.SetDrops("bossEntity", [new FusionBossDrop("item", 0, 1, 0.5)]));
        Assert.NotNull(editor.SetDrops("bossEntity", [new FusionBossDrop("item", 1, 0, 0.5)]));
        Assert.NotNull(editor.SetDrops("bossEntity", [new FusionBossDrop("item", 1, 1, 1.5)]));
        Assert.Equal(2, editor.ReadDrops("bossEntity").Count);
    }

    [Fact]
    public async Task FlyingBonuses_AreValidated()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var editor = fixture.Editor;

        Assert.Equal(new FusionBossFlyingBonus(1, 1), Assert.Single(editor.ReadFlyingBonuses("bossEntity")));
        Assert.Null(editor.SetFlyingBonuses("bossEntity", [new FusionBossFlyingBonus(2, 0.5)]));
        Assert.Equal(new FusionBossFlyingBonus(2, 0.5), Assert.Single(editor.ReadFlyingBonuses("bossEntity")));
        Assert.NotNull(editor.SetFlyingBonuses("bossEntity", [new FusionBossFlyingBonus(0, 0.5)]));
        Assert.NotNull(editor.SetFlyingBonuses("bossEntity", [new FusionBossFlyingBonus(1, 2)]));
    }

    [Fact]
    public async Task Tags_NeedAtLeastOneAndOnlyAllowedCharacters()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var editor = fixture.Editor;

        Assert.NotNull(editor.SetTags("bossEntity", []));
        Assert.NotNull(editor.SetTags("bossEntity", ["  ", ""]));
        Assert.NotNull(editor.SetTags("bossEntity", ["con spazio"]));
        Assert.Equal(new[] { "enemy", "boss" }, editor.ReadTags("bossEntity"));

        Assert.Null(editor.SetTags("bossEntity", ["enemy", "Boss", "boss", "no_drop_orb"]));
        // I doppioni (anche con maiuscole diverse) si fondono: il gioco confronta i tag in minuscolo.
        Assert.Equal(new[] { "enemy", "Boss", "no_drop_orb" }, editor.ReadTags("bossEntity"));
    }

    [Fact]
    public async Task SetText_DoesNotCreateEmptyPropertiesThatNeverExisted()
    {
        using var fixture = await CombatFixture.CreateAsync();

        Assert.Null(fixture.Editor.SetText(FusionBossDataSource.Combat, "/bosses/testBoss/presentation", string.Empty));
        Assert.False(fixture.Session.IsDirty);

        Assert.Null(fixture.Editor.SetText(FusionBossDataSource.Combat, "/bosses/testBoss/displayName", "Nuovo nome"));
        Assert.Equal("Nuovo nome", fixture.Editor.ReadText(FusionBossDataSource.Combat, "/bosses/testBoss/displayName"));
    }

    [Fact]
    public async Task Save_WritesFusionFilesAsBeforeAndPatchesTheEnemyDatabaseInPlace()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var originalEnemies = await File.ReadAllTextAsync(fixture.EnemiesPath);
        var originalCombat = await File.ReadAllTextAsync(fixture.CombatPath);
        fixture.Editor.SetStat(1, 0, 8000);
        fixture.Editor.SetStat(1, 4, 25);
        fixture.Editor.SetBarCount("testBoss", 3);
        fixture.Editor.SetExperience("bossEntity", 100);

        var result = await fixture.Authoring.SaveAsync(fixture.Session);

        Assert.Equal(DocumentSaveStatus.Saved, result.Status);
        Assert.False(fixture.Session.IsDirty);
        Assert.False(fixture.Session.CanUndo);

        // Enemies.json: cambiano solo i quattro numeri toccati, il resto del testo è identico.
        var savedEnemies = await File.ReadAllTextAsync(fixture.EnemiesPath);
        var expected = originalEnemies
            .Replace("\"params\":[6000,300,16,135,10,", "\"params\":[8000,300,16,135,25,", StringComparison.Ordinal)
            .Replace("\"exp\":90,", "\"exp\":100,", StringComparison.Ordinal);
        Assert.NotEqual(originalEnemies, savedEnemies);
        Assert.Equal(expected, savedEnemies);

        var combat = JsonNode.Parse(await File.ReadAllTextAsync(fixture.CombatPath))!;
        Assert.Equal(3, combat["bosses"]!["testBoss"]!["healthBars"]!["count"]!.GetValue<int>());
        Assert.Equal(100, combat["enemies"]!["bossEntity"]!["rewards"]!["exp"]!.GetValue<int>());
        Assert.NotEqual(originalCombat, await File.ReadAllTextAsync(fixture.CombatPath));

        // Una seconda pressione di Salva non ha nulla da scrivere.
        Assert.Equal(DocumentSaveStatus.NoChanges, (await fixture.Authoring.SaveAsync(fixture.Session)).Status);
    }

    [Fact]
    public async Task Save_AddsATraitToTheEnemyDatabaseWithoutReformattingTheFile()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var originalLines = (await File.ReadAllTextAsync(fixture.EnemiesPath)).Split('\n');
        fixture.Editor.SetRate(2, 1, 12.5);

        var result = await fixture.Authoring.SaveAsync(fixture.Session);

        Assert.Equal(DocumentSaveStatus.Saved, result.Status);
        var savedLines = (await File.ReadAllTextAsync(fixture.EnemiesPath)).Split('\n');
        Assert.Equal(originalLines.Length, savedLines.Length);
        var changedLines = Enumerable.Range(0, savedLines.Length)
            .Where(index => originalLines[index] != savedLines[index])
            .ToArray();
        Assert.Equal(new[] { 3 }, changedLines);
        Assert.Contains("{\"code\":22,\"dataId\":1,\"value\":0.125}", savedLines[3], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_BlocksNewlyIntroducedErrorsAndWritesNothing()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var originalCombat = await File.ReadAllTextAsync(fixture.CombatPath);
        var originalEnemies = await File.ReadAllTextAsync(fixture.EnemiesPath);
        fixture.Editor.SetStat(1, 0, 9000);
        // Si aggira l'editor per simulare un colore già sbagliato che arriva da un'altra via.
        fixture.Session.SetValue(
            FusionBossDataSource.Combat,
            "/bosses/testBoss/healthBars/colors/0/color1",
            JsonValue.Create("rosso"));

        var result = await fixture.Authoring.SaveAsync(fixture.Session);

        Assert.Equal(DocumentSaveStatus.ValidationFailed, result.Status);
        Assert.Contains(result.Validation.Issues, issue => issue.Code == "combat.color-invalid");
        Assert.Equal(originalCombat, await File.ReadAllTextAsync(fixture.CombatPath));
        Assert.Equal(originalEnemies, await File.ReadAllTextAsync(fixture.EnemiesPath));
        Assert.True(fixture.Session.IsDirty);
    }

    [Fact]
    public async Task Save_DoesNotBlockOnProblemsThatWereAlreadyInTheFile()
    {
        using var fixture = await CombatFixture.CreateAsync(workspace =>
        {
            var path = Path.Combine(workspace.RootPath, "data", "FusionCombat.json");
            var json = JsonNode.Parse(File.ReadAllText(path))!;
            // Un'entità senza tag: il gioco la rifiuta, ma è un difetto che c'era già.
            json["enemies"]!["addEntity"]!["identity"]!["tags"] = new JsonArray();
            File.WriteAllText(path, json.ToJsonString());
        });
        fixture.Editor.SetStat(1, 0, 9000);

        var result = await fixture.Authoring.SaveAsync(fixture.Session);

        Assert.Equal(DocumentSaveStatus.Saved, result.Status);
        Assert.DoesNotContain(result.Validation.Issues, issue => issue.Code == "combat.entity-tags-missing");
    }

    [Fact]
    public async Task Save_StopsBeforeWritingAnythingWhenAFileChangedOnDisk()
    {
        using var fixture = await CombatFixture.CreateAsync();
        fixture.Editor.SetStat(1, 0, 8000);
        fixture.Editor.SetBarCount("testBoss", 3);
        var enemiesBefore = await File.ReadAllTextAsync(fixture.EnemiesPath);
        // Qualcuno (RPG Maker, git) cambia FusionCombat.json dopo l'apertura.
        await File.AppendAllTextAsync(fixture.CombatPath, " ");

        var result = await fixture.Authoring.SaveAsync(fixture.Session);

        Assert.Equal(DocumentSaveStatus.ExternalModification, result.Status);
        Assert.Contains("FusionCombat.json", result.Message);
        // Neppure Enemies.json, che pure era intatto, è stato scritto.
        Assert.Equal(enemiesBefore, await File.ReadAllTextAsync(fixture.EnemiesPath));
        Assert.True(fixture.Session.IsSourceDirty(FusionBossDataSource.Enemies));
        Assert.True(fixture.Session.IsSourceDirty(FusionBossDataSource.Combat));
    }

    [Fact]
    public async Task Save_DoesNotTouchFilesThatWereNotModified()
    {
        using var fixture = await CombatFixture.CreateAsync();
        var combatStamp = File.GetLastWriteTimeUtc(fixture.CombatPath);
        var encountersStamp = File.GetLastWriteTimeUtc(fixture.EncountersPath);
        await Task.Delay(30);
        fixture.Editor.SetStat(1, 0, 8000);

        await fixture.Authoring.SaveAsync(fixture.Session);

        Assert.Equal(combatStamp, File.GetLastWriteTimeUtc(fixture.CombatPath));
        Assert.Equal(encountersStamp, File.GetLastWriteTimeUtc(fixture.EncountersPath));
    }

    [Fact]
    public async Task Reload_ReadsTheSavedValuesBack()
    {
        using var fixture = await CombatFixture.CreateAsync();
        fixture.Editor.SetStat(1, 3, 200);
        fixture.Editor.SetBarColor("testBoss", 0, false, "#010203");
        await fixture.Authoring.SaveAsync(fixture.Session);

        var reloaded = await CombatFixture.LoadAsync(fixture.Workspace);
        var editor = new FusionBossCombatEditor(new FusionBossEditSession(reloaded));

        Assert.Equal(200, editor.ReadStat(1, 3));
        Assert.Equal("#010203", editor.ReadBarColors("testBoss", 0).First);
    }

    [Fact]
    public void EnemyChanges_ListOnlyTheTouchedValuesAndRefuseStructuralChanges()
    {
        var original = JsonNode.Parse("""[null,{"id":1,"name":"A","params":[1,2,3],"exp":5,"traits":[]}]""")!;
        var working = original.DeepClone();
        working[1]!["params"]![2] = 30;
        working[1]!["exp"] = 6;

        var changes = FusionBossEnemyChanges.Build(original, working);

        Assert.Equal(
            new[] { "params[2]", "exp" },
            changes.Select(change => change.PropertyPath).ToArray());
        Assert.All(changes, change => Assert.Equal("rpgmaker://database/enemies/1", change.Target));

        var withNewProperty = original.DeepClone();
        withNewProperty[1]!["extra"] = 1;
        Assert.Throws<InvalidOperationException>(() => FusionBossEnemyChanges.Build(original, withNewProperty));

        var withExtraRecord = original.DeepClone();
        withExtraRecord.AsArray().Add(JsonNode.Parse("""{"id":2}"""));
        Assert.Throws<InvalidOperationException>(() => FusionBossEnemyChanges.Build(original, withExtraRecord));
    }

    [Fact]
    public void Validator_FlagsTheProblemsTheGameWouldRejectOnLoad()
    {
        var combat = JsonNode.Parse("""
            {
              "scalingProfiles":{"story":{}},
              "enemies":{
                "a":{"identity":{"tags":["x"]},"rewards":{"exp":-1,"gold":0,"drops":[{"type":"item","dataId":0,"chance":2}],"flyingBonuses":[]},"abs":{"enemyId":4}},
                "b":{"identity":{"tags":[]},"rewards":{"exp":0,"gold":0,"drops":[],"flyingBonuses":[{"id":0}]},"abs":{"enemyId":4}}
              },
              "bosses":{"boss":{"enemy":"zzz","healthBars":{"count":100},"scaling":{"profile":"nope"}}}
            }
            """);
        var enemies = JsonNode.Parse("""[null,{"id":4,"name":"E","params":[0,0,0,0,0,0,0,0],"exp":1,"gold":0}]""");

        var codes = FusionBossCombatValidator.Validate(combat, enemies).Select(issue => issue.Code).ToHashSet();

        Assert.Contains("combat.reward-amount", codes);
        Assert.Contains("combat.drop-invalid", codes);
        Assert.Contains("combat.drop-chance", codes);
        Assert.Contains("combat.entity-tags-missing", codes);
        Assert.Contains("combat.bonus-invalid", codes);
        Assert.Contains("combat.enemy-id-duplicate", codes);
        Assert.Contains("combat.boss-entity-missing", codes);
        Assert.Contains("combat.health-bar-count", codes);
        Assert.Contains("combat.scaling-profile-missing", codes);
        Assert.Contains("enemies.param-invalid", codes);
    }

    [Fact]
    public async Task Validator_AcceptsTheRealisticFixtureWithoutIssues()
    {
        using var fixture = await CombatFixture.CreateAsync();

        var issues = FusionBossCombatValidator.Validate(
            fixture.Session.WorkingStateOf(FusionBossDataSource.Combat),
            fixture.Session.WorkingStateOf(FusionBossDataSource.Enemies));

        Assert.Empty(issues);
    }

    private sealed class CombatFixture : IDisposable
    {
        private CombatFixture(
            TestWorkspace workspace,
            FusionBossWorkspaceDocument document)
        {
            Workspace = workspace;
            Document = document;
            Session = new FusionBossEditSession(document);
            Editor = new FusionBossCombatEditor(Session);
            var fileSystem = new FileSystemService();
            var snapshots = new DocumentSnapshotService(fileSystem);
            Authoring = new FusionBossAuthoringService(
                new ExternalModificationDetector(fileSystem, snapshots),
                new AtomicJsonFileWriter(fileSystem),
                snapshots,
                fileSystem);
        }

        public TestWorkspace Workspace { get; }

        public FusionBossWorkspaceDocument Document { get; }

        public FusionBossEditSession Session { get; }

        public FusionBossCombatEditor Editor { get; }

        public FusionBossAuthoringService Authoring { get; }

        public string CombatPath => Path.Combine(Workspace.RootPath, "data", "FusionCombat.json");

        public string EnemiesPath => Path.Combine(Workspace.RootPath, "data", "Enemies.json");

        public string EncountersPath => Path.Combine(Workspace.RootPath, "data", "FusionEncounters.json");

        public static async Task<CombatFixture> CreateAsync(Action<TestWorkspace>? customize = null)
        {
            var workspace = new TestWorkspace();
            WriteProject(workspace);
            customize?.Invoke(workspace);
            return new CombatFixture(workspace, await LoadDocumentAsync(workspace));
        }

        public static Task<FusionBossWorkspaceDocument> LoadAsync(TestWorkspace workspace) =>
            LoadDocumentAsync(workspace);

        public void Dispose() => Workspace.Dispose();

        private static async Task<FusionBossWorkspaceDocument> LoadDocumentAsync(TestWorkspace workspace)
        {
            var fileSystem = new FileSystemService();
            var service = new FusionBossWorkspaceService(
                fileSystem,
                new RpgMakerPluginRegistryService(fileSystem));
            return await service.LoadAsync(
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
                    Id = new DocumentId("test:integration:fusion-boss"),
                    DisplayName = "Fusion Boss Battle",
                    Kind = DocumentKind.ProjectIntegration,
                    ResourceId = new Uri("fusionboss://workspace/"),
                    SourcePath = Path.Combine(workspace.RootPath, "data"),
                });
        }

        private static void WriteProject(TestWorkspace workspace)
        {
            workspace.WriteFile(
                "js/plugins.js",
                """
                var $plugins = [
                  {"name":"zenkaiDevPlugins/ZDP_FusionCombat","status":true,"parameters":{}},
                  {"name":"zenkaiDevPlugins/ZDP_FusionEncounter","status":true,"parameters":{}},
                  {"name":"zenkaiDevPlugins/ZDP_FusionArena","status":true,"parameters":{}}
                ];
                """);
            workspace.WriteFile(
                "data/FusionCombat.json",
                """
                {
                  "schemaVersion": 1,
                  "databaseVersion": "1.0.0",
                  "scalingProfiles": { "story": { "policy": "fixed" } },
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
                      "abs": { "enemyId": 1, "spawnPrefabId": 20, "spawnAdapter": "alphaABS", "viewRadius": 25 },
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
                      "scaling": { "profile": "story", "minimumDelta": 0, "maximumDelta": 5 }
                    }
                  }
                }
                """);
            workspace.WriteFile(
                "data/FusionEncounters.json",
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
                      "phases": { "combat": { "sequences": [ { "id": "main", "steps": [ [ "wait", 30 ] ] } ] } }
                    }
                  }
                }
                """);
            workspace.WriteFile(
                "data/FusionArenas.json",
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
            // Il formato di RPG Maker: un nemico per riga, righe terminate da LF, nessun a capo finale.
            workspace.WriteFile(
                "data/Enemies.json",
                string.Join(
                    "\n",
                    "[",
                    "null,",
                    "{\"id\":1,\"actions\":[],\"battlerHue\":0,\"battlerName\":\"\",\"dropItems\":[],\"exp\":90,\"traits\":[{\"code\":22,\"dataId\":0,\"value\":1},{\"code\":22,\"dataId\":1,\"value\":0},{\"code\":31,\"dataId\":1,\"value\":0}],\"gold\":0,\"name\":\"Boss\",\"note\":\"<ABS>\\n<Level: 1>\",\"params\":[6000,300,16,135,10,135,10,10]},",
                    "{\"id\":2,\"actions\":[],\"battlerHue\":0,\"battlerName\":\"\",\"dropItems\":[],\"exp\":7,\"traits\":[{\"code\":22,\"dataId\":0,\"value\":1},{\"code\":31,\"dataId\":1,\"value\":0}],\"gold\":0,\"name\":\"Scudo\",\"note\":\"\",\"params\":[500000,0,10,10,10,10,10,10]},",
                    "{\"id\":3,\"actions\":[],\"battlerHue\":0,\"battlerName\":\"\",\"dropItems\":[],\"exp\":0,\"traits\":[],\"gold\":0,\"name\":\"Aiuto\",\"note\":\"\",\"params\":[30,0,14,10,10,10,10,10]}",
                    "]"));
            workspace.WriteFile("data/Items.json", "[null,{\"id\":1,\"name\":\"Pozione\"},{\"id\":2,\"name\":\"Elisir\"}]");
            workspace.WriteFile("data/Weapons.json", "[null,{\"id\":1,\"name\":\"Spada\"}]");
            workspace.WriteFile("data/Armors.json", "[null,{\"id\":1,\"name\":\"Scudo di legno\"}]");
        }
    }
}
