using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class RegionRegistryTests
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool IsRpgMakerRunning() => true; }
    private static RegionRegistryService Service(TestWorkspace w)
    {
        var files=new FileSystemService();var writes=new ProjectWriteCoordinator(files,processMonitor:new RpgMakerProcessMonitor(new Maker()));writes.OpenProject(w.RootPath);
        return new(files,writes);
    }
    private static JsonObject Region(JsonObject catalog,int id)=>catalog["regions"]!.AsArray()[id]!.AsObject();
    private static JsonObject Edit(JsonObject catalog,int id=232)=>new(){["hash"]=catalog["hash"]?.DeepClone(),["id"]=id,["name"]="Punti di spawn",["color"]="#4ac2e8",["description"]="Posizioni per gli incontri.\nNon usare per luci.",["category"]="Arena",["owner"]="Map Design",["reserved"]=true,["systems"]=new JsonArray("Encounter director","Arena")};

    [Fact]
    public async Task CatalogCombinesNativeCellsAndExplicitSystemReferencesWithoutInventingUsages()
    {
        using var w=new TestWorkspace();var service=Service(w);
        w.WriteFile("data/MapInfos.json","""[null,{"id":1,"name":"Ponte"}]""");
        w.WriteFile("js/plugins.js","""var $plugins=[{"name":"Alpha_ABSZ","status":true,"parameters":{"noProjectilesPassRegionIds:intA":"[254]","regionFontSize":"20"}},{"name":"Lighting","status":true,"parameters":{"nested:struct":"{\"Regions:arraynum\":\"[\\\"15\\\"]\"}"}},{"name":"Community_Lighting_MZ","status":true,"parameters":{}},{"name":"OcRam_Core","status":false,"parameters":{"Region passabilities":"true","Block ALL":"49"}}];""");
        var cells=new JsonArray(Enumerable.Repeat(0,12).Select(n=>(JsonNode?)JsonValue.Create(n)).ToArray());cells[10]=232;cells[11]=232;
        w.WriteFile("data/Map001.json",new JsonObject{["width"]=2,["height"]=1,["data"]=cells,["encounterList"]=JsonNode.Parse("""[{"troopId":3,"regionSet":[0,8]},{"troopId":4,"regionSet":[]}]"""),["events"]=JsonNode.Parse("""[null,{"id":1,"pages":[{"list":[{"code":357,"parameters":["Community_Lighting_MZ","tileLight","",{"tileType":"region","id":"7"}]}]}]}]""")}.ToJsonString());
        w.WriteFile("data/Skills.json","""[null,{"id":1,"name":"Freccia","note":"noPassRegions: [14]"}]""");
        w.WriteFile("data/FusionArenas.json","""{"arenas":{"ponte":{"placements":[{"regionId":232}]}}}""");
        var catalog=await service.LoadAsync(w.RootPath);Assert.Equal(256,catalog["regions"]!.AsArray().Count);Assert.True(catalog["editable"]!.GetValue<bool>());
        Assert.Equal(2,Region(catalog,232)["maps"]![0]!["cells"]!.GetValue<int>());Assert.Equal("Ponte",Region(catalog,232)["maps"]![0]!["name"]!.GetValue<string>());
        foreach(var id in new[]{7,8,14,15,49,232,254})Assert.NotEmpty(Region(catalog,id)["consumers"]!.AsArray());
        Assert.Empty(Region(catalog,20)["consumers"]!.AsArray());Assert.Empty(Region(catalog,1)["consumers"]!.AsArray());Assert.False(Region(catalog,49)["consumers"]![0]!["enabled"]!.GetValue<bool>());
        Assert.False(File.Exists(Path.Combine(w.RootPath,RegionRegistryService.RelativePath)));
    }
    [Fact]
    public async Task SavingLegacyRegistryPreservesUnknownMetadataAndNativeFilesAndDetectsStaleEditors()
    {
        using var w=new TestWorkspace();var service=Service(w);
        w.WriteFile(RegionRegistryService.RelativePath,"""{"232":{"name":"Spawn","category":"Arena","owner":"Team","reserved":true,"future":{"keep":42}},"254":{"name":"Muro"}}""");
        var native=w.WriteFile("data/Map001.json","""{"width":1,"height":1,"data":[1,2,3,4,0,232]}""");var before=File.ReadAllBytes(native);
        var a=await service.LoadAsync(w.RootPath);var b=await service.LoadAsync(w.RootPath);var saved=await service.SaveAsync(w.RootPath,Edit(a));
        Assert.Equal("#4AC2E8",Region(saved,232)["color"]!.GetValue<string>());Assert.True(Region(saved,232)["reserved"]!.GetValue<bool>());Assert.Equal(2,Region(saved,232)["systems"]!.AsArray().Count);
        var data=JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,RegionRegistryService.RelativePath)))!;Assert.Equal(42,data["232"]!["future"]!["keep"]!.GetValue<int>());Assert.Equal("Muro",data["254"]!["name"]!.GetValue<string>());
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.SaveAsync(w.RootPath,Edit(b,9)));Assert.Equal(before,File.ReadAllBytes(native));
        var removed=await service.SaveAsync(w.RootPath,Edit(saved),remove:true);Assert.False(Region(removed,232)["registered"]!.GetValue<bool>());Assert.Single(Region(removed,232)["maps"]!.AsArray());Assert.Equal(before,File.ReadAllBytes(native));
    }
    [Theory]
    [InlineData("{broken")]
    [InlineData("{\"1\":{},\"1\":{}}")]
    [InlineData("{\"01\":{}}")]
    [InlineData("{\"256\":{}}")]
    [InlineData("{\"1\":{\"color\":\"red\"}}")]
    public async Task InvalidRegistryRemainsIntactAndReadOnly(string content)
    {
        using var w=new TestWorkspace();var service=Service(w);var path=w.WriteFile(RegionRegistryService.RelativePath,content);
        var catalog=await service.LoadAsync(w.RootPath);Assert.False(catalog["editable"]!.GetValue<bool>());Assert.NotEmpty(catalog["warnings"]!.AsArray());
        await Assert.ThrowsAnyAsync<JsonException>(()=>service.SaveAsync(w.RootPath,Edit(catalog)));Assert.Equal(content,File.ReadAllText(path));
    }
    [Fact]
    public async Task TwoConcurrentCreatesCannotSilentlyOverwriteEachOther()
    {
        using var w=new TestWorkspace();var service=Service(w);var catalog=await service.LoadAsync(w.RootPath);
        var attempts=await Task.WhenAll(new[]{1,2}.Select(async id=>{try{await service.SaveAsync(w.RootPath,Edit(catalog,id));return true;}catch(Exception e)when(e is ProjectWriteException or InvalidOperationException){return false;}}));
        Assert.Single(attempts.Where(v=>v));Assert.Single(JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,RegionRegistryService.RelativePath)))!.AsObject());
    }
    [Fact]
    public async Task ZeroAndUnboundedFieldsAreRejectedWithoutCreatingARegistry()
    {
        using var w=new TestWorkspace();var service=Service(w);var catalog=await service.LoadAsync(w.RootPath);
        await Assert.ThrowsAsync<JsonException>(()=>service.SaveAsync(w.RootPath,Edit(catalog,0)));
        var edit=Edit(catalog);edit["description"]=new string('x',2001);await Assert.ThrowsAsync<JsonException>(()=>service.SaveAsync(w.RootPath,edit));
        Assert.False(File.Exists(Path.Combine(w.RootPath,RegionRegistryService.RelativePath)));
    }
}
