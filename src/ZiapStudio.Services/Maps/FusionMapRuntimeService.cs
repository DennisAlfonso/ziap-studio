using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Services.Lighting;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

public sealed record FusionMapCell(int X, int Y, int Layer, int TilesetId, int TileId);

/// <summary>First-tranche compiler and installer. Never writes native map/event data.</summary>
public sealed class FusionMapRuntimeService(FileSystemService files, ProjectWriteCoordinator coordinator,MapDrawingSafetyGuard? safety=null)
{
    private readonly MapDrawingSafetyGuard _safety=safety??new(coordinator:coordinator);
    public const string Schema = "fusion.maps/v1";
    public const string DataPath = "data/fusion/maps.json";
    public const string PluginName = "zenkaiDevPlugins/ZDP_FusionMaps";
    public const string AssetsPluginName = "zenkaiDevPlugins/ZDP_FusionMapAssets";
    public static string GeometryHash(JsonObject map, int tileSize) => Hash(JsonSerializer.SerializeToUtf8Bytes(new JsonArray(
        map["width"]!.DeepClone(), map["height"]!.DeepClone(), map["scrollType"]?.DeepClone() ?? JsonValue.Create(0),
        map["tilesetId"]!.DeepClone(), JsonValue.Create(tileSize), new JsonArray(map["data"]!.AsArray()
            .Take(map["width"]!.GetValue<int>()*map["height"]!.GetValue<int>()*4).Select(n=>n!.DeepClone()).ToArray()))));
    public static string SourceHash(JsonObject tileset) => Hash(JsonSerializer.SerializeToUtf8Bytes(new JsonArray(
        tileset["id"]!.DeepClone(),tileset["tilesetNames"]!.DeepClone(),tileset["flags"]!.DeepClone())));

