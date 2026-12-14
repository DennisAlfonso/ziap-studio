using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Providers;

namespace ZiapStudio.Services.Tests;

public sealed class ProjectIntegrationOrderTests
{
    [Fact]
    public async Task MapLinksIsDiscoverableUnderMaps()
    {
        using var workspace = new TestWorkspace(); workspace.WriteFile("data/System.json", "{\"gameTitle\":\"Test\"}");
        workspace.WriteFile("data/MapInfos.json", "[null]"); workspace.WriteFile("js/plugins.js", "var $plugins=[];");
        var roots = await new ProjectProviderService(new FileSystemService()).BuildExplorerAsync(new ZiapProject { Id = "test", Name = "Test", Path = workspace.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz });
        IEnumerable<ProjectExplorerNode> Walk(IEnumerable<ProjectExplorerNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(Walk(n.Children)));
        var maps = Assert.Single(Walk(roots).Where(n => n.Name == "Mappe"));
        Assert.Contains(maps.Children, n => n.Document?.ResourceId.Scheme == "maplinks" && n.Name == "Collegamenti mappe");
    }
    [Fact]
    public async Task FusionTools_AppearBeforeTheLongListOfPluginFiles()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteFile("data/System.json", "{\"gameTitle\":\"Test\"}");
        workspace.WriteFile(
            "js/plugins.js",
            """
            var $plugins = [
              {"name":"AAA_FirstPlugin","status":true,"parameters":{}},
              {"name":"BBB_SecondPlugin","status":true,"parameters":{}},
              {"name":"zenkaiDevPlugins/ZDP_FusionCombat","status":true,"parameters":{}},
              {"name":"zenkaiDevPlugins/ZDP_FusionEncounter","status":true,"parameters":{}},
              {"name":"zenkaiDevPlugins/ZDP_FusionArena","status":true,"parameters":{}}
            ];
            """);
        workspace.WriteFile("js/plugins/AAA_FirstPlugin.js", "// plugin");
        workspace.WriteFile("js/plugins/BBB_SecondPlugin.js", "// plugin");
        var service = new ProjectProviderService(new FileSystemService());

        var roots = await service.BuildExplorerAsync(new ZiapProject
        {
            Id = "test",
            Name = "Test",
            ProjectType = KnownProjectTypes.RpgMakerMz,
            Path = workspace.RootPath,
            IsZiapInitialized = true,
        });

        var plugin = roots.Single(node => node.Name == "System")
            .Children.Single(node => node.Name == "Plugin");
        var bossIndex = plugin.Children.ToList().FindIndex(node => node.Name == "Fusion Boss Battle");
        Assert.True(bossIndex >= 0, "Fusion Boss Battle deve comparire sotto Plugin.");
        // Il test ha senso solo se esistono anche i file di plugin ordinari da superare.
        Assert.Contains(plugin.Children, node => node.Kind != ProjectExplorerNodeKind.Integration);
        // Prima delle voci integrate non c'è nessun file di plugin ordinario.
        Assert.All(
            plugin.Children.Take(bossIndex),
            node => Assert.Equal(ProjectExplorerNodeKind.Integration, node.Kind));
        Assert.Equal(
            ProjectExplorerNodeKind.Integration,
            plugin.Children[0].Kind);
    }
}
