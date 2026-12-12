using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

public sealed class FusionMapRuntimeTests
{
    private sealed class RunningRpgMaker : IRpgMakerProcessProvider { public bool IsRpgMakerRunning()=>true; }
    private static JsonObject Map()=>new(){["width"]=3,["height"]=3,["tilesetId"]=1,["scrollType"]=0,
        ["data"]=new JsonArray(Enumerable.Repeat(0,54).Select(n=>(JsonNode?)JsonValue.Create(n)).ToArray()),
        ["events"]=JsonNode.Parse("[null,{\"id\":1,\"name\":\"keep\",\"future\":true}]")};
    private static JsonArray Tilesets()=>new(null,Source(1),Source(2));
    private static JsonObject Source(int id)=>new(){["id"]=id,["tilesetNames"]=new JsonArray("A1","A2","A3","A4","A5","B","C","D","E"),
        ["flags"]=new JsonArray(Enumerable.Repeat(16,8192).Select(n=>(JsonNode?)JsonValue.Create(n)).ToArray())};
    private static FusionMapCell[] Cells=>[new(0,0,0,1,2816),new(1,0,0,2,2048),new(2,0,2,2,1)];
    private static byte[] Runtime=>File.ReadAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../src/ZiapStudio/Assets/MapRuntime/ZDP_FusionMaps.js")));
    [Fact]
    public void CompilationPreservesEventsAndGeometryIgnoresEventEdits()
    {
        var map=Map();var original=map.ToJsonString();var hash=FusionMapRuntimeService.GeometryHash(map,48);
        var result=FusionMapRuntimeService.Compile(map,Tilesets(),48,Cells);
        Assert.Equal(original,map.ToJsonString());Assert.Equal(2,result["sourceHashes"]!.AsObject().Count);
        map["events"]![1]!["name"]="changed in MZ";Assert.Equal(hash,FusionMapRuntimeService.GeometryHash(map,48));
        map["data"]![45]=17;Assert.Equal(hash,FusionMapRuntimeService.GeometryHash(map,48));
        map["data"]![0]=2816;Assert.NotEqual(hash,FusionMapRuntimeService.GeometryHash(map,48));
        // Cross-language fixture: the JS runtime must accept the compiler's exact hashes.
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"fusion-maps.fixture.json"),new JsonObject{["map"]=Map(),["tilesets"]=Tilesets(),
            ["database"]=new JsonObject{["schema"]=FusionMapRuntimeService.Schema,["maps"]=new JsonObject{["22"]=result}}}.ToJsonString());
    }
    [Fact]
    public void InvalidCoordinatesSlotsShapesAndSourcesAreRejected()
    {
        foreach(var c in new[]{new FusionMapCell(3,0,0,2,1),new(0,0,4,2,1),new(0,0,0,2,1024),new(0,0,0,2,4368),new(0,0,0,2,2292),new(0,0,0,3,1)})
            Assert.Throws<JsonException>(()=>FusionMapRuntimeService.Compile(Map(),Tilesets(),48,[c]));
        Assert.Throws<JsonException>(()=>FusionMapRuntimeService.Compile(Map(),Tilesets(),48,[Cells[0],Cells[0]]));
        Assert.Throws<JsonException>(()=>FusionMapRuntimeService.Compile(Map(),Tilesets(),32,Cells));
        var sources=Tilesets();sources[2]!["tilesetNames"]![0]="../escape";
        Assert.Throws<JsonException>(()=>FusionMapRuntimeService.Compile(Map(),sources,48,Cells));
    }
    [Fact]
    public void SparseAndNullFlagsRetainNativeMzSemanticsWithoutRewritingTheSource()
    {
        var sources=Tilesets();sources[2]!["name"]="Rift";sources[2]!["flags"]=new JsonArray(16);
        var edits=new[]{new FusionMapCell(0,0,2,2,530),new(0,1,2,2,538)};var original=sources.ToJsonString();
        var compiled=FusionMapRuntimeService.Compile(Map(),sources,48,edits);
        Assert.Equal(2,compiled["cells"]!.AsArray().Count);Assert.Equal(original,sources.ToJsonString());
        Assert.Equal(FusionMapRuntimeService.SourceHash(sources[2]!.AsObject()),compiled["sourceHashes"]!["2"]!.GetValue<string>());
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"fusion-maps-sparse.fixture.json"),new JsonObject{["map"]=Map(),["tilesets"]=sources.DeepClone(),
            ["database"]=new JsonObject{["schema"]=FusionMapRuntimeService.Schema,["maps"]=new JsonObject{["22"]=compiled}}}.ToJsonString());
        sources[2]!["flags"]=new JsonArray(16,null);FusionMapRuntimeService.Compile(Map(),sources,48,[new(0,0,2,2,1)]);
        sources[2]!["flags"]=new JsonArray();FusionMapRuntimeService.Compile(Map(),sources,48,edits);
    }
    [Theory]
    [InlineData("-1")][InlineData("65536")][InlineData("1.5")][InlineData("\"16\"")][InlineData("true")]
    public void InvalidExplicitFlagsStillFailWithTileContext(string raw)
    {
        var sources=Tilesets();sources[2]!["name"]="Rift";sources[2]!["flags"]![530]=JsonNode.Parse(raw);
        var error=Assert.Throws<JsonException>(()=>FusionMapRuntimeService.Compile(Map(),sources,48,[new(0,0,2,2,530)]));
        Assert.Contains("Tileset 2 «Rift», tile 530",error.Message);Assert.Contains("proprietà non valida",error.Message);
    }
    [Fact]
    public void UnassignedSheetIsDistinguishedFromMissingFlags()
    {
        var sources=Tilesets();sources[2]!["name"]="Rift";sources[2]!["tilesetNames"]![7]="";sources[2]!["flags"]=new JsonArray(16);
        var error=Assert.Throws<JsonException>(()=>FusionMapRuntimeService.Compile(Map(),sources,48,[new(0,0,2,2,530)]));
        Assert.Contains("Tileset 2 «Rift», tile 530",error.Message);Assert.Contains("foglio D non assegnato",error.Message);
    }
    [Fact]
    public async Task PublicationUsesCoordinatorPreservesRegistryAndNeverWritesNativeMap()
    {
        using var w=new TestWorkspace();var map=Map().ToJsonString();
        w.WriteFile("data/Map022.json",map);w.WriteFile("data/Tilesets.json",Tilesets().ToJsonString());w.WriteFile("data/System.json","{\"tileSize\":48}");
        w.WriteFile("js/plugins.js","// header\nvar $plugins=[{\"name\":\"Existing\",\"status\":true,\"parameters\":{},\"future\":123}];\n// tail");
        var files=new FileSystemService();var coordinator=new ProjectWriteCoordinator(files);coordinator.OpenProject(w.RootPath);
        var service=new FusionMapRuntimeService(files,coordinator);
        await service.PublishAsync(w.RootPath,22,Cells,Runtime);
        var registry=File.ReadAllText(Path.Combine(w.RootPath,"js/plugins.js"));Assert.StartsWith("// header",registry);Assert.EndsWith("// tail",registry);Assert.Contains("\"future\":123",registry);
        Assert.Equal(map,File.ReadAllText(Path.Combine(w.RootPath,"data/Map022.json")));
        Assert.Contains("@requiredAssets img/tilesets/A1",File.ReadAllText(Path.Combine(w.RootPath,"js/plugins/"+FusionMapRuntimeService.AssetsPluginName+".js")));
        await service.PublishAsync(w.RootPath,22,Cells,Runtime);Assert.Equal(registry,File.ReadAllText(Path.Combine(w.RootPath,"js/plugins.js")));
        Assert.Equal(Runtime,File.ReadAllBytes(Path.Combine(w.RootPath,"js/plugins/"+FusionMapRuntimeService.PluginName+".js")));
    }
    [Fact]
    public async Task InstallationWithRpgMakerOpenDoesNotPartiallyWriteDependencies()
    {
        using var w=new TestWorkspace();w.WriteFile("data/Map022.json",Map().ToJsonString());
        w.WriteFile("data/Tilesets.json",Tilesets().ToJsonString());w.WriteFile("data/System.json","{\"tileSize\":48}");w.WriteFile("js/plugins.js","var $plugins=[];");
        var files=new FileSystemService();var coordinator=new ProjectWriteCoordinator(files,processMonitor:new RpgMakerProcessMonitor(new RunningRpgMaker()));coordinator.OpenProject(w.RootPath);
        var error=await Assert.ThrowsAsync<ProjectWriteException>(()=>new FusionMapRuntimeService(files,coordinator).PublishAsync(w.RootPath,22,Cells,Runtime));
        Assert.Equal(ProjectWriteFailure.RpgMakerActive,error.Failure);
        Assert.False(File.Exists(Path.Combine(w.RootPath,FusionMapRuntimeService.DataPath)));
        Assert.False(File.Exists(Path.Combine(w.RootPath,"js/plugins/"+FusionMapRuntimeService.PluginName+".js")));
    }
}
