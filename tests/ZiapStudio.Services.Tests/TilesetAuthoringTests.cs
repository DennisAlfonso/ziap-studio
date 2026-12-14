using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Tilesets;

namespace ZiapStudio.Services.Tests;

public sealed class TilesetAuthoringTests
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool IsRpgMakerRunning() => false; }
    private static (TilesetWorkspaceService Service, TilesetWorkspaceDocument Document) Setup(TestWorkspace w)
    {
        w.WriteFile("data/System.json", "{\"tileSize\":48}");
        w.WriteFile("data/MapInfos.json", "[null]");
        w.WriteFile("data/Tilesets.json", "[\r\nnull\r\n]\r\n");
        var files = new FileSystemService();
        return (new(files, new AtomicJsonFileWriter(files), safety: new(new Maker(), workspaceName: "Tilesets")), new()
        {
            ProjectPath = w.RootPath,
            Descriptor = new() { Id = new("tilesets"), DisplayName = "Tilesets", ResourceId = new("rpgmaker://database/tilesets") }
        });
    }

    [Fact]
    public async Task EmptyDatabaseCanAddUndoRedoSaveAndReopenBlankIds()
    {
        using var w = new TestWorkspace(); var (service, document) = Setup(w); var s = await service.LoadAsync(document);
        Assert.False(s.NativeDirty);
        Assert.Equal(1, s.AddTileset(s.Revision));
        Assert.Equal("", s.Set(1)["name"]!.GetValue<string>());
        Assert.All(s.Set(1)["tilesetNames"]!.AsArray(), n => Assert.Equal("", n!.GetValue<string>()));
        Assert.Equal(16, TilesetEditSession.Flag(s.Native, 1, 0));
        Assert.True(s.NativeDirty); Assert.True(s.MoveHistory("native", false)); Assert.False(s.NativeDirty);
        Assert.Single(s.Native); Assert.True(s.MoveHistory("native", true));
        Assert.Equal(2, s.AddTileset(s.Revision)); await service.SaveAsync(document, s);
        var reopened = await service.LoadAsync(document); Assert.Equal(3, reopened.Native.Count); Assert.False(reopened.NativeDirty);
        Assert.True(s.MoveHistory("native", false)); Assert.True(s.NativeDirty); await service.SaveAsync(document, s);
        Assert.Equal(2, (await service.LoadAsync(document)).Native.Count);
    }

    [Fact]
    public async Task MetadataAndAllNineSheetsUseNativeHistoryAndPreserveUnknownData()
    {
        using var w = new TestWorkspace(); var (service, document) = Setup(w); var s = await service.LoadAsync(document);
        s.AddTileset(s.Revision); s.Set(1)["future"] = new JsonObject { ["keep"] = true }; await service.SaveAsync(document, s);
        var names = new JsonArray("outside-a1", "a2", "a3", "a4", "a5", "b", "c", "d", "e");
        s.UpdateTileset(1, new() { ["name"] = "Esterno", ["mode"] = 0, ["note"] = "<Plugin: attivo>\nNote è", ["tilesetNames"] = names }, s.Revision);
        s.ApplyFlags([new(1, 1, 32, 32)], s.Revision);
        Assert.True(s.MoveHistory("native", false)); Assert.Equal(0, TilesetEditSession.Flag(s.Native, 1, 1));
        Assert.True(s.MoveHistory("native", false)); Assert.False(s.NativeDirty);
        Assert.True(s.MoveHistory("native", true)); await service.SaveAsync(document, s);
        var reopened = await service.LoadAsync(document); Assert.True(JsonNode.DeepEquals(names, reopened.Set(1)["tilesetNames"]));
        Assert.Equal("Esterno", reopened.Set(1)["name"]!.GetValue<string>()); Assert.Equal(0, reopened.Set(1)["mode"]!.GetValue<int>());
        Assert.Equal("<Plugin: attivo>\nNote è", reopened.Set(1)["note"]!.GetValue<string>());
        Assert.True(reopened.Set(1)["future"]!["keep"]!.GetValue<bool>()); Assert.False(reopened.NativeDirty);
        Assert.True(s.MoveHistory("native", false)); Assert.True(s.NativeDirty); await service.SaveAsync(document, s);
        Assert.Equal("", (await service.LoadAsync(document)).Set(1)["name"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("/outside")]
    [InlineData("C:/outside")]
    [InlineData("folder\\outside")]
    public async Task InvalidAssignmentsAndStaleRevisionsAreAtomic(string name)
    {
        using var w = new TestWorkspace(); var (service, document) = Setup(w); var s = await service.LoadAsync(document); s.AddTileset(s.Revision);
        var before = s.Native.ToJsonString(); var revision = s.Revision;
        Assert.Throws<JsonException>(() => s.UpdateTileset(1, new() { ["name"] = "parziale", ["tilesetNames"] = new JsonArray(name, "", "", "", "", "", "", "", "") }, revision));
        Assert.Equal(before, s.Native.ToJsonString()); Assert.Equal(revision, s.Revision);
        Assert.Throws<InvalidOperationException>(() => s.AddTileset(revision - 1));
        Assert.Throws<JsonException>(() => s.UpdateTileset(1, new() { ["flags"] = new JsonArray() }, revision));
        Assert.Equal(before, s.Native.ToJsonString());
    }

    [Fact]
    public async Task ChangedSheetsLeaveDrawingMapsStaleAndPixelProfilesRequireRebase()
    {
        using var w = new TestWorkspace(); var (service, document) = Setup(w); var s = await service.LoadAsync(document); s.AddTileset(s.Revision);
        s.UpdateTileset(1, new() { ["tilesetNames"] = new JsonArray("", "", "", "", "", "Outside", "", "", "") }, s.Revision);
        await service.SaveAsync(document, s);
        var oldHash = FusionMapRuntimeService.SourceHash(s.Set(1));
        var map = new JsonObject { ["sourceHashes"] = new JsonObject { ["1"] = oldHash }, ["cells"] = new JsonArray(new JsonArray(1, 2, 0, 1, 1)) };
        w.WriteFile(FusionMapRuntimeService.DataPath, new JsonObject { ["maps"] = new JsonObject { ["2"] = map } }.ToJsonString());
        JsonObject Changes() => new() { ["1"] = new JsonObject { ["movement"] = new JsonObject { ["mode"] = "clear", ["shapes"] = new JsonArray() } } };
        s.ApplyPixel(1, Changes(), s.Revision);
        s.UpdateTileset(1, new() { ["tilesetNames"] = new JsonArray("", "", "", "", "", "NewOutside", "", "", "") }, s.Revision);
        Assert.Throws<InvalidOperationException>(() => s.ApplyPixel(1, Changes(), s.Revision));
        await service.SaveAsync(document, s);
        var savedMap = JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath, FusionMapRuntimeService.DataPath)))!["maps"]!["2"]!;
        Assert.Equal(oldHash, savedMap["sourceHashes"]!["1"]!.GetValue<string>());
        Assert.NotEqual(oldHash, FusionMapRuntimeService.SourceHash(s.Set(1))); Assert.True(JsonNode.DeepEquals(map["cells"], savedMap["cells"]));
        var backup = await service.RebasePixelAsync(document, s, 1); Assert.True(File.Exists(Path.Combine(w.RootPath, backup)));
        s.ApplyPixel(1, Changes(), s.Revision);
    }

    [Fact]
    public void ImageCatalogueSupportsMissingDirectoryPngEncryptedAndSubfolders()
    {
        using var w = new TestWorkspace(); var (service, _) = Setup(w);
        Assert.Empty(service.Images(w.RootPath).Names);
        w.WriteFile("img/tilesets/Outside.png", "image"); w.WriteFile("img/tilesets/Outside.png_", "encrypted");
        w.WriteFile("img/tilesets/inside/Inside.png_", "encrypted"); w.WriteFile("img/tilesets/readme.txt", "ignore");
        var images = service.Images(w.RootPath);
        Assert.Equal(Path.Combine(w.RootPath, "img", "tilesets"), images.Directory);
        Assert.Equal(["inside/Inside", "Outside"], images.Names);
    }
}
