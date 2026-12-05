using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Integrations;

public sealed class LightingIntegrationProvider(RpgMakerPluginRegistryService registry) : IProjectIntegrationProvider
{
    public string Id => "community-lighting";
    public Task<bool> IsAvailableAsync(ZiapProject project, CancellationToken cancellationToken = default) => registry.IsActiveAsync(project, "Community_Lighting_MZ", cancellationToken);
    public async Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        await IsAvailableAsync(project, cancellationToken) ? [new DocumentDescriptor
        {
            Id = new DocumentId($"{project.Id}:lighting"), DisplayName = "Illuminazione", Kind = DocumentKind.ProjectIntegration,
            ResourceId = new Uri("lighting://workspace/"), SourcePath = Path.Combine(project.Path, "data")
        }] : [];
}
