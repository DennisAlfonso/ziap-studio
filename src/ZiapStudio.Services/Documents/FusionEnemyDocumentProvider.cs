using System.Text.Json;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Fusion.Enemies;

namespace ZiapStudio.Services.Documents;

/// <summary>
/// Apre <c>Database → Nemici</c> come workspace Nemici. Va registrato prima del provider
/// generico dei database RPG Maker, che altrimenti mostrerebbe la tabella in sola lettura.
/// </summary>
public sealed class FusionEnemyDocumentProvider : IDocumentProvider
{
    private readonly FusionEnemyWorkspaceService _workspaceService;

    public FusionEnemyDocumentProvider(FusionEnemyWorkspaceService workspaceService)
    {
        _workspaceService = workspaceService;
    }

    public bool CanOpen(DocumentDescriptor descriptor) =>
        descriptor.Kind == DocumentKind.RpgMakerDatabase &&
        descriptor.ResourceId.AbsoluteUri.TrimEnd('/').Equals(
            FusionEnemyWorkspaceService.ResourceUri,
            StringComparison.OrdinalIgnoreCase);

    public async Task<StudioDocument> OpenAsync(
        ZiapProject project,
        DocumentDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _workspaceService.LoadAsync(project, descriptor, cancellationToken);
        }
        catch (Exception exception) when (
            exception is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new DocumentLoadException("Impossibile leggere i nemici del progetto.", exception);
        }
    }
}
