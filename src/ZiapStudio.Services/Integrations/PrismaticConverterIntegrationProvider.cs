using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Integrations;

public sealed class PrismaticConverterIntegrationProvider(FileSystemService fileSystem) : IProjectIntegrationProvider
{
    public const string ResourceUri = "prismatic://catalog/";
    public string Id => "prismatic-converter";
    public Task<bool> IsAvailableAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        Task.FromResult(fileSystem.FileExists(Path.Combine(project.Path, "data", "FHD_PrismaticConverter.json")));
    public Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DocumentDescriptor>>([
            new() { Id = new DocumentId($"{project.Id}:prismatic"), DisplayName = "Convertitore Prismatico", Kind = DocumentKind.ProjectIntegration,
                ResourceId = new Uri(ResourceUri), SourcePath = Path.Combine(project.Path, "data", "FHD_PrismaticConverter.json") }
        ]);
}
