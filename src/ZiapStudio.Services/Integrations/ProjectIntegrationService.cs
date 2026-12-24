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
        var lightingDocuments = documents.Where(document => document.ResourceId.Scheme is "lighting" or "collisions" or "mapdrawing" or "maplinks" or "traversal").OrderBy(d=>d.ResourceId.Scheme=="mapdrawing"?0:1).ToArray();
        if (lightingDocuments.Length > 0)
        {
            ProjectExplorerNode AddLighting(ProjectExplorerNode node) => node with
            {
                Children = node.Kind == ProjectExplorerNodeKind.Category && node.Name.Equals("Mappe", StringComparison.OrdinalIgnoreCase)
                    ? lightingDocuments.Select(document => new ProjectExplorerNode
                    {
                        Name = document.DisplayName, Kind = ProjectExplorerNodeKind.Integration,
                        Path = document.SourcePath ?? project.Path, Document = document
                    }).Concat(node.Children).ToArray()
                    : node.Children.Select(AddLighting).ToArray()
            };
            result = result.Select(AddLighting).ToList();
        }
        var prismaticDocuments = documents.Where(d => d.ResourceId.Scheme == "prismatic").ToArray();
        var prismaticDatabase = result.FindIndex(n => n.Name.Equals("Database", StringComparison.OrdinalIgnoreCase));
        if (prismaticDatabase >= 0 && prismaticDocuments.Length > 0)
        {
            var database = result[prismaticDatabase]; var children = database.Children.ToList();
            var index = children.FindIndex(n => n.Document?.ResourceId.AbsoluteUri == "rpgmaker://database/items");
            children.InsertRange(index < 0 ? children.Count : index + 1, prismaticDocuments.Select(d => new ProjectExplorerNode
            { Name = d.DisplayName, Kind = ProjectExplorerNodeKind.Integration, Path = d.SourcePath ?? project.Path, Document = d }));
            result[prismaticDatabase] = database with { Children = children };
        }
        var dropDocuments = documents.Where(d => d.ResourceId.Scheme == "fhddrops").ToArray();
        var dropDatabase = result.FindIndex(n => n.Name.Equals("Database", StringComparison.OrdinalIgnoreCase));
        if (dropDatabase >= 0 && dropDocuments.Length > 0)
        {
            var database = result[dropDatabase]; var children = database.Children.ToList();
            var index = children.FindIndex(n => n.Document?.ResourceId.AbsoluteUri == "rpgmaker://database/items");
            children.InsertRange(index < 0 ? children.Count : index + 1, dropDocuments.Select(d => new ProjectExplorerNode
            { Name = d.DisplayName, Kind = ProjectExplorerNodeKind.Integration, Path = d.SourcePath ?? project.Path, Document = d }));
            result[dropDatabase] = database with { Children = children };
        }
        var appearanceDocuments = documents.Where(d => d.ResourceId.Scheme == "appearance").ToArray();
        var appearanceDatabase = result.FindIndex(n => n.Name.Equals("Database", StringComparison.OrdinalIgnoreCase));
        if (appearanceDatabase >= 0 && appearanceDocuments.Length > 0)
        {
            var database = result[appearanceDatabase]; var children = database.Children.ToList();
            var index = children.FindIndex(n => n.Document?.ResourceId.AbsoluteUri == "rpgmaker://database/weapons");
            children.InsertRange(index < 0 ? children.Count : index + 1, appearanceDocuments.Select(d => new ProjectExplorerNode
            { Name = d.DisplayName, Kind = ProjectExplorerNodeKind.Integration, Path = d.SourcePath ?? project.Path, Document = d }));
            result[appearanceDatabase] = database with { Children = children };
        }
        var pluginDocuments = documents.Except(storyDocuments).Except(skillDocuments).Except(lightingDocuments).Except(prismaticDocuments).Except(dropDocuments).Except(appearanceDocuments).ToArray();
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
            // Gli strumenti Fusion vanno in cima: in fondo a un centinaio di plugin nessuno li trova.
            systemChildren[pluginIndex] = pluginNode with
            {
                Children = integrationNodes.Concat(pluginNode.Children).ToArray(),
            };
        }

        result[systemIndex] = system with { Children = systemChildren };
        return result;
    }
}
