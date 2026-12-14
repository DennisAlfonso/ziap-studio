using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Integrations;

public sealed class MapLinksIntegrationProvider(FileSystemService files) : IProjectIntegrationProvider
{
    public string Id => "map-links";
    public Task<bool> IsAvailableAsync(ZiapProject project, CancellationToken cancellationToken = default) => Task.FromResult(files.FileExists(Path.Combine(project.Path, "data/MapInfos.json")));
    public async Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        await IsAvailableAsync(project, cancellationToken) ? [new() { Id = new(project.Id + ":map-links"), DisplayName = "Collegamenti mappe", Kind = DocumentKind.ProjectIntegration,
            ResourceId = new("maplinks://workspace/"), SourcePath = Path.Combine(project.Path, "data") }] : [];
}
