using System.Globalization;
using System.Text.Json;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Providers;

namespace ZiapStudio.Services.Tests;

public sealed class FusionBossPlainLanguageTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData("darkRayTopPulse", "Dark ray top pulse")]
    [InlineData("organizationChief", "Organization chief")]
    [InlineData("player:defeated", "Player defeated")]
    [InlineData("boss_hp-bar", "Boss hp bar")]
    [InlineData("showHPBar", "Show HP bar")]
    [InlineData("  ", "")]
    public void Humanize_TurnsIdentifiersIntoReadableText(string identifier, string expected) =>
        Assert.Equal(expected, FusionBossLanguage.Humanize(identifier));

    [Theory]
    [InlineData("victory", "Vittoria")]
    [InlineData("failure", "Sconfitta")]
    [InlineData("intro", "Introduzione")]
    [InlineData("extinctionWipe", "Extinction wipe")]
    public void PhaseFallbackName_TranslatesTheCommonIds(string phaseId, string expected) =>
        Assert.Equal(expected, FusionBossLanguage.PhaseFallbackName(phaseId));

    [Theory]
    [InlineData("victory", true)]
    [InlineData("intro", true)]
    [InlineData("extinctionWipe", false)]
    public void HasKnownPhaseName_IsTrueOnlyForIdsWithAFixedTranslation(string phaseId, bool expected) =>
        Assert.Equal(expected, FusionBossLanguage.HasKnownPhaseName(phaseId));

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(10, "0.17 s")]
    [InlineData(60, "1 s")]
    [InlineData(90, "1.5 s")]
    [InlineData(600, "10 s")]
    [InlineData(3600, "1 min")]
    [InlineData(3900, "1 min 05 s")]
    public void FormatSeconds_ConvertsGameFramesAtSixtyPerSecond(int frames, string expected) =>
        Assert.Equal(expected, FusionBossLanguage.FormatSeconds(frames, Invariant));

    [Fact]
    public void FormatStart_MarksRuntimeDependentInstants() =>
        Assert.Equal("≥ 2 s", FusionBossLanguage.FormatStart(120, isExact: false, Invariant));

    [Theory]
    [InlineData(0, false, "istantanea")]
    [InlineData(0, true, "dipende dal gioco")]
    [InlineData(300, false, "5 s")]
    [InlineData(300, true, "almeno 5 s")]
    public void FormatSequenceDuration_ExplainsDynamicTiming(
        int frames,
        bool isDynamic,
        string expected) =>
        Assert.Equal(expected, FusionBossLanguage.FormatSequenceDuration(frames, isDynamic, Invariant));

    [Theory]
    [InlineData(600, 120)]
    [InlineData(12, 6)]
    [InlineData(3600, 600)]
    [InlineData(0, 60)]
    public void NiceTickFrames_PicksRoundSecondsForLabels(double maximumFrames, int expected) =>
        Assert.Equal(expected, FusionBossLanguage.NiceTickFrames(maximumFrames));

    [Theory]
    [InlineData("""["bossDefeated"]""", "Quando il boss viene sconfitto")]
    [InlineData("""{"signal":"player:defeated"}""", "Quando il giocatore viene sconfitto")]
    [InlineData("""["signal","engage"]""", "Quando arriva il segnale “engage”")]
    [InlineData("""["bossHpBelow",7000]""", "Quando i punti vita del boss scendono sotto 7000")]
    [InlineData("""["switch",123,true]""", "Quando l'interruttore #123 è attivo")]
    [InlineData("""["not",["waveComplete","wave"]]""", "Quando l'ondata “wave” non è ancora terminata")]
    [InlineData("""["puzzleCompleted","altars"]""", "Quando il puzzle “altars” viene completato")]
    [InlineData(
        """["any",["bossDefeated"],["bossHpBelow",1000]]""",
        "Quando il boss viene sconfitto oppure i punti vita del boss scendono sotto 1000")]
    [InlineData(
        """["all",["sequenceCompleted","flow"],["mechanicCompleted","shield"],["mechanicResolved","wipe"]]""",
        "Quando la sequenza “flow” si conclude, la meccanica “shield” viene completata e la meccanica “wipe” viene risolta")]
    public void DescribeTransition_WritesAnEveryDaySentence(string conditionJson, string expected)
    {
        using var document = JsonDocument.Parse(conditionJson);

        Assert.Equal(expected, FusionBossConditionDescriber.DescribeTransition(document.RootElement));
    }

    [Fact]
    public void DescribeTransition_CollapsesRepeatedSequenceFailuresAndUsesFriendlyNames()
    {
        using var document = JsonDocument.Parse(
            """["any",["sequenceFailed","a"],["sequenceFailed","b"],["sequenceFailed","c"]]""");
        var names = new Dictionary<string, string> { ["a"] = "Ciclo", ["b"] = "Raggi" };

        var text = FusionBossConditionDescriber.DescribeTransition(
            document.RootElement,
            id => names.GetValueOrDefault(id, id));

        Assert.Equal("Quando una delle sequenze “Ciclo”, “Raggi” o “c” fallisce", text);
    }

    [Fact]
    public void DescribeTransition_WithoutConditionSaysTheTransitionAlwaysApplies() =>
        Assert.Equal(
            "Sempre, appena la fase può terminare",
            FusionBossConditionDescriber.DescribeTransition(null));

    [Fact]
    public void Describe_KeepsUnknownConditionsReadableInsteadOfHidingThem()
    {
        using var document = JsonDocument.Parse("""["customGate",3]""");

        Assert.Equal(
            "si verifica «custom gate» (3)",
            FusionBossConditionDescriber.Describe(document.RootElement));
    }

    [Fact]
    public async Task Workspace_DescribesTransitionsAndCompoundWaitsInPlainLanguage()
    {
        using var workspace = new TestWorkspace();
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
            {"schemaVersion":1,"databaseVersion":"1.0.0","enemies":{"e":{}},"bosses":{"b":{"enemy":"e"}}}
            """);
        workspace.WriteFile(
            "data/FusionEncounters.json",
            """
            {
              "schemaVersion":1,
              "databaseVersion":"1.0.0",
              "encounters":{
                "fight":{
                  "displayName":"Duello",
                  "boss":"b",
                  "initialPhase":"combat",
                  "phases":{
                    "combat":{
                      "sequences":[
                        {"id":"cycle","displayName":"Ciclo principale","steps":[["wait",30]]},
                        {"id":"threshold","steps":[
                          {"waitUntil":["any",["bossDefeated"],["bossHpBelow",7000]]}
                        ]}
                      ],
                      "transitions":[
                        {"when":["bossDefeated"],"to":"victory"},
                        {"when":["any",["sequenceFailed","cycle"],["sequenceFailed","threshold"]],"to":"failure"},
                        {"to":"victory"}
                      ]
                    },
                    "victory":{},
                    "failure":{}
                  }
                }
              }
            }
            """);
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

        var combat = Assert.Single(Assert.Single(document.Encounters).Phases, phase => phase.Id == "combat");
        Assert.Collection(
            combat.Transitions,
            transition => Assert.Equal(
                "Quando il boss viene sconfitto",
                transition.ConditionDescription),
            transition => Assert.Equal(
                "Quando una delle sequenze “Ciclo principale” o “Threshold” fallisce",
                transition.ConditionDescription),
            transition => Assert.Equal(
                "Sempre, appena la fase può terminare",
                transition.ConditionDescription));
        // Il riassunto tecnico resta disponibile per la modalità avanzata.
        Assert.Equal("bossDefeated", combat.Transitions[0].ConditionSummary);
        var threshold = Assert.Single(combat.Sequences, sequence => sequence.Id == "threshold");
        Assert.Equal(
            "Attende il momento in cui il boss viene sconfitto oppure i punti vita del boss scendono sotto 7000.",
            threshold.Steps[0].Detail);
    }
}
