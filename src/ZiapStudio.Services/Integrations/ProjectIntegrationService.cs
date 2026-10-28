using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Integrations;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Integrations;

public sealed class ProjectIntegrationService
{
    private readonly IReadOnlyList<IProjectIntegrationProvider> _providers;

    public ProjectIntegrationService(IEnumerable<IProjectIntegrationProvider> providers)
    {
        _providers = providers.ToArray();
    }

    public async Task<IReadOnlyList<DocumentDescriptor>> GetDocumentsAsync(
        ZiapProject project,
        CancellationToken cancellationToken = default)
    {
        var documents = new List<DocumentDescriptor>();
        foreach (var provider in _providers)
        {
            if (await provider.IsAvailableAsync(project, cancellationToken))
            {
                documents.AddRange(await provider.GetDocumentsAsync(project, cancellationToken));
            }
        }

        return documents
            .DistinctBy(document => document.Id)
            .OrderBy(document => document.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<IReadOnlyList<ProjectExplorerNode>> AddExplorerNodesAsync(
        ZiapProject project,
        IReadOnlyList<ProjectExplorerNode> roots,
        CancellationToken cancellationToken = default)
    {
        var documents = await GetDocumentsAsync(project, cancellationToken);
        if (documents.Count == 0)
        {
            return roots;
        }

        var result = roots.ToList();
        var storyDocuments = documents.Where(document =>
            document.ResourceId.Scheme.Equals("fusionstory", StringComparison.OrdinalIgnoreCase) &&
            document.ResourceId.Host.Equals("workspace", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (storyDocuments.Length > 0)
        {
            var worldIndex = result.FindIndex(node =>
                node.Name.Equals("World", StringComparison.OrdinalIgnoreCase));
            if (worldIndex >= 0)
            {
                var world = result[worldIndex];
                var storyNodes = storyDocuments.Select(document => new ProjectExplorerNode
                {
                    Name = document.DisplayName,
                    Kind = ProjectExplorerNodeKind.Integration,
                    Path = document.SourcePath ?? project.Path,
                    Document = document,
                });
                result[worldIndex] = world with
                {
                    Children = storyNodes.Concat(world.Children).ToArray(),
                };
            }
        }
        var skillDocuments = documents.Where(document =>
            document.ResourceId.Scheme.Equals("fusionskills", StringComparison.OrdinalIgnoreCase) &&
            document.ResourceId.Host.Equals("workspace", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (skillDocuments.Length > 0)
        {
            var databaseIndex = result.FindIndex(node =>
                node.Name.Equals("Database", StringComparison.OrdinalIgnoreCase));
            if (databaseIndex >= 0)
            {
                var database = result[databaseIndex];
                var children = database.Children.ToList();
                // Subito dopo la tabella RPG Maker "Abilità", di cui è la vista semantica.
                var skillsIndex = children.FindIndex(node =>
                    node.Document?.ResourceId.AbsoluteUri == "rpgmaker://database/skills");
                children.InsertRange(
                    skillsIndex >= 0 ? skillsIndex + 1 : children.Count,
                    skillDocuments.Select(document => new ProjectExplorerNode
                    {
                        Name = document.DisplayName,
                        Kind = ProjectExplorerNodeKind.Integration,
                        Path = document.SourcePath ?? project.Path,
                        Document = document,
                    }));
                result[databaseIndex] = database with { Children = children };
            }
        }
        var pluginDocuments = documents.Except(storyDocuments).Except(skillDocuments).ToArray();
        if (pluginDocuments.Length == 0)
        {
            return result;
        }
        var systemIndex = result.FindIndex(node =>
            node.Name.Equals("System", StringComparison.OrdinalIgnoreCase));
        if (systemIndex < 0)
        {
            return result;
        }

        var system = result[systemIndex];
        var systemChildren = system.Children.ToList();
        var pluginIndex = systemChildren.FindIndex(node =>
            node.Name.Equals("Plugin", StringComparison.OrdinalIgnoreCase));
        var integrationNodes = pluginDocuments.Select(document => new ProjectExplorerNode
        {
            Name = document.DisplayName,
            Kind = ProjectExplorerNodeKind.Integration,
            Path = document.SourcePath ?? project.Path,
            Document = document,
        }).ToArray();

        if (pluginIndex < 0)
        {
            systemChildren.Insert(0, new ProjectExplorerNode
            {
                Name = "Plugin",
                Kind = ProjectExplorerNodeKind.Category,
                Path = Path.Combine(project.Path, "js", "plugins"),
                Children = integrationNodes,
            });
        }
        else
        {
            var pluginNode = systemChildren[pluginIndex];
            systemChildren[pluginIndex] = pluginNode with
            {
                Children = pluginNode.Children.Concat(integrationNodes).ToArray(),
            };
        }

        result[systemIndex] = system with { Children = systemChildren };
        return result;
    }
}
