using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Collisions;

namespace ZiapStudio.Services.Documents;

public sealed class CollisionDocumentProvider(CollisionWorkspaceService service) : IDocumentProvider
{
    public bool CanOpen(DocumentDescriptor descriptor) => descriptor.Kind == DocumentKind.ProjectIntegration &&
        descriptor.ResourceId.Scheme == "collisions" && descriptor.ResourceId.Host == "workspace";
    public async Task<StudioDocument> OpenAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken cancellationToken = default)
    {
        try { return await service.LoadAsync(project, descriptor, cancellationToken); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        { throw new DocumentLoadException("Impossibile aprire Collisioni: " + e.Message, e); }
    }
}
