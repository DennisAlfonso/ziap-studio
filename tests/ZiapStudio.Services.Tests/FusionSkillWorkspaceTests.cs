using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Skills;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Fusion.Skills;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Providers;

namespace ZiapStudio.Services.Tests;

public sealed class FusionSkillWorkspaceTests
{
    [Fact]
    public async Task ProjectIntegration_AddsSkillArsenalAfterRpgMakerSkills()
    {
        using var workspace = new TestWorkspace();
        WriteSkillData(workspace);
        var service = new ProjectProviderService(new FileSystemService());

        var roots = await service.BuildExplorerAsync(CreateProject(workspace.RootPath));

        var database = roots.Single(node => node.Name == "Database").Children;
        var skillsIndex = database.ToList().FindIndex(node => node.Name == "Abilità");
        var arsenal = database[skillsIndex + 1];
        Assert.Equal("Arsenale abilità", arsenal.Name);
        Assert.Equal(FusionSkillIntegrationProvider.ResourceUri, arsenal.Document!.ResourceId.AbsoluteUri);
        Assert.DoesNotContain(
            roots.Single(node => node.Name == "System").Children.SelectMany(node => node.Children),
            node => node.Name == "Arsenale abilità");
    }

    [Fact]
    public async Task Workspace_CategorizesYatoWeaponAndEnemySkills()
    {
        using var workspace = new TestWorkspace();
        WriteSkillData(workspace);

        var document = await LoadAsync(workspace);

        Assert.Equal(FusionSkillCategory.Weapon, Skill(document, 3).Category);
        Assert.Equal(FusionSkillCategory.YatoHex, Skill(document, 31).Category);
        Assert.Equal(FusionSkillCategory.YatoClass, Skill(document, 33).Category);
        Assert.Equal(FusionSkillCategory.YatoHex, Skill(document, 51).Category);
        Assert.Equal(FusionSkillCategory.YatoClass, Skill(document, 53).Category);
        Assert.Equal(FusionSkillCategory.Enemy, Skill(document, 82).Category);
        Assert.Equal(new[] { "ABS Skill", "Redux" }, Skill(document, 31).SectionPath);
        Assert.Equal(3, Skill(document, 51).ClassId);
        Assert.Equal("Edrex", Skill(document, 51).ClassName);
        Assert.Equal(1, document.EmptySlotCount);
        Assert.Contains(document.Diagnostics, issue => issue.Code == "section.class-name-mismatch");
        Assert.Contains(Skill(document, 82).References, reference => reference.Kind == "Nemico" && reference.Id == 7);
        Assert.Contains(Skill(document, 3).References, reference => reference.Kind == "Arma" && reference.Id == 1);
    }

    [Fact]
    public async Task Workspace_MarksOnlyFullyAuthoredYatoSkillsAsComplete()
    {
        using var workspace = new TestWorkspace();
        WriteSkillData(workspace);

        var document = await LoadAsync(workspace);

        var torrent = Skill(document, 31);
        Assert.Equal(FusionSkillReadiness.Complete, torrent.Readiness);
        Assert.All(torrent.Checks, check => Assert.True(check.Passed, check.Label));
        Assert.Equal(FusionSkillReadiness.Draft, Skill(document, 33).Readiness);
        Assert.Contains(Skill(document, 33).Checks, check => check.Label == "Icona assegnata" && !check.Passed);
        Assert.Equal(FusionSkillReadiness.Placeholder, Skill(document, 51).Readiness);
        Assert.Equal(FusionSkillReadiness.NotApplicable, Skill(document, 3).Readiness);
        Assert.Contains(document.Diagnostics, issue => issue.Code == "skill.class-implicit" && issue.SkillId == 51);
        Assert.Contains(document.Diagnostics, issue => issue.Code == "skill.hex-stype" && issue.SkillId == 51);
        Assert.Contains(document.Diagnostics, issue => issue.Code == "skill.state-only-tag" && issue.SkillId == 31);
    }

