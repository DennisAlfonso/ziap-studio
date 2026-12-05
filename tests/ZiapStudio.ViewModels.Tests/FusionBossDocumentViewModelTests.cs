using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.Integrations;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class FusionBossDocumentViewModelTests
{
    [Fact]
    public async Task Opening_StartsOnTheFirstPhaseThatHasContentAndIsNotDirty()
    {
        using var fixture = await BossFixture.CreateAsync();

        var viewModel = fixture.CreateViewModel();

        Assert.False(viewModel.EditorIsDirty);
        Assert.Equal("Alpha", viewModel.SelectedEncounter!.DisplayName);
        // L'ingresso non ha sequenze: si parte dal duello, non da una schermata vuota.
        Assert.Equal("combat", viewModel.SelectedPhase!.Id);
        Assert.Equal("cycle", viewModel.SelectedSequence!.Id);
    }

    [Fact]
    public async Task BrowsingEveryEncounterPhaseAndSequence_NeverDirtiesTheDocument()
    {
        using var fixture = await BossFixture.CreateAsync();
        var viewModel = fixture.CreateViewModel();

        foreach (var encounter in viewModel.Encounters)
        {
            viewModel.SelectedEncounter = encounter;
            foreach (var phase in encounter.Phases)
            {
                viewModel.SelectedPhase = phase;
                foreach (var sequence in phase.Sequences)
                {
                    viewModel.SelectedSequence = sequence;
                }
            }
        }
        viewModel.ActiveSection = FusionBossSection.Sequences;
        viewModel.ActiveSection = FusionBossSection.Arena;

        Assert.False(viewModel.EditorIsDirty);
        Assert.False(fixture.Session.IsDirty);
    }

    [Fact]
    public async Task TypingInOnePhase_ThenSwitching_WritesOnlyThatPhase()
    {
        using var fixture = await BossFixture.CreateAsync();
        var viewModel = fixture.CreateViewModel();
        viewModel.IsEditing = true;
        var combat = viewModel.SelectedPhase!;
        var intro = viewModel.Phases.Single(phase => phase.Id == "intro");

        viewModel.EditorPhaseSummary = "Nuovo riassunto";
        viewModel.SelectedPhase = intro;

        Assert.True(viewModel.EditorIsDirty);
        Assert.Equal(
            "Nuovo riassunto",
            Text(fixture.Session, "/encounters/alpha/phases/combat/summary"));
        Assert.Equal("Duello", Text(fixture.Session, "/encounters/alpha/phases/combat/displayName"));
        Assert.Equal("Schivare", Text(fixture.Session, "/encounters/alpha/phases/combat/playerGoal"));
        // La fase che si stava aprendo e le fasi con lo stesso id in altri scontri non cambiano.
        Assert.Equal("Intro alpha", Text(fixture.Session, "/encounters/alpha/phases/intro/summary"));
        Assert.Equal("Combat beta", Text(fixture.Session, "/encounters/beta/phases/combat/summary"));
        Assert.Equal("Altro duello", Text(fixture.Session, "/encounters/beta/phases/combat/displayName"));
        Assert.Equal("Intro alpha", viewModel.EditorPhaseSummary);
        Assert.NotSame(combat, viewModel.SelectedPhase);
    }

    [Fact]
    public async Task TypingThenChangingEncounter_DoesNotLeakIntoPhasesWithTheSameId()
    {
        using var fixture = await BossFixture.CreateAsync();
        var viewModel = fixture.CreateViewModel();
        viewModel.IsEditing = true;

        viewModel.EditorPhasePlayerGoal = "Un obiettivo scritto a mano";
        viewModel.SelectedEncounter = viewModel.Encounters.Single(encounter => encounter.Id == "beta");

        Assert.Equal(
            "Un obiettivo scritto a mano",
            Text(fixture.Session, "/encounters/alpha/phases/combat/playerGoal"));
        Assert.Null(fixture.Session.GetValue("/encounters/beta/phases/combat/playerGoal"));
        Assert.Equal("beta", viewModel.SelectedEncounter!.Id);
        Assert.Equal(string.Empty, viewModel.EditorPhasePlayerGoal);
    }

    [Fact]
    public async Task EmptyFieldsThatNeverExisted_AreNotWrittenAsEmptyProperties()
    {
        using var fixture = await BossFixture.CreateAsync();
        var viewModel = fixture.CreateViewModel();
        viewModel.SelectedEncounter = viewModel.Encounters.Single(encounter => encounter.Id == "beta");
        viewModel.IsEditing = true;

        viewModel.EditorPhaseDesignerIntent = "Perché sì";
        Assert.True(viewModel.CommitPendingEdits());

        Assert.Equal(
            "Perché sì",
            Text(fixture.Session, "/encounters/beta/phases/combat/designerIntent"));
        Assert.Null(fixture.Session.GetValue("/encounters/beta/phases/combat/playerGoal"));
    }

    [Fact]
    public async Task ViewState_SurvivesTheReloadAfterSaving()
    {
        using var fixture = await BossFixture.CreateAsync();
        var original = fixture.CreateViewModel();
        original.SelectedEncounter = original.Encounters.Single(encounter => encounter.Id == "beta");
        original.SelectedPhase = original.Phases.Single(phase => phase.Id == "combat");
        original.ShowAdvancedModule(FusionBossAdvancedModule.StepData);
        var state = original.CaptureViewState();

        var reloaded = fixture.CreateViewModel();
        reloaded.RestoreViewState(state);

        Assert.Equal("beta", reloaded.SelectedEncounter!.Id);
        Assert.Equal("combat", reloaded.SelectedPhase!.Id);
        Assert.Equal(FusionBossSection.Advanced, reloaded.ActiveSection);
        Assert.Equal(FusionBossAdvancedModule.StepData, reloaded.ActiveAdvancedModule);
    }

    [Fact]
    public async Task Transitions_AreReadableAndLinkedToTheirTargetPhase()
    {
        using var fixture = await BossFixture.CreateAsync();
        var viewModel = fixture.CreateViewModel();

        var combat = viewModel.SelectedPhase!;
        var transition = Assert.Single(combat.TransitionItems);

        Assert.Equal("Vittoria", transition.TargetName);
        Assert.Equal("Quando il boss viene sconfitto", transition.ConditionText);
        Assert.Equal(FusionBossPhaseKind.Victory, transition.Target!.Kind);
        Assert.Equal(FusionBossTone.Success, transition.Tone);
    }

    [Fact]
    public async Task Sequences_WithoutNameOrAttack_AreHiddenUntilRequested()
    {
        using var fixture = await BossFixture.CreateAsync();
        var viewModel = fixture.CreateViewModel();

        Assert.Equal(1, viewModel.SupportSequenceCount);
        Assert.DoesNotContain(viewModel.VisibleSequences, sequence => sequence.IsSupport);

        viewModel.ShowSupportSequences = true;

        Assert.Contains(viewModel.VisibleSequences, sequence => sequence.Id == "flow");
    }

    [Fact]
    public async Task ItemsWithoutAnAuthoredName_AreFlaggedSoTheAuthorCanNameThem()
    {
        using var fixture = await BossFixture.CreateAsync();
        var viewModel = fixture.CreateViewModel();

        var victory = viewModel.Phases.Single(phase => phase.Id == "victory");
        var flow = viewModel.Sequences.Single(sequence => sequence.Id == "flow");
        var cycle = viewModel.Sequences.Single(sequence => sequence.Id == "cycle");

        // «victory» ha già una traduzione fissa («Vittoria»): non serve alcun invito.
        Assert.False(victory.NeedsName);
        Assert.Equal("Vittoria", victory.DisplayName);
        Assert.True(flow.NeedsName);
        Assert.Contains("flow", flow.NameHint);
        Assert.Equal("Flow", flow.DisplayName);
        Assert.False(cycle.NeedsName);
        Assert.Equal(string.Empty, cycle.NameHint);
    }

    private static string? Text(FusionBossEditSession session, string pointer) =>
        session.GetValue(pointer)?.GetValue<string>();

    private sealed class BossFixture : IDisposable
    {
        private readonly string _root;
        private readonly FusionBossWorkspaceDocument _document;

        private BossFixture(string root, FusionBossWorkspaceDocument document)
        {
            _root = root;
            _document = document;
            Session = new FusionBossEditSession(document);
        }

        public FusionBossEditSession Session { get; }

        public static async Task<BossFixture> CreateAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "ziap-studio-vm-tests", Guid.NewGuid().ToString("N"));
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
                """{"schemaVersion":1,"databaseVersion":"1.0.0","enemies":{"e":{}},"bosses":{"b":{"enemy":"e"}}}""");
            File.WriteAllText(
                Path.Combine(root, "data", "FusionEncounters.json"),
                """
                {
                  "schemaVersion":1,
                  "databaseVersion":"1.0.0",
                  "encounters":{
                    "alpha":{
                      "displayName":"Alpha",
                      "boss":"b",
                      "initialPhase":"intro",
                      "phases":{
                        "intro":{
                          "displayName":"Ingresso",
                          "summary":"Intro alpha",
                          "transitions":[{"when":["signal","go"],"to":"combat"}]
                        },
                        "combat":{
                          "displayName":"Duello",
                          "summary":"Combat alpha",
                          "playerGoal":"Schivare",
                          "sequences":[
                            {"id":"cycle","displayName":"Ciclo","summary":"Sequenza ciclo","steps":[["wait",60]]},
                            {"id":"flow","steps":[{"repeatSequence":"cycle","maxIterations":3}]}
                          ],
                          "transitions":[{"when":["bossDefeated"],"to":"victory"}]
                        },
                        "victory":{}
                      }
                    },
                    "beta":{
                      "displayName":"Beta",
                      "boss":"b",
                      "initialPhase":"intro",
                      "phases":{
                        "intro":{
                          "displayName":"Altro ingresso",
                          "summary":"Intro beta",
                          "transitions":[{"to":"combat"}]
                        },
                        "combat":{
                          "displayName":"Altro duello",
                          "summary":"Combat beta",
                          "sequences":[{"id":"cycle","displayName":"Altro ciclo","steps":[["wait",30]]}]
                        }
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
            return new BossFixture(root, document);
        }

        public FusionBossDocumentViewModel CreateViewModel() => new(_document, Session);

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
    }
}
