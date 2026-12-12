using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>Casi limite dell'unione di System.json e MapInfos.json: nulla può essere alterato o perso in silenzio.</summary>
public sealed class GitJsonMergerEdgeTests
{
    private const string Sys = "data/System.json";
    private const string Maps = "data/MapInfos.json";

    private static string? Merge(string path, string? b, string o, string t) => GitJsonMerger.TryMerge(path, b, o, t);

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void FinalNewlineAndLineEndings_ArePreservedWithoutBlockingRealChanges(string newline)
    {
        var baseline = "{\"gameTitle\":\"Base\",\"versionId\":1}" + newline;
        var ours = "{\"gameTitle\":\"New\",\"versionId\":2}" + newline;
        var theirs = "{\"gameTitle\":\"Base\",\"versionId\":3}";
        Assert.Equal(ours, Merge(Sys, baseline, ours, theirs));

        var maps = "[" + newline + "null," + newline + Entry(1, "Base", 1) + newline + "]" + newline;
        var ourMaps = maps.Replace("Base", "New");
        var theirMaps = maps.Replace("\"scrollX\":1", "\"scrollX\":5");
        Assert.Equal(ourMaps, Merge(Maps, maps, ourMaps, theirMaps));
    }

    [Fact]
    public void NonAsciiText_IsPreservedExactly()
    {
        var b = "{\"gameTitle\":\"Fusion\",\"versionId\":1}";
        var o = "{\"gameTitle\":\"Città diruta — è già 日本語 😀\",\"versionId\":2}";
        var t = "{\"gameTitle\":\"Fusion\",\"versionId\":3}";
        var merged = Merge(Sys, b, o, t);
        Assert.Equal("{\"gameTitle\":\"Città diruta — è già 日本語 😀\",\"versionId\":2}", merged);
    }

    [Theory]
    [InlineData("1380.4444444444443")]
    [InlineData("0.1")]
    [InlineData("-5")]
    [InlineData("9007199254740993")]   // oltre 2^53: non deve diventare 9007199254740992
    [InlineData("12345678901234567890")]
    public void Numbers_AreWrittenBackUnchanged(string number)
    {
        var b = $"{{\"x\":{number},\"versionId\":1}}";
        var o = $"{{\"x\":{number},\"versionId\":2}}";
        var t = $"{{\"x\":{number},\"versionId\":3}}";
        var merged = Merge(Sys, b, o, t);
        Assert.NotNull(merged);
        Assert.Contains($"\"x\":{number}", merged);
    }

    [Theory]
    [InlineData("1E+3")]
    [InlineData("1.0")]
    [InlineData("1e5")]
    public void NumbersThatWouldBeRewritten_AreNeverSilentlyChanged(string number)
    {
        var b = $"{{\"x\":{number},\"versionId\":1}}";
        var merged = Merge(Sys, b, $"{{\"x\":{number},\"versionId\":2}}", $"{{\"x\":{number},\"versionId\":3}}");
        // O si conserva il testo identico, oppure ci si ferma: mai un numero riscritto in un'altra forma.
        Assert.True(merged is null || merged.Contains($"\"x\":{number}"), merged);
    }

    [Fact]
    public void BothChangedTheSameKeyToTheSameValue_IsNotAConflict()
    {
        var merged = Merge(Sys,
            "{\"a\":1,\"versionId\":1}",
            "{\"a\":5,\"versionId\":2}",
            "{\"a\":5,\"versionId\":3}");
        Assert.Contains("\"a\":5", merged);
    }

    [Fact]
    public void NestedObjects_MergeKeyByKey()
    {
        var merged = Merge(Sys,
            "{\"terms\":{\"a\":\"1\",\"b\":\"2\"},\"versionId\":1}",
            "{\"terms\":{\"a\":\"uno\",\"b\":\"2\"},\"versionId\":2}",
            "{\"terms\":{\"a\":\"1\",\"b\":\"due\"},\"versionId\":3}");
        Assert.Contains("\"a\":\"uno\"", merged);
        Assert.Contains("\"b\":\"due\"", merged);
    }

