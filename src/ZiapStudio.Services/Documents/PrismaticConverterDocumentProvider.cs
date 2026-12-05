using System.Text.Json;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Fusion.Prismatic;

namespace ZiapStudio.Services.Documents;

public sealed class PrismaticConverterDocumentProvider(PrismaticConverterService service) : IDocumentProvider
{
    public bool CanOpen(DocumentDescriptor descriptor) => descriptor.ResourceId.Scheme == "prismatic" && descriptor.ResourceId.Host == "catalog";
    public async Task<StudioDocument> OpenAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken cancellationToken = default)
    {
        try { return await service.LoadAsync(project, descriptor, cancellationToken); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { throw new DocumentLoadException("Impossibile leggere FHD_PrismaticConverter.json.", e); }
    }
}
