using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Providers;

namespace ZiapStudio.Services.Tests;

public sealed class ExplorerSectionsTests
{
    private static IEnumerable<ProjectExplorerNode> All(IEnumerable<ProjectExplorerNode> nodes) =>
        nodes.SelectMany(n => All(n.Children).Prepend(n));

    [Fact]
    public async Task Arrange_SeparatesToolsMapsDataAndFiles()
    {
        using var w = new TestWorkspace();
        foreach (var name in new[] { "Actors", "CommonEvents", "FHD_Kofu", "FusionArenas", "PKD_Chest", "Altro" })
            w.WriteFile($"data/{name}.json", "[]");
        w.WriteFile("data/Map001.json", "{}");
        w.WriteFile("data/MapInfos.json", """[null, { "id": 1, "name": "Prologo", "order": 1 }]""");
        w.WriteFile("js/plugins/FusionCore.js");
        w.WriteFile("package.json", "{}");
        var project = new ZiapProject { Id = "p", Name = "P", Path = w.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz };
        var raw = await new ProjectProviderService(new FileSystemService()).BuildExplorerAsync(project);

        var sections = ExplorerSections.Arrange(raw);

        Assert.Equal(["Strumenti", "Mappe", "Dati", "File"], sections.Select(n => n.Name));
        // Nessun documento apribile si perde né si sdoppia.
        static string[] Documents(IEnumerable<ProjectExplorerNode> roots) =>
            All(roots).Where(n => n.Document is not null).Select(n => n.Document!.ResourceId.AbsoluteUri).OrderBy(u => u, StringComparer.Ordinal).ToArray();
        Assert.Equal(Documents(raw), Documents(sections));
        var tools = All(sections[0].Children).ToArray();
        Assert.Contains(tools, n => n.Document?.ResourceId.Scheme == "maplinks");
        Assert.Contains(tools, n => n.Document?.ResourceId.AbsoluteUri == "rpgmaker://database/common-events");
        Assert.All(sections[0].Children, group => Assert.True(group.IsExpanded));
        Assert.All(sections[1].Children, n => Assert.Equal(ProjectExplorerNodeKind.Map, n.Kind));
        Assert.Equal(["Attori", "FHD", "Fusion", "PKD", "Altri dati"], sections[2].Children.Select(n => n.Name));
        Assert.Equal(["Plugin", "Configurazione", "Assets", "Tutti i file"], sections[3].Children.Select(n => n.Name));
    }

    [Fact]
    public async Task Plugins_IncludeEveryFileAndSubfolder()
    {
        using var w = new TestWorkspace();
        for (var i = 0; i < 130; i++) w.WriteFile($"js/plugins/P{i:000}.js");
        w.WriteFile("js/plugins/nostri/Mio.js");
        var project = new ZiapProject { Id = "p", Name = "P", Path = w.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz };
        var roots = await new ProjectProviderService(new FileSystemService()).BuildExplorerAsync(project);
        var plugins = All(roots).Single(n => n.Name == "Plugin").Children;
        Assert.Equal("nostri", plugins[0].Name);
        Assert.Equal("Mio", Assert.Single(plugins[0].Children).Name);
        Assert.Equal(131, plugins.Count);
    }

    [Fact]
    public void Search_IgnoresAccentsAndHidesDuplicateFiles()
    {
        ProjectExplorerNode Leaf(string name, string path, Core.Documents.DocumentDescriptor? document = null) =>
            new() { Name = name, Path = path, Document = document };
        var table = new Core.Documents.DocumentDescriptor { Id = new("t"), DisplayName = "Abilità", ResourceId = new Uri("rpgmaker://database/skills") };
        IReadOnlyList<ProjectExplorerNode> roots =
        [
            new() { Name = "Dati", Children = [Leaf("Abilità", "data/Skills.json", table)] },
            new() { Name = "File", Children = [new() { Name = "data", Children = [Leaf("Skills.json", "data/Skills.json")] }, Leaf("Mio", "js/nostri/Mio.js")] },
        ];
        string[] Names(string query) => ExplorerSearch.Find(roots, query, n => n.Name, n => n.Children, n => n.Path, n => n.Document?.ResourceId)
            .Select(h => h.Item.Name).ToArray();
        Assert.Equal(["Abilità"], Names("ABILITA"));
        Assert.Empty(Names("skills"));
        Assert.Equal(["Mio"], Names("file mio"));
        Assert.Empty(Names("file"));
    }

    [Fact]
    public void Arrange_KeepsUnknownToolsAndGenericTrees()
    {
        IReadOnlyList<ProjectExplorerNode> generic = [new() { Name = "Files", Kind = ProjectExplorerNodeKind.Category }];
        Assert.Same(generic, ExplorerSections.Arrange(generic));
        var unknown = new ProjectExplorerNode { Name = "Nuovo", Kind = ProjectExplorerNodeKind.Integration };
        var sections = ExplorerSections.Arrange([new() { Name = "Database", Children = [unknown] }]);
        Assert.Same(unknown, Assert.Single(Assert.Single(sections[0].Children, n => n.Name == "Altri strumenti").Children));
    }
}
