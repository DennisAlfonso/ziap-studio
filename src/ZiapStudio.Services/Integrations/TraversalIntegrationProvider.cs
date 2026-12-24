using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Integrations;

public sealed class TraversalIntegrationProvider(FileSystemService files) : IProjectIntegrationProvider
{
    public string Id => "fusion-traversal";
    public Task<bool> IsAvailableAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        Task.FromResult(files.FileExists(Path.Combine(project.Path, "js/plugins/zenkaiDevPlugins/ZDP_FusionTraversal.js")));
    public async Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        await IsAvailableAsync(project, cancellationToken) ? [new() { Id = new(project.Id + ":traversal"), DisplayName = "Quote", Kind = DocumentKind.ProjectIntegration,
            ResourceId = new("traversal://workspace/"), SourcePath = Path.Combine(project.Path, "data") }] : [];
}
