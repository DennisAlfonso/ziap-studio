using System.Security.Cryptography;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class PsychicResonanceTests
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool Running; public bool IsRpgMakerRunning() => Running; }

    private static JsonObject Fixtures()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "ZiapStudio.sln"))) directory = directory.Parent!;
        return JsonNode.Parse(File.ReadAllText(Path.Combine(directory.FullName, "tests", "ZiapStudio.Services.Tests", "Fixtures", "psychic-resonance-contract.json")))!.AsObject();
    }

    private static int[] Ints(JsonNode node) => node.AsArray().Select(n => n!.GetValue<int>()).ToArray();

    [Fact]
    public void AgreesWithTheGameCoreOnEveryFixture()
    {
        var fixtures = Fixtures();
        Assert.Equal(1, fixtures["contractVersion"]!.GetValue<int>());
        foreach (var entry in fixtures["cases"]!.AsArray())
        {
            var puzzle = entry!["definition"]!.AsObject();
            Assert.Empty(PsychicResonanceModel.Validate(puzzle));
            var effects = PsychicResonanceModel.Effects(puzzle);
            Assert.Equal(entry["effects"]!.AsArray().SelectMany(e => Ints(e!)), effects.SelectMany(e => e));
            foreach (var t in entry["transitions"]!.AsArray())
                Assert.Equal(Ints(t!["next"]!), PsychicResonanceModel.Apply(effects, Ints(t["phases"]!), t["ring"]!.GetValue<int>(), t["direction"]!.GetValue<int>()));
            Assert.Equal(entry["optimal"]?.GetValue<int>(), PsychicResonanceModel.Optimal(puzzle));
        }
        foreach (var entry in fixtures["invalid"]!.AsArray())
            Assert.NotEmpty(PsychicResonanceModel.Validate(entry!["definition"]!.AsObject()));
    }

    [Fact]
    public void GeneratesOnlySolvableStartsAtTheAskedDistanceAndSaysWhenItCannot()
    {
        var puzzle = Puzzle();
        var made = PsychicResonanceModel.Generate(puzzle, "easy2", 7);
        Assert.True(made.Success);
        Assert.InRange(made.Moves, 4, 5);
        for (var i = 0; i < made.Phases!.Length; i++) puzzle["rings"]![i]!["phase"] = made.Phases[i];
        Assert.Equal(made.Moves, PsychicResonanceModel.Optimal(puzzle));
        Assert.Equal(made.Phases, PsychicResonanceModel.Generate(puzzle, "easy2", 7).Phases);
        var tooHard = PsychicResonanceModel.Generate(puzzle, "veryHard2", 7);
        Assert.False(tooHard.Success);
        Assert.Equal(8, tooHard.Longest);
    }

    [Fact]
    public void SolvesSixRingsAndHonoursCancellation()
    {
        var puzzle = Puzzle();
        puzzle["rings"] = new JsonArray(PsychicResonanceModel.Symbols.Select((s, i) => (JsonNode)Ring("abcdef"[i].ToString(), s, i, 0)).ToArray());
        // Anelli indipendenti con scarti 0,1,2,3,4,5: per ciascuno la via più corta.
        Assert.Equal(0 + 1 + 2 + 3 + 4 + 3, PsychicResonanceModel.Optimal(puzzle));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PsychicResonanceModel.Optimal(puzzle, cancel.Token));
    }

    private static JsonObject Ring(string id, string symbol, int phase, int target) =>
        new() { ["id"] = id, ["symbol"] = symbol, ["phase"] = phase, ["target"] = target, ["links"] = new JsonArray() };

    private static JsonObject Puzzle() => new()
    {
        ["id"] = "", ["titleKey"] = "x", ["difficulty"] = "easy2", ["order"] = 1, ["editorial"] = new JsonObject { ["note"] = "n", ["extra"] = 4 },
        ["rings"] = new JsonArray(Ring("a", "triangle", 1, 0), Ring("b", "square", 0, 0))
    };

    private const string Database = "{\r\n  \"schemaVersion\": 1,\r\n  \"databaseVersion\": \"1.0.0\",\r\n  \"sectors\": 8,\r\n  \"puzzles\": [\r\n    {\"id\":\"rp01\",\"titleKey\":\"rp01Title\",\"difficulty\":\"easy1\",\"order\":1,\"rings\":[{\"id\":\"a\",\"symbol\":\"triangle\",\"phase\":1,\"target\":3},{\"id\":\"b\",\"symbol\":\"square\",\"phase\":7,\"target\":6}]}\r\n  ]\r\n}\r\n";
    private static string LocaleText(string title) => "[\n  {\n    \"name\": \"Other\",\n    \"strings\": [{ \"a\": \"b\" }]\n  },\n  {\n    \"name\": \"FHD_PsychicResonance\",\n    \"strings\": [\n      {\n        \"rp01Title\": \"" + title + "\"\n      }\n    ]\n  }\n]\n";

    private static (PsychicResonanceCatalogService Service, Maker Maker, Func<string, string> Read) Setup(TestWorkspace w)
    {
        var files = new FileSystemService(); var maker = new Maker();
        w.WriteFile("data/FHD_PsychicResonance.json", Database);
        w.WriteFile("data/Map001.json", "{\"width\":6,\"height\":4,\"events\":[null]}");
        foreach (var language in new[] { "it", "en" }) w.WriteFile($"locales/{language}/plugin.json", LocaleText(language == "it" ? "Primo" : ""));
        w.WriteFile("js/plugins.js", "var $plugins = [{\"name\":\"zenkaiDevPlugins/FHD_PsychicTerminal\",\"status\":true}];");
        w.WriteFile("js/plugins/zenkaiDevPlugins/FHD_PsychicTerminal.js", "// " + PsychicResonanceCatalogService.ContractMarker);
        return (new(files, new(files), null, new(maker)), maker, name => File.ReadAllText(Path.Combine(w.RootPath, name)));
    }

    private static string Hash(TestWorkspace w) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(w.RootPath, "data", "FHD_PsychicResonance.json"))));

    [Fact]
    public async Task SavesANewPuzzleWithoutRewritingTheRestAndKeepsUnknownFields()
    {
        using var w = new TestWorkspace(); var (s, _, read) = Setup(w);
        var id = await s.SaveAsync(w.RootPath, Puzzle(), "Eco del laboratorio", Hash(w));
        Assert.Matches("^rp-[0-9a-f]{12}$", id);
        var text = read("data/FHD_PsychicResonance.json");
        Assert.StartsWith(Database[..Database.IndexOf("\r\n  ]", StringComparison.Ordinal)] + ",\r\n    {", text);
        Assert.EndsWith("\r\n  ]\r\n}\r\n", text);
        var saved = (await s.PuzzleAsync(w.RootPath, id))!;
        Assert.Equal(2, saved["order"]!.GetValue<int>());
        Assert.Equal(4, saved["editorial"]!["extra"]!.GetValue<int>());
        Assert.Contains("\"Eco del laboratorio\"", read("locales/it/plugin.json"));
        Assert.Contains($"\"{id.Replace("-", "")}Title\": \"\"", read("locales/en/plugin.json"));
        Assert.Contains("\"rp01Title\": \"Primo\"", read("locales/it/plugin.json"));

        var changed = saved.DeepClone().AsObject(); changed["difficulty"] = "easy1"; changed.Remove("editorial");
        Assert.Equal(id, await s.SaveAsync(w.RootPath, changed, "Eco nuovo", Hash(w)));
        Assert.Equal(4, (await s.PuzzleAsync(w.RootPath, id))!["editorial"]!["extra"]!.GetValue<int>());
        Assert.Contains("Eco nuovo", read("locales/it/plugin.json"));
        Assert.DoesNotContain("Eco del laboratorio", read("locales/it/plugin.json"));

        await s.DeleteAsync(w.RootPath, id, Hash(w));
        Assert.Equal(Database, read("data/FHD_PsychicResonance.json"));
    }

    [Fact]
    public async Task RefusesImpossibleBaselineStaleUsedAndAnOpenEditor()
    {
        using var w = new TestWorkspace(); var (s, maker, read) = Setup(w);
        var stuck = Puzzle(); stuck["rings"]![0]!["links"] = new JsonArray(new JsonObject { ["to"] = "b", ["k"] = 1 });
        stuck["rings"]![1]!["links"] = new JsonArray(new JsonObject { ["to"] = "a", ["k"] = 1 });
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.SaveAsync(w.RootPath, stuck, "Bloccato", Hash(w)));
        var baseline = (await s.PuzzleAsync(w.RootPath, "rp01"))!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.SaveAsync(w.RootPath, baseline, "Primo", Hash(w)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.DeleteAsync(w.RootPath, "rp01", Hash(w)));
        await Assert.ThrowsAsync<ExternalDocumentModificationException>(() => s.SaveAsync(w.RootPath, Puzzle(), "Nuovo", "0"));
        maker.Running = true;
        await Assert.ThrowsAnyAsync<Exception>(() => s.SaveAsync(w.RootPath, Puzzle(), "Nuovo", Hash(w)));
        maker.Running = false;
        // Dopo RPG Maker la guardia resta chiusa finché non si rivalida: si riparte con una guardia nuova.
        s = new(new FileSystemService(), new(new FileSystemService()), null, new(maker));
        Assert.Equal(Database, read("data/FHD_PsychicResonance.json"));
        Assert.Equal(LocaleText("Primo"), read("locales/it/plugin.json"));

        var id = await s.SaveAsync(w.RootPath, Puzzle(), "Usato", Hash(w));
        var terminal = MapPrefabService.Terminal(null, 1, "T", 0, 0, null, false, MapPrefabService.NewInstanceId(), id, null, null, "!Crystal", 0);
        w.WriteFile("data/Map001.json", new JsonObject { ["width"] = 6, ["height"] = 4, ["events"] = new JsonArray(null, terminal) }.ToJsonString());
        Assert.Single((await s.UsageAsync(w.RootPath)).Uses[id]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.DeleteAsync(w.RootPath, id, Hash(w)));
        w.WriteFile("data/Map001.json", "{ rotta");
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.DeleteAsync(w.RootPath, id, Hash(w)));
    }

    [Fact]
    public async Task ReportsProjectsWithoutTheRuntime()
    {
        using var w = new TestWorkspace(); var (s, _, _) = Setup(w);
        Assert.Equal("", await s.UnsupportedReasonAsync(w.RootPath));
        w.WriteFile("js/plugins/zenkaiDevPlugins/FHD_PsychicTerminal.js", "// altro");
        var catalog = await s.LoadAsync(w.RootPath);
        Assert.False(catalog["supported"]!.GetValue<bool>());
    }

    [Fact]
    public void TerminalEventsRoundTripAndForeignCommandsMakeThemReadOnly()
    {
        var instance = MapPrefabService.NewInstanceId();
        var terminal = MapPrefabService.Terminal(null, 3, "Terminale", 2, 1, null, false, instance, "rp01", 4, "B", "!Crystal", 0);
        Assert.Equal(new PsychicTerminalRecord(instance, "rp01", 4, "B", true), MapPrefabService.ReadTerminal(terminal));
        Assert.True(MapPrefabService.IsPureTerminal(terminal));
        Assert.False(MapPrefabService.IsHookshot(terminal));
        var moved = MapPrefabService.Terminal(terminal, 3, "Altro nome", 4, 4, 9, false, instance, "rp01", null, null, "!Crystal", 1);
        Assert.Equal(instance, MapPrefabService.ReadTerminal(moved)!.InstanceId);
        Assert.Null(MapPrefabService.ReadTerminal(moved)!.TargetEventId);
        var door = JsonNode.Parse("{\"id\":4,\"name\":\"Porta\",\"pages\":[{\"conditions\":{\"selfSwitchValid\":false,\"selfSwitchCh\":\"A\",\"switch1Valid\":false},\"list\":[]}],\"x\":0,\"y\":0}")!.AsObject();
        var map = new JsonObject { ["events"] = new JsonArray(null, null, null, terminal.DeepClone(), door) };
        var valid = new HashSet<string> { "rp01" };
        Assert.Contains("Self Switch B", Assert.Single(MapPrefabService.TerminalProblems(map, map["events"]![3]!.AsObject(), valid)));
        door = map["events"]![4]!.AsObject();
        door["pages"]!.AsArray().Add(JsonNode.Parse("{\"conditions\":{\"selfSwitchValid\":true,\"selfSwitchCh\":\"B\"},\"list\":[]}"));
        Assert.Empty(MapPrefabService.TerminalProblems(map, map["events"]![3]!.AsObject(), valid));
        ((JsonArray)terminal["pages"]![0]!["list"]!).Insert(0, new JsonObject { ["code"] = 101, ["parameters"] = new JsonArray() });
        Assert.False(MapPrefabService.IsPureTerminal(terminal));
    }
}
