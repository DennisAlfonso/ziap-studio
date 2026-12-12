using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Integrations;

public sealed class MapDrawingIntegrationProvider(FileSystemService files) : IProjectIntegrationProvider
{
    public string Id => "map-drawing";
    public Task<bool> IsAvailableAsync(ZiapProject project, CancellationToken cancellationToken=default) => Task.FromResult(
        files.FileExists(Path.Combine(project.Path,"js/rmmz_core.js"))&&files.FileExists(Path.Combine(project.Path,"data/Tilesets.json")));
    public async Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(ZiapProject project,CancellationToken cancellationToken=default) =>
        await IsAvailableAsync(project,cancellationToken)?[new(){Id=new DocumentId(project.Id+":map-drawing"),DisplayName="Disegno",Kind=DocumentKind.ProjectIntegration,
            ResourceId=new Uri("mapdrawing://workspace/"),SourcePath=Path.Combine(project.Path,"data")}]:[];
}
