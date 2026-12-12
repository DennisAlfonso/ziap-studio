using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.Services.Documents;

public sealed class MapDrawingDocumentProvider(MapDrawingWorkspaceService service) : IDocumentProvider
{
    public bool CanOpen(DocumentDescriptor descriptor)=>descriptor.Kind==DocumentKind.ProjectIntegration&&descriptor.ResourceId.Scheme=="mapdrawing";
    public async Task<StudioDocument> OpenAsync(ZiapProject project,DocumentDescriptor descriptor,CancellationToken cancellationToken=default)
    {
        try{return await service.LoadAsync(project,descriptor,cancellationToken);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {throw new DocumentLoadException("Impossibile aprire Disegno mappe: "+e.Message,e);}
    }
}
