using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class MapNavigationTests
{
    private sealed class Maker:IRpgMakerProcessProvider{public bool IsRpgMakerRunning()=>true;}
    private static MapNavigationService Service(TestWorkspace w)
    {
        w.WriteFile("data/MapInfos.json","""[null,{"id":91,"name":"Mappa grande"},{"id":2,"name":"Assente"}]""");
        w.WriteFile("data/Map091.json","""{"width":159,"height":200,"events":[null],"note":"keep"}""");w.WriteFile("data/System.json","""{"tileSize":48,"advanced":{"screenWidth":1920,"screenHeight":1080}}""");
        var files=new FileSystemService();var writes=new ProjectWriteCoordinator(files,processMonitor:new RpgMakerProcessMonitor(new Maker()));writes.OpenProject(w.RootPath);return new(files,writes);
    }
    private static JsonObject Save(JsonObject catalog)=>new(){["hash"]=catalog["hash"]?.DeepClone(),["mapId"]=91,["x"]=158,["y"]=199,["zoom"]=1.35,["name"]="Ingresso",["category"]="Arena",["note"]="Da rifinire"};
    [Fact]
    public async Task BookmarksPersistAndNativeGeometryRemainsReadOnlyEvenWithMakerRunning()
    {
        using var w=new TestWorkspace();var service=Service(w);var native=File.ReadAllBytes(Path.Combine(w.RootPath,"data/Map091.json"));var catalog=await service.LoadAsync(w.RootPath);
        Assert.False(File.Exists(Path.Combine(w.RootPath,MapNavigationService.RelativePath)));Assert.Equal(1920,catalog["screen"]!["width"]!.GetValue<int>());Assert.Equal(1080,catalog["screen"]!["height"]!.GetValue<int>());
        var saved=await service.SaveAsync(w.RootPath,Save(catalog));var book=Assert.Single(saved["bookmarks"]!.AsArray())!.AsObject();Assert.True(book["available"]!.GetValue<bool>());Assert.Equal(158,book["x"]!.GetValue<int>());Assert.Equal(1.35,book["zoom"]!.GetValue<double>());
        var reloaded=await new MapNavigationService(new FileSystemService()).LoadAsync(w.RootPath);Assert.Equal(saved["hash"]!.GetValue<string>(),reloaded["hash"]!.GetValue<string>());Assert.Equal(native,File.ReadAllBytes(Path.Combine(w.RootPath,"data/Map091.json")));
        var remove=new JsonObject{["hash"]=reloaded["hash"]!.DeepClone(),["id"]=book["id"]!.DeepClone()};var result=await service.SaveAsync(w.RootPath,remove,true);Assert.Empty(result["bookmarks"]!.AsArray());Assert.Equal(native,File.ReadAllBytes(Path.Combine(w.RootPath,"data/Map091.json")));
    }
    [Fact]
    public async Task StaleWritesCannotReplaceBookmarksOrUnknownFields()
    {
        using var w=new TestWorkspace();var service=Service(w);var c=await service.LoadAsync(w.RootPath);var s=await service.SaveAsync(w.RootPath,Save(c));var path=Path.Combine(w.RootPath,MapNavigationService.RelativePath);
        var raw=JsonNode.Parse(File.ReadAllText(path))!.AsObject();raw["future"]=42;raw["bookmarks"]![0]!["custom"]="keep";File.WriteAllText(path,raw.ToJsonString());
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.SaveAsync(w.RootPath,Save(s)));var latest=await service.LoadAsync(w.RootPath);var update=Save(latest);update["id"]=latest["bookmarks"]![0]!["id"]!.DeepClone();update["name"]="Arena grande";await service.SaveAsync(w.RootPath,update);
        var result=JsonNode.Parse(File.ReadAllText(path))!;Assert.Equal(42,result["future"]!.GetValue<int>());Assert.Equal("keep",result["bookmarks"]![0]!["custom"]!.GetValue<string>());
    }
    [Fact]
    public async Task ShrunkOrMissingMapsKeepBookmarksRepairableWithoutAllowingInvalidJumps()
    {
        using var w=new TestWorkspace();var service=Service(w);var s=await service.SaveAsync(w.RootPath,Save(await service.LoadAsync(w.RootPath)));w.WriteFile("data/Map091.json","""{"width":10,"height":10}""");
        var c=await service.LoadAsync(w.RootPath);Assert.False(c["bookmarks"]![0]!["available"]!.GetValue<bool>());Assert.NotNull(c["bookmarks"]![0]!["issue"]);
        var update=Save(c);update["id"]=c["bookmarks"]![0]!["id"]!.DeepClone();update["x"]=3;update["y"]=4;var repaired=await service.SaveAsync(w.RootPath,update);Assert.True(repaired["bookmarks"]![0]!["available"]!.GetValue<bool>());
        File.Delete(Path.Combine(w.RootPath,"data/Map091.json"));var missing=await service.LoadAsync(w.RootPath);Assert.False(missing["bookmarks"]![0]!["available"]!.GetValue<bool>());Assert.Single(missing["bookmarks"]!.AsArray());
    }
    [Theory]
    [InlineData("{broken")]
    [InlineData("{\"schema\":\"unknown\",\"bookmarks\":[]}")]
    public async Task InvalidStorageIsNeverOverwritten(string text)
    {
        using var w=new TestWorkspace();var service=Service(w);var path=w.WriteFile(MapNavigationService.RelativePath,text);var c=await service.LoadAsync(w.RootPath);Assert.False(c["editable"]!.GetValue<bool>());
        await Assert.ThrowsAnyAsync<Exception>(()=>service.SaveAsync(w.RootPath,Save(c)));Assert.Equal(text,File.ReadAllText(path));
    }
    [Fact]
    public async Task BoundsAndRevisionConflictsAreAtomic()
    {
        using var w=new TestWorkspace();var service=Service(w);var c=await service.LoadAsync(w.RootPath);var bad=Save(c);bad["x"]=159;await Assert.ThrowsAsync<InvalidOperationException>(()=>service.SaveAsync(w.RootPath,bad));Assert.False(File.Exists(Path.Combine(w.RootPath,MapNavigationService.RelativePath)));
        var results=await Task.WhenAll(new[]{1,2}.Select(async _=>{try{await service.SaveAsync(w.RootPath,Save(c));return true;}catch(Exception e)when(e is ProjectWriteException or InvalidOperationException){return false;}}));Assert.Single(results.Where(x=>x));
    }
}
