using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Integrations;

public sealed class DropTablesIntegrationProvider(FileSystemService fs) : IProjectIntegrationProvider
{
    public const string ResourceUri = "fhddrops://catalog/";
    public string Id => "fhd-drop-tables";
    public Task<bool> IsAvailableAsync(ZiapProject project, CancellationToken cancellationToken = default) => Task.FromResult(fs.FileExists(Path.Combine(project.Path, "data", "FHD_DropTables.json")));
    public Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(ZiapProject project, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<DocumentDescriptor>>([
        new() { Id = new DocumentId(project.Id + ":drop-tables"), DisplayName = "Sintocasse e premi", Kind = DocumentKind.ProjectIntegration, ResourceId = new Uri(ResourceUri), SourcePath = Path.Combine(project.Path, "data", "FHD_DropTables.json") }
    ]);
}
