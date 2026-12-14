using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.Services.Documents;

public sealed class MapLinksDocumentProvider(MapLinksService service) : IDocumentProvider
{
    public bool CanOpen(DocumentDescriptor descriptor) => descriptor.Kind == DocumentKind.ProjectIntegration && descriptor.ResourceId.Scheme == "maplinks";
    public async Task<StudioDocument> OpenAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken cancellationToken = default) => await service.LoadAsync(project.Path, descriptor, cancellationToken);
}
