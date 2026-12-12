using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Integrations;

public sealed class CollisionIntegrationProvider(FileSystemService files) : IProjectIntegrationProvider
{
    public string Id => "map-collisions";
    public Task<bool> IsAvailableAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        Task.FromResult(files.FileExists(Path.Combine(project.Path, "js", "rmmz_objects.js")) &&
            files.FileExists(Path.Combine(project.Path, "data", "Tilesets.json")) &&
            files.FileExists(Path.Combine(project.Path, "data", "MapInfos.json")));
    public async Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        await IsAvailableAsync(project, cancellationToken) ? [new() {
            Id = new DocumentId($"{project.Id}:collisions"), DisplayName = "Collisioni", Kind = DocumentKind.ProjectIntegration,
            ResourceId = new Uri("collisions://workspace/"), SourcePath = Path.Combine(project.Path, "data") }] : [];
}
