using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Providers;

/// <summary>
/// Riordina l'albero di un progetto RPG Maker per lavoro invece che per tipo di file: Strumenti, Mappe, Dati, File.
/// Cambia solo dove compaiono le voci: nodi, documenti e percorsi restano gli stessi.
/// </summary>
public static class ExplorerSections
{
    public const string Tools = "Strumenti", Maps = "Mappe", Data = "Dati", Files = "File";

    // Strumento (schema del documento, o risorsa intera) → gruppo, nell'ordine in cui compaiono.
    private static readonly (string Group, string[] Keys)[] ToolGroups =
    [
        ("Mondo", ["mapdrawing", "collisions", "traversal", "lighting", "maplinks", "fusionworld"]),
        ("Storia", ["fusionstory", "rpgmaker://database/common-events"]),
        ("Combattimento", ["fusionskills", "fusionboss", "fusionpuzzle"]),
        ("Oggetti", ["fhddrops", "prismatic", "appearance"]),
        ("Audio", ["fusionaudio"]),
    ];
    private const string OtherTools = "Altri strumenti";

    /// <summary>Un albero senza «Database» (progetto generico) torna com'è.</summary>
    public static IReadOnlyList<ProjectExplorerNode> Arrange(IReadOnlyList<ProjectExplorerNode> roots)
    {
        ProjectExplorerNode? Root(string name) => roots.FirstOrDefault(n => n.Name == name);
        if (Root("Database") is not { } database) return roots;
        var tools = new List<ProjectExplorerNode>();
        bool IsTool(ProjectExplorerNode n) => n.Kind == ProjectExplorerNodeKind.Integration ||
            n.Document?.ResourceId.AbsoluteUri == "rpgmaker://database/common-events";
        // Toglie gli strumenti da dove stavano e li raccoglie.
        ProjectExplorerNode[] Without(IEnumerable<ProjectExplorerNode> nodes)
        {
            var kept = new List<ProjectExplorerNode>();
            foreach (var node in nodes)
            {
                if (IsTool(node)) tools.Add(node);
                else kept.Add(node.Children.Count == 0 ? node : node with { Children = Without(node.Children) });
            }
            return kept.ToArray();
        }

        var data = Without(database.Children);
        var world = Without(Root("World")?.Children ?? []);
        var system = Without(Root("System")?.Children ?? []);
        var maps = world.FirstOrDefault(n => n.Name == "Mappe")?.Children ?? [];
        // Ciò che in futuro finisse in «World» senza essere una mappa o uno strumento non deve sparire.
        var strays = world.Where(n => n.Name != "Mappe");

        static string[] KeysOf(ProjectExplorerNode n) => n.Document is { } d ? [d.ResourceId.AbsoluteUri, d.ResourceId.Scheme] : [];
        var placed = new HashSet<ProjectExplorerNode>(ReferenceEqualityComparer.Instance);
        var groups = new List<ProjectExplorerNode>();
        foreach (var (group, keys) in ToolGroups)
        {
            var members = keys.SelectMany(key => tools.Where(t => KeysOf(t).Contains(key, StringComparer.OrdinalIgnoreCase))).ToArray();
            foreach (var member in members) placed.Add(member);
            if (members.Length > 0) groups.Add(Group(group, members, expanded: true));
        }
        var others = tools.Where(t => !placed.Contains(t)).ToArray();
        if (others.Length > 0) groups.Add(Group(OtherTools, others, expanded: true));

        // I dati del progetto divisi per famiglia; le tabelle di RPG Maker restano in cima.
        var custom = data.FirstOrDefault(n => n.Name == "Dati personalizzati");
        var tables = data.Where(n => !ReferenceEquals(n, custom)).ToList();
        if (custom is not null)
        {
            string Family(ProjectExplorerNode n) => new[] { "FHD", "Fusion", "PKD" }
                .FirstOrDefault(p => n.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) ?? "Altri dati";
            foreach (var family in new[] { "FHD", "Fusion", "PKD", "Altri dati" })
            {
                var members = custom.Children.Where(n => Family(n) == family).ToArray();
                if (members.Length > 0) tables.Add(Group(family, members, expanded: false));
            }
        }

        var files = system.ToList();
        if (Root("Assets") is { } assets) files.Add(assets);
        if (Root("Files") is { } all) files.Add(all with { Name = "Tutti i file" });

        return
        [
            Group(Tools, groups.Concat(strays).ToArray(), expanded: false),
            Group(Maps, maps, expanded: false),
            Group(Data, tables, expanded: false),
            Group(Files, files, expanded: false),
        ];
    }

    private static ProjectExplorerNode Group(string name, IReadOnlyList<ProjectExplorerNode> children, bool expanded) => new()
    {
        Name = name,
        Kind = ProjectExplorerNodeKind.Category,
        IsExpanded = expanded,
        Children = children,
    };
}