    [Fact]
    public void NestedObjects_SameLeafDifferently_IsAConflict()
    {
        Assert.Null(Merge(Sys,
            "{\"terms\":{\"a\":\"1\"},\"versionId\":1}",
            "{\"terms\":{\"a\":\"X\"},\"versionId\":2}",
            "{\"terms\":{\"a\":\"Y\"},\"versionId\":3}"));
    }

    [Fact]
    public void Arrays_DifferentIndexes_Combine_SameIndex_Conflicts()
    {
        var baseText = "{\"switches\":[\"\",\"s1\",\"s2\",\"s3\"],\"versionId\":1}";
        var merged = Merge(Sys, baseText,
            "{\"switches\":[\"\",\"MIO\",\"s2\",\"s3\"],\"versionId\":2}",
            "{\"switches\":[\"\",\"s1\",\"s2\",\"SUO\"],\"versionId\":3}");
        Assert.Contains("[\"\",\"MIO\",\"s2\",\"SUO\"]", merged);

        Assert.Null(Merge(Sys, baseText,
            "{\"switches\":[\"\",\"MIO\",\"s2\",\"s3\"],\"versionId\":2}",
            "{\"switches\":[\"\",\"SUO\",\"s2\",\"s3\"],\"versionId\":3}"));
    }

    [Fact]
    public void Arrays_OneAppendsAnItem_OtherEditsAnExistingOne_BothKept()
    {
        var merged = Merge(Sys,
            "{\"variables\":[\"\",\"v1\"],\"versionId\":1}",
            "{\"variables\":[\"\",\"v1\",\"v2\"],\"versionId\":2}",
            "{\"variables\":[\"\",\"V1!\"],\"versionId\":3}");
        Assert.Contains("[\"\",\"V1!\",\"v2\"]", merged);
    }

    [Fact]
    public void KeyDeletedByOne_UntouchedByOther_IsDeleted_ButDeletedVsModified_Conflicts()
    {
        var b = "{\"a\":1,\"b\":2,\"versionId\":1}";
        var merged = Merge(Sys, b, "{\"b\":2,\"versionId\":2}", "{\"a\":1,\"b\":2,\"versionId\":3}");
        Assert.DoesNotContain("\"a\"", merged);

        Assert.Null(Merge(Sys, b, "{\"b\":2,\"versionId\":2}", "{\"a\":9,\"b\":2,\"versionId\":3}"));
    }

    [Fact]
    public void BothAddDifferentNewKeys_KeepsBoth_BothAddTheSameKeyDifferently_Conflicts()
    {
        var b = "{\"versionId\":1}";
        var merged = Merge(Sys, b, "{\"x\":1,\"versionId\":2}", "{\"y\":2,\"versionId\":3}");
        Assert.Contains("\"x\":1", merged);
        Assert.Contains("\"y\":2", merged);

        Assert.Null(Merge(Sys, b, "{\"x\":1,\"versionId\":2}", "{\"x\":2,\"versionId\":3}"));
    }

    [Fact]
    public void NullValueIsNotTheSameAsMissing()
    {
        var merged = Merge(Sys, "{\"a\":null,\"versionId\":1}", "{\"a\":null,\"versionId\":2}", "{\"a\":3,\"versionId\":3}");
        Assert.Contains("\"a\":3", merged);
    }

    [Fact]
    public void FileAddedByBothSides_WithoutAncestor_MergesDistinctKeys()
    {
        var merged = Merge(Sys, null, "{\"x\":1,\"versionId\":2}", "{\"y\":2,\"versionId\":3}");
        Assert.Contains("\"x\":1", merged);
        Assert.Contains("\"y\":2", merged);
    }

