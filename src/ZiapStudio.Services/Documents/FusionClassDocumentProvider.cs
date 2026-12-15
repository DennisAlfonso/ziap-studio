using System.Text.Json;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Fusion.Combat;

namespace ZiapStudio.Services.Documents;

/// <summary>
/// Apre <c>Database → Classi</c> come workspace Classi nei progetti Fusion. Va registrato prima del provider
/// generico, al quale lascia i progetti senza FHD_ClassData.
/// </summary>
public sealed class FusionClassDocumentProvider(CombatWorkspaceService workspaceService, IDocumentProvider fallback, CombatDocumentStore store) : IDocumentProvider
{
    public bool CanOpen(DocumentDescriptor descriptor) =>
        descriptor.Kind == DocumentKind.RpgMakerDatabase &&
        descriptor.ResourceId.AbsoluteUri.TrimEnd('/').Equals(CombatWorkspaceService.ResourceUri, StringComparison.OrdinalIgnoreCase);

    public async Task<StudioDocument> OpenAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken cancellationToken = default)
    {
        if (!workspaceService.IsFusionProject(project))
        {
            return await fallback.OpenAsync(project, descriptor, cancellationToken);
        }
        try
        {
            // Con lo store aperto su questo progetto la lettura vede anche le modifiche non salvate.
            var sameProject = store.ProjectRoot is { } root &&
                string.Equals(root, System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(project.Path)), StringComparison.OrdinalIgnoreCase);
            return sameProject
                ? await workspaceService.LoadAsync(project, descriptor, cancellationToken, (relative, token) => store.WorkingTextAsync(relative, token), store.BaselineStatuses)
                : await workspaceService.LoadAsync(project, descriptor, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new DocumentLoadException("Impossibile leggere le classi del progetto.", exception);
        }
    }
}