    [Fact]
    public async Task Workspace_ResolvesFusionParametersAndLinkedStates()
    {
        using var workspace = new TestWorkspace();
        WriteSkillData(workspace);

        var document = await LoadAsync(workspace);

        var torrent = Skill(document, 31);
        Assert.Contains(torrent.Summary, field => field.Label == "Tempo di rilascio" && field.Value == "Medio");
        Assert.Contains(torrent.Summary, field => field.Label == "Costo risorsa" && field.Value.StartsWith("1 carica Hex"));
        var abs = Assert.Single(torrent.SpecialGroups, group => group.Title == "Alpha ABS");
        Assert.Contains(abs.Fields, field => field.Raw == "onStart:as_115" && field.Value.Contains("Risonanza di Sanji"));
        Assert.Contains(abs.Fields, field => field.Raw == "reloadTime:7" && field.Value == "7");

        var combustion = Assert.Single(torrent.States, link => link.StateId == 101);
        Assert.Equal("Bersaglio", combustion.Target);
        Assert.NotNull(combustion.EffectiveDot);
        Assert.Equal(0.1, combustion.EffectiveDot!.Rate);
        Assert.Equal(15, combustion.EffectiveDot.DurationSeconds);
        Assert.Equal("Maestria Hex", combustion.EffectiveDot.Stat);
        Assert.Equal("skill <FHD_DOT_DURATION>", combustion.EffectiveDot.DurationSource);
        Assert.Contains(combustion.State!.Traits, trait => trait.Label == "Resistenza" && trait.Value.Contains("-10%"));

        var resonance = Assert.Single(torrent.States, link => link.StateId == 115);
        Assert.Equal("Utilizzatore", resonance.Target);
        Assert.Contains(resonance.State!.Traits, trait => trait.Label == "Maestria Hex" && trait.Value.Contains("+10%"));
        Assert.Contains(resonance.State.Traits, trait => trait.Label == "Recupero" && trait.Value.Contains("-10%"));
        Assert.Contains(torrent.Effects, effect => effect.Label == "Aggiungi stato" && effect.Value.Contains("Combustione Cremisi"));
    }

    private static FusionSkill Skill(FusionSkillWorkspaceDocument document, int id) =>
        Assert.Single(document.Skills, skill => skill.Id == id);

    private static Task<FusionSkillWorkspaceDocument> LoadAsync(TestWorkspace workspace) =>
        new FusionSkillWorkspaceService(new FileSystemService()).LoadAsync(
            CreateProject(workspace.RootPath),
            new DocumentDescriptor
            {
                Id = new DocumentId("test:integration:fusion-skills"),
                DisplayName = "Arsenale abilità",
                Kind = DocumentKind.ProjectIntegration,
                ResourceId = new Uri(FusionSkillIntegrationProvider.ResourceUri),
            });

    private static void WriteSkillData(TestWorkspace workspace)
    {
        workspace.WriteFile(
            "data/System.json",
            """
            {
              "gameTitle": "Test",
              "skillTypes": ["", "Spadaccino", "Redux", "\\i[75] Hex"],
              "elements": ["", "Fisico", "Reuef"],
              "weaponTypes": ["", "Arma"],
              "terms": { "params": ["PS Massimi", "PT Massimi", "Potere", "Resistenza", "Numen", "Difesa Numen", "Agilità", "Recupero"] }
            }
            """);
        workspace.WriteFile(
            "data/Classes.json",
            """
            [null,
              { "id": 1, "name": "Redux", "learnings": [{ "level": 1, "skillId": 31 }] },
              { "id": 2, "name": "Ressax", "learnings": [] },
              { "id": 3, "name": "Edrex", "learnings": [] }
            ]
            """);
        workspace.WriteFile(
            "data/Weapons.json",
            """[null, { "id": 1, "name": "Spada", "traits": [{ "code": 35, "dataId": 3, "value": 1 }] }]""");
        workspace.WriteFile(
            "data/Enemies.json",
            """[null, null, null, null, null, null, null, { "id": 7, "name": "Vermiglio", "actions": [{ "skillId": 82, "rating": 5 }] }]""");
        workspace.WriteFile(
            "data/States.json",
            """
            [null,
              { "id": 101, "name": "Combustione Cremisi", "iconIndex": 67, "autoRemovalTiming": 2, "minTurns": 15, "maxTurns": 15,
                "traits": [{ "code": 21, "dataId": 3, "value": 0.9 }],
                "note": "<FHD_DOT:Redux>\n<FHD_DOT_RATE:0.1>\n<FHD_DOT_MIN:1>\n<zdpstato:Debuff>\n<zdpstatodesc:Brucia.>\n<zdpstatodescbrief:Brucia il bersaglio.>\n<FHD_DOT_STAT:MSH>" },
              { "id": 115, "name": "Risonanza di Sanji", "iconIndex": 67, "autoRemovalTiming": 2, "minTurns": 15, "maxTurns": 15,
                "traits": [{ "code": 21, "dataId": 2, "value": 1.1 }, { "code": 21, "dataId": 7, "value": 0.9 }, { "code": 24, "dataId": 1, "value": 1.1 }],
                "note": "<zdpstato:Buff>\n<zdpstatodesc:Potenzia.>\n<zdpstatodescbrief:Potenzia l'utilizzatore.>" }
            ]
            """);
        workspace.WriteFile("data/Skills.json", BuildSkillsJson());
    }

