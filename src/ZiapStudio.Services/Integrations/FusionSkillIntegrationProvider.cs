using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Integrations;

public sealed class FusionSkillIntegrationProvider : IProjectIntegrationProvider
{
    public const string ResourceUri = "fusionskills://workspace/";

    private readonly FileSystemService _fileSystem;

    public FusionSkillIntegrationProvider(FileSystemService fileSystem)
    {
        _fileSystem = fileSystem;
    }

    public string Id => "fusion-skills";

    public Task<bool> IsAvailableAsync(
        ZiapProject project,
        CancellationToken cancellationToken = default) => Task.FromResult(
            _fileSystem.FileExists(Path.Combine(project.Path, "data", "Skills.json")));

    public async Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(
        ZiapProject project,
        CancellationToken cancellationToken = default)
    {
        if (!await IsAvailableAsync(project, cancellationToken))
        {
            return [];
        }

        return
        [
            new DocumentDescriptor
            {
                Id = new DocumentId($"{project.Id}:integration:fusion-skills"),
                DisplayName = "Arsenale abilità",
                Kind = DocumentKind.ProjectIntegration,
                ResourceId = new Uri(ResourceUri),
                SourcePath = Path.Combine(project.Path, "data", "Skills.json"),
            },
        ];
    }
}
