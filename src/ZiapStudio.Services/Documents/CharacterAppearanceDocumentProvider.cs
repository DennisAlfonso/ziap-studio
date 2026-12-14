using System.Text.Json;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Fusion.Appearance;

namespace ZiapStudio.Services.Documents;

public sealed class CharacterAppearanceDocumentProvider(CharacterAppearanceService service) : IDocumentProvider
{
    public bool CanOpen(DocumentDescriptor descriptor) => descriptor.ResourceId.Scheme == "appearance" && descriptor.ResourceId.Host == "character";
    public async Task<StudioDocument> OpenAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken cancellationToken = default)
    {
        try { return await service.LoadAsync(project, descriptor, cancellationToken); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        { throw new DocumentLoadException("Impossibile leggere l'aspetto del personaggio: plugins.js o database non validi.", e); }
    }
}
