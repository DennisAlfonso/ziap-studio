using System.Text;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Collisions;
using ZiapStudio.Services.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Tilesets;

namespace ZiapStudio.Services.Tests;

public sealed class TilesetWorkspaceTests
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool Running; public bool IsRpgMakerRunning()=>Running; }
    private static readonly DocumentDescriptor Descriptor=new(){Id=new("tilesets"),DisplayName="Tilesets",Kind=DocumentKind.RpgMakerDatabase,ResourceId=new("rpgmaker://database/tilesets")};
    private static (TilesetWorkspaceService Service,TilesetWorkspaceDocument Document,Maker Maker) Setup(TestWorkspace w)
    {
        w.WriteFile("data/System.json","{\"tileSize\":48}");w.WriteFile("data/MapInfos.json","[null]");
        var flags=new JsonArray(Enumerable.Repeat(0,8192).Select(n=>(JsonNode?)JsonValue.Create(n)).ToArray());flags[0]=16;flags[1]=0x842f;
        w.WriteFile("data/Tilesets.json",new JsonArray(null,new JsonObject{["id"]=1,["name"]="Test",["note"]="keep",["future"]=new JsonObject{["keep"]=true},["flags"]=flags,["tilesetNames"]=new JsonArray("a1","a2","a3","a4","a5","b","c","d","e")}).ToJsonString());
        var f=new FileSystemService();var maker=new Maker();var safety=new MapDrawingSafetyGuard(maker,workspaceName:"Tilesets");
        return(new(f,new AtomicJsonFileWriter(f),safety:safety),new(){Descriptor=Descriptor,ProjectPath=w.RootPath},maker);
    }
    private static JsonObject Profile(string mode="shapes")=>new(){["movement"]=new JsonObject{["mode"]=mode,["shapes"]=mode=="shapes"?new JsonArray(new JsonObject{["type"]="rect",["x"]=12,["y"]=34,["width"]=20,["height"]=8}):new JsonArray()}};
    [Fact]
    public async Task MenuRoutesBeforeGenericDatabase_OpeningDoesNotWrite()
    {
        using var w=new TestWorkspace();var (service,document,_)=Setup(w);var before=Directory.GetFiles(w.RootPath,"*",SearchOption.AllDirectories);
        var provider=new TilesetDocumentProvider(service);Assert.True(provider.CanOpen(Descriptor));Assert.IsType<TilesetWorkspaceDocument>(await provider.OpenAsync(new(){Id="test",Name="Test",Path=w.RootPath,ProjectType=KnownProjectTypes.RpgMakerMz},Descriptor));
        var session=await service.LoadAsync(document);Assert.False(session.NativeDirty);Assert.False(session.PixelDirty);Assert.Equal(before,Directory.GetFiles(w.RootPath,"*",SearchOption.AllDirectories));
    }
    [Fact]
    public async Task NativeEditsPreserveOtherBitsAndUnknownData_OneStrokeUndoRedoAndSave()
    {
        using var w=new TestWorkspace();var(service,document,_)=Setup(w);var s=await service.LoadAsync(document);
        s.ApplyFlags([new(1,1,1,0),new(1,2,1,0)],s.Revision);Assert.Equal(0x842e,TilesetEditSession.Flag(s.Native,1,1));Assert.True(s.NativeDirty);
        Assert.True(s.MoveHistory("native",false));Assert.Equal(0x842f,TilesetEditSession.Flag(s.Native,1,1));Assert.False(s.NativeDirty);
        Assert.True(s.MoveHistory("native",true));await service.SaveAsync(document,s);Assert.False(s.NativeDirty);
        var saved=JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,"data/Tilesets.json")))!;Assert.True(saved[1]!["future"]!["keep"]!.GetValue<bool>());Assert.Equal("keep",saved[1]!["note"]!.GetValue<string>());
        Assert.False(File.Exists(Path.Combine(w.RootPath,TilesetWorkspaceService.RuntimePath)));Assert.True(s.MoveHistory("native",false));Assert.True(s.NativeDirty);
    }
    [Theory]
    [InlineData(1)]
    [InlineData(17)]
    [InlineData(530)]
    public async Task PassageXOnSparseTileset55SavesAndReopensWithoutReformatting(int tile)
    {
        using var w=new TestWorkspace();var(service,document,_)=Setup(w);
        var source="[\r\nnull,"+string.Join(",",Enumerable.Repeat("null",54))+",\r\n"+
            "{\"id\":55,\"name\":\"pirati\",\"flags\":[16],\"note\":\"conserva è <test>\",\"tilesetNames\":[\"a1\",\"a2\",\"a3\",\"a4\",\"a5\",\"b\",\"c\",\"d\",\"e\"],\"future\":{\"keep\":true}}\r\n]\r\n";
        var path=w.WriteFile("data/Tilesets.json",source);var session=await service.LoadAsync(document);
        session.ApplyFlags([new(55,tile,0x1f,0x0f)],session.Revision);Assert.True(session.NativeDirty);
        var recovery=await service.ExportRecoveryAsync(document,session);
        var recovered=JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(w.RootPath,recovery)))!;
        Assert.Equal(15,recovered["native"]![55]!["flags"]![tile]!.GetValue<int>());Assert.True(session.NativeDirty);
        await service.SaveAsync(document,session);
        var expected=source.Replace("\"flags\":[16]","\"flags\":[16,"+string.Join(",",Enumerable.Repeat("0",tile-1).Append("15"))+"]",StringComparison.Ordinal);
        Assert.Equal(expected,await File.ReadAllTextAsync(path));Assert.False(session.NativeDirty);
        var reopened=await service.LoadAsync(document);Assert.Equal(15,TilesetEditSession.Flag(reopened.Native,55,tile));
        Assert.True(session.MoveHistory("native",false));Assert.Equal(0,TilesetEditSession.Flag(session.Native,55,tile));Assert.True(session.NativeDirty);
        await service.SaveAsync(document,session);Assert.False(session.NativeDirty);
    }
    [Fact]
    public async Task PixelInheritanceAndClearStayDistinct_NativeFlagsNeverChange()
    {
        using var w=new TestWorkspace();var(service,document,_)=Setup(w);var s=await service.LoadAsync(document);var native=s.Native.ToJsonString();
        s.ApplyPixel(1,new(){["1"]=Profile()},s.Revision);s.ApplyPixel(1,new(){["2"]=Profile("clear")},s.Revision);
        Assert.True(s.PixelDirty);Assert.False(s.NativeDirty);Assert.Equal(native,s.Native.ToJsonString());
        await service.SaveAsync(document,s);Assert.False(s.PixelDirty);Assert.True(File.Exists(Path.Combine(w.RootPath,TilesetWorkspaceService.DraftPath)));Assert.False(File.Exists(Path.Combine(w.RootPath,TilesetWorkspaceService.RuntimePath)));
        s.ApplyPixel(1,new(){["2"]=null},s.Revision);Assert.Null(s.Pixel["tilesets"]!["1"]!["tiles"]!["2"]);Assert.True(s.MoveHistory("pixel",false));Assert.Equal("clear",s.Pixel["tilesets"]!["1"]!["tiles"]!["2"]!["movement"]!["mode"]!.GetValue<string>());
    }
    [Fact]
    public async Task StaleRevisionMalformedShapeAndWrongTileAreRejectedWithoutPartialMutation()
    {
        using var w=new TestWorkspace();var(service,document,_)=Setup(w);var s=await service.LoadAsync(document);var before=s.Pixel.ToJsonString();
        Assert.Throws<InvalidOperationException>(()=>s.ApplyPixel(1,new(){["1"]=Profile()},99));
        var bad=Profile();bad["movement"]!["shapes"]![0]!["width"]=100;
        Assert.ThrowsAny<Exception>(()=>s.ApplyPixel(1,new(){["1"]=Profile(),["2"]=bad},0));Assert.Equal(before,s.Pixel.ToJsonString());Assert.Equal(0,s.Revision);
        Assert.ThrowsAny<Exception>(()=>s.ApplyPixel(1,new(){["0"]=Profile()},0));Assert.ThrowsAny<Exception>(()=>s.ApplyFlags([new(1,1,0x200,0x200)],0));
    }
    [Fact]
    public async Task ExternalNativeAndDraftChangesAreNeverOverwritten()
    {
        using var w=new TestWorkspace();var(service,document,_)=Setup(w);var s=await service.LoadAsync(document);
        s.ApplyFlags([new(1,1,32,0)],0);File.AppendAllText(Path.Combine(w.RootPath,"data/Tilesets.json")," ");await Assert.ThrowsAsync<ExternalDocumentModificationException>(()=>service.SaveAsync(document,s));Assert.True(s.NativeDirty);
        var copy=await service.ExportRecoveryAsync(document,s);var recovery=JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,copy)))!;Assert.Equal(TilesetEditSession.Flag(s.Native,1,1),recovery["native"]![1]!["flags"]![1]!.GetValue<int>());Assert.True(s.NativeDirty);
        var fresh=await service.LoadAsync(document);fresh.ApplyPixel(1,new(){["1"]=Profile()},0);await service.SaveAsync(document,fresh);
        fresh.ApplyPixel(1,new(){["2"]=Profile()},fresh.Revision);File.AppendAllText(Path.Combine(w.RootPath,TilesetWorkspaceService.DraftPath)," ");await Assert.ThrowsAsync<ExternalDocumentModificationException>(()=>service.SaveAsync(document,fresh));Assert.True(fresh.PixelDirty);
    }
    [Fact]
    public async Task SavingFlagsKeepsPublishedDrawingMapsValid_WithoutChangingCellsOrNativeMaps()
    {
        using var w=new TestWorkspace();var(service,document,_)=Setup(w);var s=await service.LoadAsync(document);
        var entry=new JsonObject{["sourceHashes"]=new JsonObject{["1"]=FusionMapRuntimeService.SourceHash(s.Set(1))},["cells"]=new JsonArray(new JsonArray(1,2,0,1,1)),["geometryHash"]="keep"};
        w.WriteFile(FusionMapRuntimeService.DataPath,new JsonObject{["schema"]="fusion.maps/v1",["maps"]=new JsonObject{["2"]=entry}}.ToJsonString());
        s.ApplyFlags([new(1,1,32,0)],0);await service.SaveAsync(document,s);
        var result=JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,FusionMapRuntimeService.DataPath)))!["maps"]!["2"]!;
        Assert.Equal(FusionMapRuntimeService.SourceHash(s.Set(1)),result["sourceHashes"]!["1"]!.GetValue<string>());Assert.True(JsonNode.DeepEquals(entry["cells"],result["cells"]));Assert.Equal("keep",result["geometryHash"]!.GetValue<string>());
    }
    [Fact]
    public async Task PublicationRequiresCurrentSheetsAndBridge_PreservesLocalMapCollisions()
    {
        using var w=new TestWorkspace();var(service,document,_)=Setup(w);var s=await service.LoadAsync(document);s.ApplyPixel(1,new(){["1"]=Profile()},0);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.PublishAsync(document,s));
        w.WriteFile(CollisionRuntimeService.PluginPath,"// fusion.tileset-collisions/v1");w.WriteFile("js/plugins.js","var $plugins=[{\"name\":\"zenkaiDevPlugins/ZDP_FusionCollisions\",\"status\":true,\"parameters\":{}}];");
        w.WriteFile(CollisionRuntimeService.DataPath,"{\"schema\":\"fusion.collisions/v1\",\"maps\":{},\"future\":123}");
        w.WriteFile(TilesetWorkspaceService.RuntimePath,"{\"schema\":\"fusion.tileset-collisions/v1\",\"tileSize\":48,\"tilesets\":{}}");
        s.RuntimeHash=TilesetWorkspaceService.Hash(File.ReadAllBytes(Path.Combine(w.RootPath,TilesetWorkspaceService.RuntimePath)));await service.PublishAsync(document,s);
        var runtime=JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,TilesetWorkspaceService.RuntimePath)))!.AsObject();TilesetCollisionRules.Validate(runtime,48,true);Assert.Equal(123,JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,CollisionRuntimeService.DataPath)))!["future"]!.GetValue<int>());
        var reopened=await service.LoadAsync(document);Assert.True(JsonNode.DeepEquals(s.Pixel["tilesets"],reopened.Pixel["tilesets"]));
    }
    [Fact]
    public async Task ChangedSheetsRequireExplicitRebaseWithBackup_ChangedTileSizeCannotPublish()
    {
        using var w=new TestWorkspace();var(service,document,_)=Setup(w);var s=await service.LoadAsync(document);s.ApplyPixel(1,new(){["1"]=Profile()},0);await service.SaveAsync(document,s);
        var file=Path.Combine(w.RootPath,"data/Tilesets.json");var native=JsonNode.Parse(File.ReadAllText(file))!;native[1]!["tilesetNames"]![5]="new-b";File.WriteAllText(file,native.ToJsonString());
        var reopened=await service.LoadAsync(document);Assert.Throws<InvalidOperationException>(()=>reopened.ApplyPixel(1,new(){["2"]=Profile()},0));
        var backup=await service.RebasePixelAsync(document,reopened,1);Assert.True(File.Exists(Path.Combine(w.RootPath,backup)));Assert.Equal("b",JsonNode.Parse(File.ReadAllText(Path.Combine(w.RootPath,backup)))!["tilesets"]!["1"]!["sourceNames"]![5]!.GetValue<string>());Assert.True(reopened.PixelDirty);
        reopened.ApplyPixel(1,new(){["2"]=Profile()},reopened.Revision);
        File.WriteAllText(Path.Combine(w.RootPath,"data/System.json"),"{\"tileSize\":64}");await Assert.ThrowsAsync<ExternalDocumentModificationException>(()=>service.SaveAsync(document,reopened));Assert.True(reopened.PixelDirty);
    }
    [Fact]
    public async Task MakerBlocksWritesUntilExplicitValidation()
    {
        using var w=new TestWorkspace();var(service,document,maker)=Setup(w);var s=await service.LoadAsync(document);maker.Running=true;Assert.True(service.Safety.Refresh().Blocked);
        s.ApplyFlags([new(1,1,1,0)],0);await Assert.ThrowsAsync<ProjectWriteException>(()=>service.SaveAsync(document,s));maker.Running=false;Assert.True(service.Safety.Refresh().Blocked);await service.RevalidateAsync(document,s);Assert.False(service.Safety.Refresh().Blocked);await service.SaveAsync(document,s);
    }
}