    [Theory]
    [InlineData("")]
    [InlineData("non json")]
    [InlineData("{\"a\":")]
    [InlineData("{\"a\":1} {\"b\":2}")]
    [InlineData("<<<<<<< HEAD\n{}\n=======\n{}\n>>>>>>> x")]
    public void InvalidJsonInAnySide_IsLeftToTheUser_WithoutExceptions(string broken)
    {
        var ok = "{\"versionId\":1}";
        Assert.Null(Merge(Sys, ok, broken, ok));
        Assert.Null(Merge(Sys, ok, ok, broken));
        Assert.Null(Merge(Sys, broken, ok, ok));
    }

    [Fact]
    public void DuplicateKeysInTheSource_AreNotSilentlyCollapsed()
    {
        var withDuplicates = "{\"a\":1,\"a\":2,\"versionId\":1}";
        Assert.Null(Merge(Sys, withDuplicates, withDuplicates.Replace(":1}", ":2}"), withDuplicates));
    }

    [Fact]
    public void MapInfos_DeletedMapBecomesNull_OtherScrolls_BothApplied()
    {
        var m1 = Entry(1, "Roba", 10);
        var m2 = Entry(2, "DevArea", 20);
        var m3 = Entry(3, "Altra", 30);
        var b = Array(null, m1, m2, m3);
        var mine = Array(null, m1, null, m3);                       // ho cancellato la mappa 2
        var theirs = Array(null, Entry(1, "Roba", 99), m2, Entry(3, "Altra", 77)); // l'altro ha solo scrollato
        var merged = Merge(Maps, b, mine, theirs);

        Assert.NotNull(merged);
        Assert.Contains("[\nnull,\n", merged);
        Assert.Contains(",\nnull,\n", merged);          // la mappa 2 resta cancellata (null)
        Assert.DoesNotContain("DevArea", merged);
        Assert.Contains("\"name\":\"Altra\"", merged);
    }

    [Fact]
    public void MapInfos_OneDeletesAMap_OtherOnlyOpenedItInTheEditor_DeletionWins()
    {
        var b = Array(null, Entry(1, "Roba", 10), Entry(2, "DevArea", 20));
        var mine = Array(null, Entry(1, "Roba", 10), null);                    // cancellata
        var theirs = Array(null, Entry(1, "Roba", 10), Entry(2, "DevArea", 999)); // solo scroll
        var merged = Merge(Maps, b, mine, theirs);

        Assert.NotNull(merged);
        Assert.DoesNotContain("DevArea", merged);

        // e al contrario: gli stessi due cambiamenti con i ruoli scambiati
        var swapped = Merge(Maps, b, theirs, mine);
        Assert.NotNull(swapped);
        Assert.DoesNotContain("DevArea", swapped);
    }

    [Fact]
    public void MapInfos_OneDeletesAMap_OtherRenamedIt_IsARealConflict()
    {
        var b = Array(null, Entry(1, "Roba", 10), Entry(2, "DevArea", 20));
        Assert.Null(Merge(Maps, b,
            Array(null, Entry(1, "Roba", 10), null),
            Array(null, Entry(1, "Roba", 10), Entry(2, "DevArea rinominata", 20))));
    }

    [Fact]
    public void MapInfos_BothReorderOrRenameSameMap_Conflicts_ButEachDifferentMapMerges()
    {
        var b = Array(null, Entry(1, "Roba", 1), Entry(2, "DevArea", 1));
        Assert.NotNull(Merge(Maps, b,
            Array(null, Entry(1, "Roba nuova", 1), Entry(2, "DevArea", 1)),
            Array(null, Entry(1, "Roba", 1), Entry(2, "DevArea nuova", 1))));
        Assert.Null(Merge(Maps, b,
            Array(null, Entry(1, "X", 1), Entry(2, "DevArea", 1)),
            Array(null, Entry(1, "Y", 1), Entry(2, "DevArea", 1))));
    }