    public static JsonObject Compile(JsonObject map, JsonArray tilesets, int tileSize, IReadOnlyList<FusionMapCell> cells)
    {
        var width=map["width"]?.GetValue<int>() ?? 0; var height=map["height"]?.GetValue<int>() ?? 0;
        var baseId=map["tilesetId"]?.GetValue<int>() ?? 0;
        if (width is < 1 or > 256 || height is < 1 or > 256 || tileSize != 48 ||
            map["data"] is not JsonArray data || data.Count != width*height*6 || data.Any(n=>n is null || n.GetValue<int>() is < 0 or > 8191) ||
            cells.Count > width*height*4) throw new JsonException("Mappa nativa non valida per la tranche tecnica a 48 px.");
        var used=new HashSet<int> {baseId}; var occupied=new HashSet<(int,int,int)>();
        foreach (var c in cells)
        {
            if(c.X<0||c.Y<0||c.X>=width||c.Y>=height||c.Layer is <0 or >3||c.TileId is <0 or >8191||
                c.TilesetId is <1 or >9999||!occupied.Add((c.X,c.Y,c.Layer))) throw new JsonException("Cella fuori mappa, duplicata o non valida.");
            if(c.TileId==0) continue;
            used.Add(c.TilesetId);
            var source=Source(tilesets,c.TilesetId); var slot=TileSlot(c.TileId);
            var label=$"Tileset {c.TilesetId} «{source["name"]?.GetValue<string>()??"senza nome"}», tile {c.TileId}";
            if(slot<0)throw new JsonException(label+": ID non appartenente a un foglio MZ supportato.");
            if(string.IsNullOrEmpty(source["tilesetNames"]![slot]!.GetValue<string>()))throw new JsonException(label+$": foglio {new[]{"A1","A2","A3","A4","A5","B","C","D","E"}[slot]} non assegnato nel tileset.");
            var flags=source["flags"]!.AsArray();
            // MZ uses bitwise flags: missing/null entries have the same effect as zero.
            // Preserve the original sparse array for source fingerprints and never rewrite Tilesets.json.
            if(c.TileId<flags.Count&&flags[c.TileId] is{} flag&&
                (flag is not JsonValue value||!value.TryGetValue<int>(out var bits)||bits is <0 or >65535))
                throw new JsonException(label+": proprietà non valida; atteso un intero da 0 a 65535.");
            if(c.TileId>=2048)
            {
                var kind=(c.TileId-2048)/48; var shape=(c.TileId-2048)%48;
                var wall=c.TileId is >=4352 and <5888 || c.TileId>=5888 && kind/8%2==1;
                var waterfall=c.TileId<2816 && kind>=4 && kind%2==1;
                if(shape>=(waterfall?4:wall?16:48)) throw new JsonException("Forma autotile non valida.");
            }
        }
        if(used.Count>64) throw new JsonException("Massimo 64 tileset per mappa nella tranche tecnica.");
        var hashes=new JsonObject();
        foreach(var id in used.Order()) hashes[id.ToString()]=SourceHash(Source(tilesets,id));
        return new() {
            ["width"]=width,["height"]=height,["tileSize"]=tileSize,["baseTilesetId"]=baseId,["geometryHash"]=GeometryHash(map,tileSize),
            ["sourceHashes"]=hashes,
            ["cells"]=new JsonArray(cells.OrderBy(c=>c.Layer).ThenBy(c=>c.Y).ThenBy(c=>c.X).Select(c=>(JsonNode?)new JsonArray(c.X,c.Y,c.Layer,c.TilesetId,c.TileId)).ToArray())
        };
    }
    public async Task PublishAsync(string projectRoot, int mapId, IReadOnlyList<FusionMapCell> cells, byte[] pluginSource,
        string? expectedRuntimeHash=null,bool verifyRuntimeHash=false,JsonObject? expectedEntry=null,
        IReadOnlyDictionary<string,JsonObject>? pending=null)
    {
        _safety.AssertEditable();
        if(mapId is <1 or >9999) throw new ArgumentOutOfRangeException(nameof(mapId));
        if(!Encoding.UTF8.GetString(pluginSource).Contains("const SCHEMA = '"+Schema+"'",StringComparison.Ordinal)) throw new JsonException("Sorgente runtime mappe non valida.");
        var sources=new Dictionary<string,byte[]>();
        async Task<byte[]> Read(string relative) { var bytes=await files.ReadAllBytesAsync(Path.Combine(projectRoot,relative));sources.Add(relative,bytes);return bytes; }
        var map=JsonNode.Parse(await Read($"data/Map{mapId:000}.json"))!.AsObject();
        var system=JsonNode.Parse(await Read("data/System.json"))!;
        var tilesets=JsonNode.Parse(await Read("data/Tilesets.json"))!.AsArray();
        var compiled=Compile(map,tilesets,system["tileSize"]?.GetValue<int>()??48,cells);
        if(expectedEntry is not null&&(expectedEntry["geometryHash"]?.GetValue<string>()!=compiled["geometryHash"]!.GetValue<string>()||
            !JsonNode.DeepEquals(expectedEntry["sourceHashes"],compiled["sourceHashes"])))throw new IOException("Mappa o tileset cambiati durante la pubblicazione. Bozza conservata.");
        var dataPath=Path.Combine(projectRoot,DataPath);
        var previous=files.FileExists(dataPath)?await files.ReadAllBytesAsync(dataPath):null;
        if(verifyRuntimeHash&&(previous is null?null:Hash(previous))!=expectedRuntimeHash)throw new ExternalDocumentModificationException("Le mappe pubblicate sono cambiate fuori da questa sessione.");
        var database=previous is null ? new JsonObject {["schema"]=Schema,["maps"]=new JsonObject()} : JsonNode.Parse(previous)!.AsObject();
        if(database["schema"]?.GetValue<string>()!=Schema||database["maps"] is not JsonObject maps) throw new JsonException("Database mappe esistente non compatibile.");
        maps[mapId.ToString()]=compiled;
        // Entries published later in this same run replace their stale versions now.
        foreach(var (id,entry) in pending??new Dictionary<string,JsonObject>())
            if(maps.ContainsKey(id)&&id!=mapId.ToString())maps[id]=entry.DeepClone();
        var stale=maps.Where(p=>(p.Value!["sourceHashes"] as JsonObject??[]).Any(s=>!string.Equals(s.Value!.GetValue<string>(),
            SourceHash(Source(tilesets,int.Parse(s.Key))),StringComparison.OrdinalIgnoreCase))).Select(p=>$"Map{int.Parse(p.Key):000}").ToArray();
        if(stale.Length>0)throw new JsonException($"Un tileset è cambiato anche per {string.Join(", ",stale)}: apri queste mappe in Disegno, riallineale, salva e applica di nuovo.");
        var assets=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var entry in maps.Select(p=>p.Value!.AsObject()))
            foreach(var id in entry["sourceHashes"]!.AsObject().Select(p=>int.Parse(p.Key)))
            {
                var definition=Source(tilesets,id);
                if(!string.Equals(entry["sourceHashes"]![id.ToString()]!.GetValue<string>(),SourceHash(definition),StringComparison.OrdinalIgnoreCase)) throw new JsonException("Tileset cambiato: ripubblica prima tutte le mappe interessate.");
                foreach(var name in definition["tilesetNames"]!.AsArray().Select(n=>n!.GetValue<string>()).Where(n=>n.Length>0)) assets.Add("img/tilesets/"+name);
            }
        var registryBytes=await Read("js/plugins.js");var registry=Encoding.UTF8.GetString(registryBytes);
        var start=registry.IndexOf('[',registry.IndexOf("var $plugins",StringComparison.Ordinal));var end=registry.LastIndexOf(']');
        if(start<0||end<start)throw new JsonException("Registry plugin non valido.");
        var original=Encoding.UTF8.GetBytes(registry[start..(end+1)]);var plugins=JsonNode.Parse(original)!.AsArray();
        foreach(var name in new[]{AssetsPluginName,PluginName})
        {
            var entries=plugins.OfType<JsonObject>().Where(p=>p["name"]?.GetValue<string>()==name).ToArray();
            if(entries.Length>1)throw new JsonException("Plugin mappe duplicato.");
            var entry=entries.SingleOrDefault()??new JsonObject{["name"]=name,["parameters"]=new JsonObject()};
            if(entries.Length==1)plugins.Remove(entry);
            entry["status"]=true;entry["description"]="[ZIAP 0.1.2] Mappe con più tileset";plugins.Add(entry);
        }
        var patched=LightingJsonPatcher.Apply(original,plugins);
        var next=Encoding.UTF8.GetBytes(registry[..start]+Encoding.UTF8.GetString(patched)+registry[(end+1)..]);
        if(!next.SequenceEqual(registryBytes)&&coordinator.SafetyState==ProjectSafetyState.ProtectedCoexistence)
            throw new ProjectWriteException(ProjectWriteFailure.RpgMakerActive,"Chiudi RPG Maker prima di installare o riordinare il bridge mappe.");
        // Keep previous asset declarations too: a failed later CAS must never prune
        // materials still required by the previously published map generation.
        var assetsRelative="js/plugins/"+AssetsPluginName+".js";
        var oldAssets=files.FileExists(Path.Combine(projectRoot,assetsRelative))?await Read(assetsRelative):null;
        if(oldAssets is not null)
            foreach(Match match in Regex.Matches(Encoding.UTF8.GetString(oldAssets),@"(?m)^ \* @requiredAssets (img/tilesets/[^\r\n]+)$")) assets.Add(match.Groups[1].Value);
        foreach(var (relative,bytes) in sources)
            if(Hash(await files.ReadAllBytesAsync(Path.Combine(projectRoot,relative)))!=Hash(bytes)) throw new IOException("Sorgente cambiata durante la pubblicazione: "+relative);
        // Dependencies and asset keep-list exist before enabling the bridge in the registry.
        await Write(projectRoot,"js/plugins/"+PluginName+".js",pluginSource,false);
        await coordinator.WriteAsync(new(){ProjectRoot=projectRoot,TargetPath=Path.Combine(projectRoot,assetsRelative),Operation=oldAssets is null?ProjectWriteOperation.CreateNew:ProjectWriteOperation.ReplaceExisting,
            BeforeCommitCheck=_safety.AssertEditable,
            ExpectedContentHash=oldAssets is null?null:Hash(oldAssets),Contents=Encoding.UTF8.GetBytes("/*:\n * @target MZ\n * @plugindesc [ZIAP] Materiali delle mappe Fusion\n"+string.Join("\n",assets.Select(a=>" * @requiredAssets "+a))+"\n */\n"),ValidateJson=false});
        await coordinator.WriteAsync(new(){ProjectRoot=projectRoot,TargetPath=dataPath,Operation=previous is null?ProjectWriteOperation.CreateNew:ProjectWriteOperation.ReplaceExisting,
            BeforeCommitCheck=_safety.AssertEditable,
            ExpectedContentHash=previous is null?null:Hash(previous),Contents=JsonSerializer.SerializeToUtf8Bytes(database,new JsonSerializerOptions{WriteIndented=true})});
        if(!next.SequenceEqual(registryBytes))await coordinator.WriteAsync(new(){ProjectRoot=projectRoot,TargetPath=Path.Combine(projectRoot,"js/plugins.js"),Operation=ProjectWriteOperation.ReplaceExisting,
            BeforeCommitCheck=_safety.AssertEditable,
            ExpectedContentHash=Hash(registryBytes),Contents=next,ValidateJson=false});
    }
    private async Task Write(string root,string relative,byte[] bytes,bool json)
    {
        var path=Path.Combine(root,relative);var old=files.FileExists(path)?await files.ReadAllBytesAsync(path):null;
        if(old is not null&&old.SequenceEqual(bytes))return;
        await coordinator.WriteAsync(new(){ProjectRoot=root,TargetPath=path,Operation=old is null?ProjectWriteOperation.CreateNew:ProjectWriteOperation.ReplaceExisting,
            BeforeCommitCheck=_safety.AssertEditable,
            ExpectedContentHash=old is null?null:Hash(old),Contents=bytes,ValidateJson=json});
    }
    private static JsonObject Source(JsonArray tilesets,int id)
    {
        if(id<=0||id>=tilesets.Count||tilesets[id] is not JsonObject s||s["id"]?.GetValue<int>()!=id||s["tilesetNames"] is not JsonArray {Count:9} names||s["flags"] is not JsonArray) throw new JsonException("Tileset mancante o incompleto.");
        foreach(var name in names.Select(n=>n!.GetValue<string>()))if(name.StartsWith('/')||name.Contains('\\')||name.Split('/').Any(s=>s is "." or "..")||Regex.IsMatch(name,@"[:\x00-\x1f]"))throw new JsonException("Percorso tilesheet non valido.");
        return s;
    }
    private static int TileSlot(int id)=>id switch { >0 and <1024=>5+id/256,>=1536 and <1664=>4,>=2048 and <2816=>0,>=2816 and <4352=>1,>=4352 and <5888=>2,>=5888 and <8192=>3,_=>-1};
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
}
