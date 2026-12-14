using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

/// <summary>Project-local bookmarks. Reads map geometry but writes only Studio metadata.</summary>
public sealed class MapNavigationService(FileSystemService files, ProjectWriteCoordinator? writes = null)
{
    public const string RelativePath=".ziap/map-navigation.json",Schema="ziap.map-navigation/v1";
    private static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web){WriteIndented=true};
    public async Task<JsonObject> LoadAsync(string root)
    {
        JsonObject saved=new(){["schema"]=Schema,["bookmarks"]=new JsonArray()};string? hash=null;var warnings=new JsonArray();var editable=true;
        try{(saved,hash)=await ReadAsync(root);}catch(Exception e)when(e is JsonException or InvalidOperationException){editable=false;warnings.Add("Segnalibri non modificabili: "+e.Message+" Il file è stato conservato.");}
        var maps=new JsonArray();
        var infos=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(root,"data/MapInfos.json")))!.AsArray();
        foreach(var info in infos.OfType<JsonObject>())
        {
            var id=info["id"]!.GetValue<int>();if(id is <1 or >9999)continue;var geometry=await Geometry(root,id);
            maps.Add(new JsonObject{["id"]=id,["name"]=info["name"]?.DeepClone()??JsonValue.Create($"Mappa {id}"),["width"]=geometry.Width,["height"]=geometry.Height,["available"]=geometry.Width>0&&geometry.Height>0});
        }
        var bookmarks=saved["bookmarks"]!.DeepClone().AsArray();
        foreach(var b in bookmarks.OfType<JsonObject>())
        {
            var map=maps.OfType<JsonObject>().FirstOrDefault(m=>Int(m,"id")==Int(b,"mapId"));var valid=map?["available"]?.GetValue<bool>()==true&&Int(b,"x")<Int(map,"width")&&Int(b,"y")<Int(map,"height");
            b["available"]=valid;b["mapName"]=map?["name"]?.DeepClone()??JsonValue.Create($"Mappa {Int(b,"mapId")}");
            b["issue"]=!valid?"Mappa non disponibile o punto fuori dai limiti. Puoi aggiornarlo al punto attuale.":
                b["width"] is not null&&(Int(b,"width")!=Int(map!,"width")||Int(b,"height")!=Int(map!,"height"))?"Dimensioni mappa cambiate: verifica il punto.":null;
        }
        var system=JsonNode.Parse(await files.ReadAllTextAsync(Path.Combine(root,"data/System.json")))!.AsObject();var advanced=system["advanced"] as JsonObject;
        return new(){["hash"]=hash,["editable"]=editable,["bookmarks"]=bookmarks,["maps"]=maps,["warnings"]=warnings,
            ["screen"]=new JsonObject{["width"]=Positive(advanced,"screenWidth",816),["height"]=Positive(advanced,"screenHeight",624),["tileSize"]=Positive(system,"tileSize",48)},["path"]=RelativePath};
    }
    public async Task<JsonObject> SaveAsync(string root,JsonObject request,bool remove=false)
    {
        var(data,hash)=await ReadAsync(root);
        if(!request.ContainsKey("hash")||request["hash"]?.GetValue<string>()!=hash)throw new InvalidOperationException("Segnalibri cambiati in un altro editor. Ricarica l’elenco; i campi digitati restano disponibili.");
        var entries=data["bookmarks"]!.AsArray();var id=request["id"]?.GetValue<string>();var old=entries.OfType<JsonObject>().FirstOrDefault(b=>b["id"]?.GetValue<string>()==id);
        if(!string.IsNullOrEmpty(id)&&old is null)throw new InvalidOperationException("Segnalibro non più disponibile. Ricarica l’elenco.");
        if(remove){if(old is null)throw new InvalidOperationException("Segnalibro non trovato.");entries.Remove(old);}
        else
        {
            if(old is null&&entries.Count>=500)throw new InvalidOperationException("Limite di 500 segnalibri raggiunto.");
            var mapId=Int(request,"mapId");var x=Int(request,"x");var y=Int(request,"y");var zoom=request["zoom"]?.GetValue<double>()??1;
            if(mapId is <1 or >9999||x<0||y<0||!double.IsFinite(zoom)||zoom is <.04 or >24)throw new JsonException("Punto o zoom non valido.");
            var geometry=await Geometry(root,mapId);var same=old is not null&&Int(old,"mapId")==mapId&&Int(old,"x")==x&&Int(old,"y")==y;
            if(!same&&(geometry.Width<=0||x>=geometry.Width||y>=geometry.Height))throw new InvalidOperationException("Il punto è fuori dalla mappa o la mappa non è disponibile.");
            var entry=old??new JsonObject{["id"]=Guid.NewGuid().ToString("N")};entry["name"]=Text(request,"name",100,true);entry["category"]=Text(request,"category",80);entry["note"]=Text(request,"note",1000);
            entry["mapId"]=mapId;entry["x"]=x;entry["y"]=y;entry["zoom"]=zoom;
            if(geometry.Width>0&&geometry.Height>0){entry["width"]=geometry.Width;entry["height"]=geometry.Height;}
            if(old is null)entries.Add(entry);
        }
        Validate(data);var bytes=JsonSerializer.SerializeToUtf8Bytes(data,Options);if(bytes.Length>1024*1024)throw new JsonException("File dei segnalibri troppo grande.");
        var coordinator=writes??new ProjectWriteCoordinator(files);if(writes is null)coordinator.OpenProject(root);
        await coordinator.WriteAsync(new(){ProjectRoot=root,TargetPath=Path.Combine(root,RelativePath),Contents=bytes,ValidateJson=true,ExpectedContentHash=hash,Operation=hash is null?ProjectWriteOperation.CreateNew:ProjectWriteOperation.ReplaceExisting});
        return await LoadAsync(root);
    }
    private async Task<(JsonObject Data,string? Hash)> ReadAsync(string root)
    {
        var path=Path.Combine(root,RelativePath);if(!files.FileExists(path))return(new(){["schema"]=Schema,["bookmarks"]=new JsonArray()},null);
        if(files.GetFileLength(path)>1024*1024)throw new JsonException("File dei segnalibri troppo grande.");
        var bytes=await files.ReadAllBytesAsync(path);var data=JsonNode.Parse(bytes)?.AsObject()??throw new JsonException("File dei segnalibri non valido.");Validate(data);return(data,Convert.ToHexString(SHA256.HashData(bytes)));
    }
    private static void Validate(JsonObject data)
    {
        if(data["schema"]?.GetValue<string>()!=Schema||data["bookmarks"] is not JsonArray{Count:<=500} entries)throw new JsonException("Formato dei segnalibri non valido.");
        var ids=new HashSet<string>();foreach(var value in entries)
        {
            if(value is not JsonObject b||b["id"]?.GetValue<string>() is not{} id||!Guid.TryParse(id,out _)||!ids.Add(id))throw new JsonException("ID segnalibro non valido o duplicato.");
            Text(b,"name",100,true);Text(b,"category",80);Text(b,"note",1000);
            var zoom=b["zoom"]?.GetValue<double>()??1;if(Int(b,"mapId") is <1 or >9999||Int(b,"x")<0||Int(b,"y")<0||!double.IsFinite(zoom)||zoom is <.04 or >24)throw new JsonException("Posizione del segnalibro non valida.");
        }
    }
    private async Task<(int Width,int Height)> Geometry(string root,int id)
    {
        var path=Path.Combine(root,$"data/Map{id:000}.json");if(!files.FileExists(path))return(0,0);
        try{if(files.GetFileLength(path)>64*1024*1024)return(0,0);var map=JsonNode.Parse(await files.ReadAllBytesAsync(path))!.AsObject();var w=Int(map,"width");var h=Int(map,"height");return w is >0 and <=9999&&h is >0 and <=9999?(w,h):(0,0);}
        catch(Exception e)when(e is JsonException or InvalidOperationException or IOException){return(0,0);}
    }
    private static int Int(JsonObject b,string key)=>b[key] is JsonValue v&&v.TryGetValue<int>(out var n)?n:throw new JsonException($"Campo {key} non valido.");
    private static int Positive(JsonObject? b,string key,int fallback)=>b?[key] is JsonValue v&&v.TryGetValue<int>(out var n)&&n is >0 and <=16384?n:fallback;
    private static string Text(JsonObject b,string key,int max,bool required=false)
    {
        var text=b[key]?.GetValue<string>()?.Trim()??"";
        if(text.Length>max||required&&text.Length==0||text.Any(c=>char.IsControl(c)&&!(key=="note"&&c is '\n' or '\r' or '\t')))throw new JsonException($"Campo {key} non valido (massimo {max} caratteri).");
        return text;
    }
}