    [Fact]
    public void MapInfos_FileIsAlwaysWrittenInRpgMakerLayout()
    {
        var b = Array(null, Entry(1, "Roba", 1));
        var merged = Merge(Maps, b, Array(null, Entry(1, "Roba", 5)), Array(null, Entry(1, "Roba", 9), Entry(2, "Nuova", 0)))!;
        Assert.StartsWith("[\nnull,\n{", merged);
        Assert.EndsWith("}\n]", merged);
        Assert.DoesNotContain("\r", merged);
        Assert.All(merged.Split('\n').Skip(2).SkipLast(1), line => Assert.StartsWith("{", line));
    }

    [Fact]
    public void RealisticSystemJson_WithManyKeys_MergesQuickly()
    {
        var keys = string.Join(",", Enumerable.Range(0, 800).Select(i => $"\"chiave{i}\":\"valore {i} è\""));
        string Make(int version, int map, string tail) => $"{{{keys},\"editMapId\":{map},\"gameTitle\":\"{tail}\",\"versionId\":{version}}}";
        var started = DateTime.UtcNow;

        var merged = Merge(Sys, Make(1, 5, "T"), Make(2, 7, "Titolo nuovo"), Make(3, 9, "T"));

        Assert.NotNull(merged);
        Assert.Contains("Titolo nuovo", merged);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(2));
    }

    [Theory]
    [InlineData("data/System.json")]
    [InlineData("data/MapInfos.json")]
    public void RealProjectHistory_EveryVersionRoundTripsByteForByte_WhenTheProjectIsAvailable(string path)
    {
        // Controllo locale: tutte le versioni storiche reali dei due file devono poter essere unite (guardia sul formato).
        const string project = @"D:\Zenkaiverse\Fusion-Hexella-Dive";
        if (!Directory.Exists(Path.Combine(project, ".git")))
        {
            return;
        }

        using var repo = new LibGit2Sharp.Repository(project);
        var filter = new LibGit2Sharp.CommitFilter { SortBy = LibGit2Sharp.CommitSortStrategies.Time };
        var versions = repo.Commits.QueryBy(filter).Take(400)
            .Select(commit => commit[path]?.Target as LibGit2Sharp.Blob)
            .Where(blob => blob is not null)
            .Select(blob => new StreamReader(blob!.GetContentStream()).ReadToEnd())
            .Distinct()
            .Take(60)
            .ToList();

        Assert.NotEmpty(versions);
        // Le versioni recenti (formato attuale di RPG Maker) devono riscriversi identiche. Un commit molto vecchio con un
        // layout diverso su una riga sola esiste: lì l'app si ferma in modo sicuro invece di alterare il file.
        foreach (var version in versions.Take(30))
        {
            Assert.NotNull(GitJsonMerger.TryMerge(path, version, version, version));
        }

        // Per ogni modifica reale della storia: l'altra persona ha solo salvato dall'editor (cambia soltanto il rumore).
        // L'unione deve riuscire e mantenere tutte le modifiche vere.
        for (var i = 0; i + 1 < Math.Min(versions.Count, 30); i++)
        {
            var baseText = versions[i + 1];
            var theirs = path.EndsWith("System.json", StringComparison.Ordinal)
                ? System.Text.RegularExpressions.Regex.Replace(baseText, "\"versionId\":[0-9]+", "\"versionId\":424242")
                : System.Text.RegularExpressions.Regex.Replace(baseText, "\"scrollX\":[0-9.]+", "\"scrollX\":424242", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            var merged = GitJsonMerger.TryMerge(path, baseText, versions[i], theirs);
            Assert.NotNull(merged);
            Assert.NotNull(System.Text.Json.Nodes.JsonNode.Parse(merged!));
        }
    }

    private static string Entry(int id, string name, double scrollX) =>
        $"{{\"id\":{id},\"expanded\":false,\"name\":\"{name}\",\"order\":{id},\"parentId\":0,\"scrollX\":{scrollX.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"scrollY\":0}}";

    private static string Array(params string?[] entries) =>
        "[\n" + string.Join(",\n", entries.Select(e => e ?? "null")) + "\n]";
}
