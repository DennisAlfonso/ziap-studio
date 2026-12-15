using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Combat;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Combat;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class ClassWorkspaceRefreshTests
{
    [Fact]
    public async Task ReloadDuringPendingRefresh_LoadsTheLatestCoefficientSnapshot()
    {
        var files = new FileSystemService();
        var coordinator = new ProjectWriteCoordinator(files);
        var snapshots = new DocumentSnapshotService(files);
        var validation = new DocumentValidationService();
        var serializer = new JsonTextPatchSerializer(files);
        var store = new CombatDocumentStore(files, coordinator,
            new DocumentSaveService(validation, new ExternalModificationDetector(files, snapshots), new AtomicJsonFileWriter(files, coordinator), snapshots, serializer),
            validation, serializer, snapshots);
        FusionClassWorkspaceDocument Document(string message) => new()
        {
            Descriptor = new() { Id = new DocumentId("test:classes"), DisplayName = "Classi", Kind = DocumentKind.RpgMakerDatabase, ResourceId = new Uri("rpgmaker://database/classes") },
            ProjectPath = "test",
            Workspace = new CombatWorkspace { ContractStatus = "Loaded", ContractMessage = message },
        };
        var gate = new TaskCompletionSource<FusionClassWorkspaceDocument>();
        var calls = 0;
        Task<FusionClassWorkspaceDocument> Reload() => ++calls == 1 ? gate.Task : Task.FromResult(Document("latest: saved coefficients"));
        using var model = new ClassWorkspaceViewModel(Document("initial"), Reload, store);
        var pending = model.ReloadAsync();
        await model.ReloadAsync();
        gate.SetResult(Document("older snapshot"));
        await pending;
        Assert.Equal(2, calls);
        Assert.Equal("latest: saved coefficients", model.Workspace.ContractMessage);
    }
}
