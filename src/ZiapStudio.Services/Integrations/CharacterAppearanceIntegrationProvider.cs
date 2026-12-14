using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Fusion.Appearance;

namespace ZiapStudio.Services.Integrations;

public sealed class CharacterAppearanceIntegrationProvider(FileSystemService fileSystem) : IProjectIntegrationProvider
{
    public const string ResourceUri = "appearance://character/";
    public string Id => "character-appearance";
    public Task<bool> IsAvailableAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        Task.FromResult(new CharacterAppearanceService(fileSystem).IsAvailable(project));
    public async Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(ZiapProject project, CancellationToken cancellationToken = default) =>
        await IsAvailableAsync(project, cancellationToken)
            ? [new() { Id = new DocumentId($"{project.Id}:appearance"), DisplayName = "Aspetto personaggio", Kind = DocumentKind.ProjectIntegration,
                ResourceId = new Uri(ResourceUri), SourcePath = Path.Combine(project.Path, "js", "plugins.js") }]
            : [];
}
