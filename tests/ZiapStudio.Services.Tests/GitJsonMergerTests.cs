using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

public sealed class GitJsonMergerTests
{
    private const string System = "data/System.json";
    private const string MapInfos = "data/MapInfos.json";

    private static string Sys(int versionId, int editMapId, string gameTitle = "Fusion", string extra = "") =>
        $"{{\"advanced\":{{\"screenWidth\":1920}},\"editMapId\":{editMapId},\"gameTitle\":\"{gameTitle}\"{extra},\"versionId\":{versionId}}}";

    private static string Maps(params string?[] entries) =>
        "[\nnull" + string.Concat(entries.Select(e => ",\n" + (e ?? "null"))) + "\n]";

    private static string Map(int id, string name, double scrollX = 0, bool expanded = false, int parent = 0) =>
        $"{{\"id\":{id},\"expanded\":{(expanded ? "true" : "false")},\"name\":\"{name}\",\"order\":{id},\"parentId\":{parent},\"scrollX\":{scrollX.ToString(global::System.Globalization.CultureInfo.InvariantCulture)},\"scrollY\":0}}";

    [Fact]
    public void System_BothSavedInEditor_OnlyNoiseDiffers_MergesWithoutConflict()
    {
        var merged = GitJsonMerger.TryMerge(System, Sys(1, 5), Sys(2, 7), Sys(3, 9));
        Assert.NotNull(merged);
        Assert.Contains("\"gameTitle\":\"Fusion\"", merged);
    }

    [Fact]
    public void System_RealChangeByOne_PlusNoiseByOther_KeepsRealChange()
    {
        var merged = GitJsonMerger.TryMerge(System, Sys(1, 5), Sys(2, 7, "Fusion Hexella"), Sys(3, 9));
        Assert.NotNull(merged);
        Assert.Contains("Fusion Hexella", merged);

        var reversed = GitJsonMerger.TryMerge(System, Sys(1, 5), Sys(3, 9), Sys(2, 7, "Fusion Hexella"));
        Assert.Contains("Fusion Hexella", reversed);
    }

    [Fact]
    public void System_DifferentRealChangesOnDifferentKeys_AreCombined()
    {
        var merged = GitJsonMerger.TryMerge(System,
            Sys(1, 5),
            Sys(2, 5, extra: ",\"a\":1"),
            Sys(3, 5, extra: ",\"b\":2"));
        Assert.NotNull(merged);
        Assert.Contains("\"a\":1", merged);
        Assert.Contains("\"b\":2", merged);
    }

    [Fact]
    public void System_SameKeyChangedDifferently_IsARealConflict()
    {
        Assert.Null(GitJsonMerger.TryMerge(System, Sys(1, 5), Sys(2, 5, "Titolo A"), Sys(3, 5, "Titolo B")));
    }

    [Fact]
    public void MapInfos_ScrollAndExpandedNoise_NeverConflicts()
    {
        var baseText = Maps(Map(1, "Roba", 10), Map(2, "DevArea", 20, expanded: true));
        var ours = Maps(Map(1, "Roba", 11), Map(2, "DevArea", 20, expanded: false));
        var theirs = Maps(Map(1, "Roba", 99, expanded: true), Map(2, "DevArea", 77, expanded: true));
        Assert.NotNull(GitJsonMerger.TryMerge(MapInfos, baseText, ours, theirs));
    }

    [Fact]
    public void MapInfos_NewMapByOnePerson_IsKeptAlongsideOtherPersonsScroll()
    {
        var baseText = Maps(Map(1, "Roba", 10));
        var ours = Maps(Map(1, "Roba", 55));                       // solo scroll
        var theirs = Maps(Map(1, "Roba", 10), Map(2, "Nuova", 0)); // nuova mappa
        var merged = GitJsonMerger.TryMerge(MapInfos, baseText, ours, theirs);
        Assert.NotNull(merged);
        Assert.Contains("\"name\":\"Nuova\"", merged);
        Assert.StartsWith("[\nnull,\n", merged);
        Assert.False(merged!.EndsWith('\n'));
    }

    [Fact]
    public void MapInfos_BothCreateDifferentMapWithSameId_IsARealConflict()
    {
        var baseText = Maps(Map(1, "Roba"));
        Assert.Null(GitJsonMerger.TryMerge(MapInfos, baseText,
            Maps(Map(1, "Roba"), Map(2, "Mia")),
            Maps(Map(1, "Roba"), Map(2, "Sua"))));
    }

    [Fact]
    public void MapInfos_SameMapRenamedDifferently_IsARealConflict()
    {
        var baseText = Maps(Map(1, "Roba"));
        Assert.Null(GitJsonMerger.TryMerge(MapInfos, baseText, Maps(Map(1, "Alfa")), Maps(Map(1, "Beta"))));
    }

    [Fact]
    public void UnexpectedFormatting_IsLeftToTheUser()
    {
        var spaced = "{ \"versionId\": 1 }"; // RPG Maker non scrive così: meglio non toccarlo
        Assert.Null(GitJsonMerger.TryMerge(System, spaced, "{ \"versionId\": 2 }", "{ \"versionId\": 3 }"));
    }

    [Fact]
    public void OtherFiles_AreNotHandled()
    {
        Assert.Null(GitJsonMerger.TryMerge("data/Items.json", "[1]", "[1,2]", "[1,3]"));
        Assert.False(GitJsonMerger.CanHandle("data/Map001.json"));
    }

    [Fact]
    public void RealProjectFiles_RoundTripByteForByte_WhenAvailable()
    {
        // Controllo locale sul progetto vero: la guardia sul formato non deve mai rifiutare i file di RPG Maker.
        const string project = @"D:\Zenkaiverse\Fusion-Hexella-Dive";
        if (!Directory.Exists(Path.Combine(project, ".git")))
        {
            return;
        }

        using var repo = new Repository(project);
        foreach (var path in new[] { System, MapInfos })
        {
            var text = new StreamReader(repo.Head.Tip[path].Target.Peel<Blob>().GetContentStream()).ReadToEnd();
            var merged = GitJsonMerger.TryMerge(path, text, text.Replace("\"versionId\":", "\"versionId\":1"), text);
            Assert.True(merged is not null || path == MapInfos, $"{path}: la guardia sul formato ha rifiutato il file");
            Assert.NotNull(GitJsonMerger.TryMerge(path, text, text, text));
        }
    }
}
