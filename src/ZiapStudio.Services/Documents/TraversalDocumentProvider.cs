using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Traversal;

namespace ZiapStudio.Services.Documents;

public sealed class TraversalDocumentProvider(TraversalWorkspaceService service) : IDocumentProvider
{
    public bool CanOpen(DocumentDescriptor descriptor) => descriptor.Kind == DocumentKind.ProjectIntegration && descriptor.ResourceId.Scheme == "traversal";
    public async Task<StudioDocument> OpenAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken cancellationToken = default) => await service.LoadAsync(project, descriptor, cancellationToken);
}