    private static string BuildSkillsJson()
    {
        var torrentNote = "<fhd_class:1>\\n<fhd_class_slot:1>\\n<fhd_class_cost:0>\\n<tpu_cost: 10000>\\n<No Recover All Clear>\\n" +
                          "<SkillCooldownLevel:Medio>\\n<SkillCostLevel:Medio>\\n<SkillTarget:Nemici vicini>\\n<SkillDuration:15>\\n" +
                          "<ABS>\\nrange:0\\nradius:3\\nonStart:as_115\\nreloadTime:7\\n</ABS>\\n<FHD_DOT_DURATION:15>\\n<FHD_DOT_STAT:MSH>";
        var entries = new Dictionary<int, string>
        {
            [1] = Skill(1, "---- ABS Skill"),
            [2] = Skill(2, "---> Spada"),
            [3] = Skill(3, "Attacco normale", damageType: 1, formula: "a.atk * 2"),
            [4] = Skill(4, string.Empty),
            [30] = Skill(30, "---> Redux"),
            [31] = Skill(31, "Torrente di Sanji", stypeId: 3, iconIndex: 67, scope: 2, damageType: 1, elementId: 2,
                formula: "Math.max(a.msh * 0.1, 1)", note: torrentNote, effects: """[{ "code": 21, "dataId": 101, "value1": 1, "value2": 0 }]""",
                description: "Scatena un <tooltip=\"combustioneCremisi\">torrente</tooltip>."),
            [33] = Skill(33, "Richiamo alla Determinazione", mpCost: 10, scope: 11,
                note: "<fhd_class:1>\\n<fhd_class_slot:3>\\n<SkillCooldownLevel:Medio>\\n<SkillCostLevel:Basso>\\n<SkillTarget:Utilizzatore>\\n<ABS>\\nreloadTime:7\\n</ABS>",
                description: "Aumenta il critico."),
            [50] = Skill(50, "---> Edrax"),
            [51] = Skill(51, "hex1", note: "<fhd_class_slot:1>\\n<tpu_cost: 10000>"),
            [53] = Skill(53, "classe1", note: "<fhd_class_slot:1>"),
            [80] = Skill(80, "---> Abilità Nemiche"),
            [81] = Skill(81, ">> Ravvicinato"),
            [82] = Skill(82, "Pugno", damageType: 1, formula: "a.atk"),
        };
        var max = entries.Keys.Max();
        var records = Enumerable.Range(1, max).Select(id => entries.GetValueOrDefault(id, "null"));
        return "[null," + string.Join(",", records) + "]";
    }

    private static string Skill(
        int id,
        string name,
        int stypeId = 1,
        int iconIndex = 0,
        int scope = 1,
        int mpCost = 0,
        int damageType = 0,
        int elementId = 0,
        string formula = "0",
        string note = "",
        string effects = "[]",
        string description = "") =>
        $$"""
        { "id": {{id}}, "name": "{{name}}", "stypeId": {{stypeId}}, "iconIndex": {{iconIndex}}, "scope": {{scope}},
          "mpCost": {{mpCost}}, "tpCost": 0, "tpGain": 0, "occasion": 0, "speed": 0, "successRate": 100, "repeats": 1,
          "hitType": 0, "animationId": 0, "messageType": 1, "message1": "", "message2": "",
          "requiredWtypeId1": 0, "requiredWtypeId2": 0,
          "damage": { "type": {{damageType}}, "elementId": {{elementId}}, "formula": "{{formula}}", "variance": 0, "critical": false },
          "description": "{{description.Replace("\"", "\\\"")}}", "effects": {{effects}}, "note": "{{note}}" }
        """;

    private static ZiapProject CreateProject(string path) => new()
    {
        Id = "test",
        Name = "Test",
        ProjectType = KnownProjectTypes.RpgMakerMz,
        Path = path,
        IsZiapInitialized = true,
    };
}
