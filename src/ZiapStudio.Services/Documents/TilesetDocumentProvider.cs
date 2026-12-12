using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Tilesets;

namespace ZiapStudio.Services.Documents;

public sealed class TilesetDocumentProvider(TilesetWorkspaceService service) : IDocumentProvider
{
    public bool CanOpen(DocumentDescriptor descriptor) => descriptor.Kind==DocumentKind.RpgMakerDatabase && descriptor.ResourceId.Scheme=="rpgmaker" && descriptor.ResourceId.Host=="database" && descriptor.ResourceId.AbsolutePath=="/tilesets";
    public async Task<StudioDocument> OpenAsync(ZiapProject project,DocumentDescriptor descriptor,CancellationToken cancellationToken=default)=>await service.OpenAsync(project,descriptor);
}
