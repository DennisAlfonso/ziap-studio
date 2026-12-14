using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Story;
using ZiapStudio.Core.Localization;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Story;
using ZiapStudio.Services.Integration.Remote;
using ZiapStudio.Services.Localization;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class FusionStoryDocumentViewModelTests
{
    [Fact]
    public void EmptyInitialMapStillProvidesAContextForTheGraphicalEditors()
    {
        using var fixture=new StoryEditorFixture();using var model=fixture.CreateViewModel(workspace:new(){Maps=[new(){Id=1,Name="Vuota",SourcePath="data/Map001.json",Width=10,Height=6}]});
        Assert.True(model.HasMapContext);Assert.Equal(5,ZiapStudio.Services.Maps.MapContextCoordinator.Number(model.MapContext.Current!,"centerX"));Assert.Equal(3,ZiapStudio.Services.Maps.MapContextCoordinator.Number(model.MapContext.Current!,"centerY"));
        model.MapContext.AvailableTools=["drawing","story"];Assert.True(model.CanOpenContextDrawing);Assert.False(model.CanOpenContextLighting);Assert.False(model.CanOpenContextCollisions);
    }
    [Fact]
    public void SharedBridgeContextSelectsNearbyEventWithoutMovingCameraOrDiscardingArea()
    {
        using var fixture=new StoryEditorFixture();
        var workspace=new StoryWorkspace { Maps=[new() { Id=1,Name="Ponte",SourcePath="data/Map001.json",Width=60,Height=30,Events=[
            new() { Id=1,Name="Ponte",X=12,Y=9,Pages=[new() { Number=1,Trigger=0 },new() { Number=2,Trigger=0 }] },
            new() { Id=2,Name="Lontano",X=50,Y=20,Pages=[new() { Number=1,Trigger=0 }] }] }] };
        using var model=fixture.CreateViewModel(workspace:workspace);
        var context=System.Text.Json.Nodes.JsonNode.Parse("""{"schema":"ziap.map-context/v1","mapId":1,"centerX":14.25,"centerY":10.75,"zoom":1.6,"focusX":13.5,"focusY":9.5,"selection":{"area":{"x":12,"y":8,"width":3,"height":3}},"scenario":{"switches":{"1":false},"variables":{"2":0}}}""")!.AsObject();
        model.MapContext.Receive(context);Assert.Equal(1,model.Navigator.SelectedEvent!.Event.Id);Assert.Single(model.MapContextEvents);
        Assert.Equal(14.25,ZiapStudio.Services.Maps.MapContextCoordinator.Number(model.MapContext.Current!,"centerX"));Assert.Equal(1.6,ZiapStudio.Services.Maps.MapContextCoordinator.Number(model.MapContext.Current!,"zoom"));
        model.Navigator.SelectPage(model.Navigator.SelectedEvent.Pages[1]);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(context["selection"]!["area"],model.MapContext.Current!["selection"]!["area"]));Assert.False(model.MapContext.Current["scenario"]!["switches"]!["1"]!.GetValue<bool>());
        context["selection"]!["area"]!["x"]=30;context["selection"]!["area"]!["y"]=15;context["focusX"]=30.5;context["focusY"]=15.5;
        model.MapContext.Receive(context);Assert.Empty(model.MapContextEvents);Assert.Null(model.Navigator.SelectedEvent);Assert.Empty(model.Blocks);Assert.Contains("nessun evento",model.MapContextSummary);
    }
    [Fact]
    public async Task MapLinkDeepLinkReloadsNativeEventsAndSelectsTheCorrectCommand()
    {
        using var fixture = new StoryEditorFixture(); var reloads = 0;
        var transfer = new StoryBlock { Kind = StoryBlockKind.Transfer, Title = "Passaggio", DisplayText = "Mappa 1", CommandStartIndex = 7, CommandEndIndex = 7 };
        var common = transfer with { CommandStartIndex = 3, CommandEndIndex = 3 };
        using var model = fixture.CreateViewModel(() => { reloads++; return new() { Workspace = new() {
            Maps = [new() { Id = 2, Name = "New event", SourcePath = "data/Map002.json", Events = [new() { Id = 42, Name = "Ritorno", Pages = [new() { Number = 1, Trigger = 0, Blocks = [transfer] }] }] }],
            CommonEvents = [new() { Id = 5, Name = "Trasferimento", Blocks = [common] }] } }; });
        await model.NavigateToAsync(new("fusionstory://workspace/map/2/event/42/page/1/command/7"));
        Assert.Equal(1, reloads); Assert.Equal(42, model.Navigator.SelectedEvent!.Event.Id); Assert.Equal(7, model.SelectedBlock!.CommandStartIndex);
        await model.NavigateToAsync(new("fusionstory://workspace/common/5/command/3"));
        Assert.Equal(2, reloads); Assert.Equal(5, model.Navigator.SelectedCommonEvent!.CommonEvent.Id); Assert.Equal(3, model.SelectedBlock!.CommandStartIndex);
    }
    [Fact]
    public async Task Typing_PreservesFieldCollectionBlockIdentityAndEditorCommands()
    {
        using var fixture = new StoryEditorFixture();
        using var viewModel = fixture.CreateViewModel();
        var tab = DocumentTabViewModel.CreateFusionStory(viewModel.Document, viewModel);
        await viewModel.BeginEditingAsync();

        var fields = viewModel.LocalizationFields;
        var field = Assert.Single(fields);
        var blocks = viewModel.Blocks;
        var selectedBlock = Assert.IsType<StoryBlock>(viewModel.SelectedBlock);

        field.Value = "Edited";

        Assert.Same(fields, viewModel.LocalizationFields);
        Assert.Same(field, Assert.Single(viewModel.LocalizationFields));
        Assert.Same(blocks, viewModel.Blocks);
        Assert.Same(selectedBlock, viewModel.SelectedBlock);
        Assert.True(viewModel.CanSaveToStaging);
        Assert.True(viewModel.IsDirty);
        Assert.True(tab.IsDirty);
        Assert.True(viewModel.CanUndoLocalization);

        viewModel.UndoLocalization();
        Assert.Equal("First", Assert.Single(viewModel.LocalizationFields).Value);
        Assert.True(viewModel.CanRedoLocalization);

        viewModel.RedoLocalization();
        Assert.Equal("Edited", Assert.Single(viewModel.LocalizationFields).Value);

        await viewModel.SaveToStagingAsync();
        Assert.Equal("Canonical saved", Assert.Single(viewModel.LocalizationFields).Value);
        Assert.False(viewModel.CanSaveToStaging);
        Assert.False(viewModel.IsDirty);
        Assert.False(tab.IsDirty);

        viewModel.LocalizationFields[0].Value = "Temporary";
        viewModel.DiscardLocalization();
        Assert.Equal("Canonical saved", Assert.Single(viewModel.LocalizationFields).Value);
        Assert.False(viewModel.CanSaveToStaging);
    }

    [Fact]
    public async Task SelectionChange_RebuildsFieldsOnlyForTheNewEditorContext()
    {
        using var fixture = new StoryEditorFixture();
        using var viewModel = fixture.CreateViewModel();
        await viewModel.BeginEditingAsync();

        var fields = viewModel.LocalizationFields;
        var firstField = Assert.Single(fields);

        viewModel.SelectedBlock = viewModel.Blocks[1];

        Assert.Same(fields, viewModel.LocalizationFields);
        var secondField = Assert.Single(viewModel.LocalizationFields);
        Assert.NotSame(firstField, secondField);
        Assert.Equal("Second", secondField.Value);
    }

    private sealed class StoryEditorFixture : IDisposable
    {
        private const string Content = """[{"dialogue":[{"text":"First"},{"text":"Second"}]}]""";
        private readonly string _root = Path.Combine(Path.GetTempPath(), "ziap-story-vm-" + Guid.NewGuid().ToString("N"));
        private readonly LocalizationReferenceOrigin _firstOrigin = CreateOrigin(0, "First");
        private readonly LocalizationReferenceOrigin _secondOrigin = CreateOrigin(1, "Second");

        public StoryEditorFixture()
        {
            Directory.CreateDirectory(Path.Combine(_root, "locales", "it", "dialogue"));
            File.WriteAllText(Path.Combine(_root, "locales", "it", "dialogue", "mdv.json"), Content);
        }

        public FusionStoryDocumentViewModel CreateViewModel(Func<FusionStoryWorkspaceDocument>? reload = null, StoryWorkspace? workspace = null)
        {
            var fileSystem = new FileSystemService();
            var snapshots = new DocumentSnapshotService(fileSystem);
            var remote = new OwnedLockAuthoringClient(CreateSnapshot());
            var localization = new LocalizationService([new FusionLocalizationProvider(fileSystem)]);
            var atomicWriter = new AtomicJsonFileWriter(fileSystem);
            var mirrorWriter = new PublishedLocalizationFileWriter(fileSystem, atomicWriter);
            var authoring = new StoryLocalizationAuthoringService(
                remote,
                snapshots,
                new ExternalModificationDetector(fileSystem, snapshots),
                mirrorWriter,
                localization);
            var composition = new StoryCompositionService(
                remote,
                snapshots,
                mirrorWriter,
                localization,
                new StoryCompositionPlanner(snapshots),
                new StoryCommandListWriter(fileSystem, atomicWriter),
                new StoryCompositionRecoveryStore(fileSystem, Path.Combine(_root, "recovery.json")));
            return new FusionStoryDocumentViewModel(
                new FusionStoryWorkspaceDocument
                {
                    ProjectPath = _root,
                    Workspace = workspace ?? new StoryWorkspace
                    {
                        Maps =
                        [
                            new StoryMap
                            {
                                Id = 1,
                                Name = "Test map",
                                SourcePath = "data/Map001.json",
                                Events =
                                [
                                    new StoryEvent
                                    {
                                        Id = 1,
                                        Name = "Test event",
                                        Pages =
                                        [
                                            new StoryPage
                                            {
                                                Number = 1,
                                                Trigger = 0,
                                                Blocks = [CreateBlock(_firstOrigin, "First"), CreateBlock(_secondOrigin, "Second")],
                                            },
                                        ],
                                    },
                                ],
                            },
                        ],
                    },
                },
                new ZiapProject
                {
                    Id = "fusion-hexella-dive",
                    Name = "Fusion: Hexella Dive",
                    ProjectType = KnownProjectTypes.RpgMakerMz,
                    Path = _root,
                    IsZiapInitialized = true,
                },
                authoring,
                composition,
                () => Task.FromResult(reload?.Invoke() ?? new FusionStoryWorkspaceDocument()));
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        private static StoryBlock CreateBlock(LocalizationReferenceOrigin origin, string text) => new()
        {
            Kind = StoryBlockKind.Dialogue,
            Title = "Polka",
            DisplayText = text,
            LocalizationOrigins = [origin],
        };

        private static LocalizationReferenceOrigin CreateOrigin(int index, string value) => new()
        {
            Namespace = "mdv",
            Path = $"0.dialogue.{index}.text",
            Locale = "it",
            SourceFile = "dialogue/mdv.json",
            ResolvedValue = value,
            Segments =
            [
                LocalizationPathSegment.Index(0),
                LocalizationPathSegment.Property("dialogue"),
                LocalizationPathSegment.Index(index),
                LocalizationPathSegment.Property("text"),
            ],
        };

        private static LocalizationAuthoringSnapshot CreateSnapshot() => new()
        {
            ProjectId = "fusion-hexella-dive",
            Locale = "it",
            SourceFile = "dialogue/mdv.json",
            Content = Content,
            CurrentVersionId = "v1",
            CurrentChecksum = "checksum",
            Source = LocalizationAuthoringSource.Published,
            Lock = new LocalizationLockInfo { IsOwnedByCurrentUser = true, AcquiredAt = "2026-10-05T00:00:00.000Z" },
        };
    }

    private sealed class OwnedLockAuthoringClient(LocalizationAuthoringSnapshot snapshot) : IRemoteLocalizationAuthoringClient
    {
        public Task<LocalizationAuthoringSnapshot> GetAuthoringFileAsync(
            string projectId, string locale, string sourceFile, CancellationToken cancellationToken = default) =>
            Task.FromResult(snapshot);

        public Task<LocalizationLockInfo> ClaimLockAsync(
            string projectId, string locale, string sourceFile, CancellationToken cancellationToken = default) =>
            Task.FromResult(snapshot.Lock);

        public Task<LocalizationLockInfo> RenewLockAsync(
            string projectId, string locale, string sourceFile, string? acquiredAt,
            CancellationToken cancellationToken = default) => Task.FromResult(snapshot.Lock);

        public Task ReleaseLockAsync(
            string projectId, string locale, string sourceFile, string? acquiredAt,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<LocalizationAuthoringSnapshot> PatchStagingAsync(
            string projectId, string locale, string sourceFile, string? basedOnVersionId,
            string? expectedStagingChecksum, IReadOnlyList<LocalizationScalarPatch> changes,
            CancellationToken cancellationToken = default) => Task.FromResult(snapshot with
            {
                Content = """[{"dialogue":[{"text":"Canonical saved"},{"text":"Second"}]}]""",
                Source = LocalizationAuthoringSource.Staging,
                StagingChecksum = "staging",
            });

        public Task<LocalizationAppendResult> AppendStagingEntryAsync(
            LocalizationAppendRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
