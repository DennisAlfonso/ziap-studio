using ZiapStudio.Core.Models;
using ZiapStudio.Core.Documents;

namespace ZiapStudio.ViewModels;

public sealed class ProjectExplorerItemViewModel
{
    private ProjectExplorerItemViewModel(ProjectExplorerNode node, bool isRoot)
    {
        Name = node.Name;
        Path = node.Path;
        Document = node.Document;
        IconGlyph = GetIconGlyph(node.Kind);
        IconName = node.Name switch { "Disegno" => "brush-outline", "Collisioni" => "scan-outline", "Quote" => "layers-outline", "Illuminazione" => "bulb-outline", _ => node.Kind switch {
            ProjectExplorerNodeKind.Category or ProjectExplorerNodeKind.Directory => "folder-outline",
            ProjectExplorerNodeKind.Database => "server-outline", ProjectExplorerNodeKind.Map => "map-outline",
            ProjectExplorerNodeKind.Plugin => "extension-puzzle-outline", ProjectExplorerNodeKind.Integration => "layers-outline",
            ProjectExplorerNodeKind.Asset => "image-outline", ProjectExplorerNodeKind.Information => "information-circle-outline",
            _ => "document-outline" } };
        IsExpanded = node.IsExpanded || (isRoot && node.Kind != ProjectExplorerNodeKind.File);
        Children = node.Children
            .Select(child => new ProjectExplorerItemViewModel(child, isRoot: false))
            .ToArray();
    }

    public string Name { get; }

    public string? Path { get; }

    public DocumentDescriptor? Document { get; }

    public string IconGlyph { get; }
    public string IconName { get; }

    public bool IsExpanded { get; }

    public IReadOnlyList<ProjectExplorerItemViewModel> Children { get; }

    public static ProjectExplorerItemViewModel FromRoot(ProjectExplorerNode node) =>
        new(node, isRoot: true);

    private static string GetIconGlyph(ProjectExplorerNodeKind kind) => kind switch
    {
        ProjectExplorerNodeKind.Category => "\uE8B7",
        ProjectExplorerNodeKind.Database => "\uE8F1",
        ProjectExplorerNodeKind.Map => "\uE707",
        ProjectExplorerNodeKind.Plugin => "\uE74C",
        ProjectExplorerNodeKind.Integration => "\uE995",
        ProjectExplorerNodeKind.Asset => "\uEB9F",
        ProjectExplorerNodeKind.Directory => "\uE8B7",
        ProjectExplorerNodeKind.Information => "\uE946",
        _ => "\uE8A5",
    };
}
