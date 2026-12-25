using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;

namespace ZiapStudio.Services.Maps;

/// <summary>Host-owned sparse edits and per-map history. A stroke and its autotile neighbours are one operation.</summary>
public sealed class MapDrawingSession(JsonObject root,string? draftHash,string? runtimeHash,MapDrawingSafetyGuard? safety=null)
{
    public const string Schema="ziap.maps-draft/v1",RelativePath=".ziap/maps.draft.json";
    private readonly Dictionary<int,MapState> _maps=[];
    public MapDrawingSafetyGuard Safety {get;}=safety??new();
    public Dictionary<string,string> SafetyFiles {get;}=[];
    public JsonObject? SourceSystem {get;set;}
    public JsonObject Working {get;}=root;
    public string? DraftHash {get;private set;}=draftHash;
    public string? RuntimeHash {get;set;}=runtimeHash;
    private JsonObject _appliedMaps = new();
    private string? _appliedError;
    public void CaptureApplied(byte[]? bytes)
    {
        _appliedMaps=new();_appliedError=null;
        if(bytes is null)return;
        try
        {
            var data=JsonNode.Parse(bytes)!.AsObject();
            if(data["schema"]?.GetValue<string>()!=FusionMapRuntimeService.Schema||data["maps"] is not JsonObject maps)throw new System.Text.Json.JsonException("Formato non valido.");
            if(maps.Any(p=>!int.TryParse(p.Key,out var id)||id is <1 or >9999||p.Value is not JsonObject))throw new System.Text.Json.JsonException("Indice delle mappe applicate non valido.");
            _appliedMaps=maps.DeepClone().AsObject();
        }
        catch(Exception e)when(e is System.Text.Json.JsonException or InvalidOperationException)
        {_appliedError="Confronto Applicato non disponibile: "+e.Message;}
    }
    public MapDrawingComparison Comparison(int id,JsonArray tilesets,int tileSize)
    {
        if(_appliedError is not null)return new(null,false,_appliedError);
        if(_appliedMaps[id.ToString()] is not{} stored)return new(null,false);
        try
        {
            var entry=stored.AsObject();var compiled=FusionMapRuntimeService.Compile(Native(id),tilesets,tileSize,ReadCells(entry));
            if(new[]{"width","height","tileSize","baseTilesetId","geometryHash","sourceHashes"}.Any(key=>!JsonNode.DeepEquals(entry[key],compiled[key])))throw new InvalidOperationException("Mappa o tileset diversi dalle sorgenti applicate.");
            return new(entry.DeepClone().AsObject(),true);
        }
        catch(Exception e)when(e is System.Text.Json.JsonException or InvalidOperationException or NullReferenceException or ArgumentException or FormatException)
        {return new(null,true,"Confronto Applicato non disponibile: "+e.Message);}
    }
    public int Revision {get;private set;}
    public bool Saving {get;set;}
    public bool IsDirty=>_maps.Values.Any(m=>m.CurrentJson!=m.Saved);
    public bool CanUndo(int id)=>!Saving&&Safety.CanEditCached&&_maps.TryGetValue(id,out var m)&&m.Error is null&&m.Cursor>0;
    public bool CanRedo(int id)=>!Saving&&Safety.CanEditCached&&_maps.TryGetValue(id,out var m)&&m.Error is null&&m.Cursor<m.History.Count;
    public string? Error(int id)=>_maps.GetValueOrDefault(id)?.Error;
    public JsonObject Entry(int id)=>_maps[id].Entry;
    public JsonObject Native(int id)=>_maps[id].Native;
    public IReadOnlyCollection<int> LoadedMaps=>_maps.Keys;
    public void Open(int id,JsonObject native,JsonArray tilesets,int tileSize)
    {
        if(_maps.TryGetValue(id,out var previous))
        {
            var moved=Changes(previous.Entry,native,tilesets,tileSize);
            if(moved is not null&&previous.Cells.Count>0)previous.Error=StaleMessage(moved);
            else
            {
                previous.Native=native;previous.Error=null;
                if(moved is not null){previous.Entry=FusionMapRuntimeService.Compile(native,tilesets,tileSize,[]);Working["maps"]![id.ToString()]=previous.Entry.DeepClone();}
            }
            return;
        }
        var stored=Working["maps"]?[id.ToString()] as JsonObject;
        // An applied map missing from the draft only matters when its sources moved on.
        if(stored is null&&_appliedMaps[id.ToString()] is JsonObject applied&&Changes(applied,native,tilesets,tileSize) is not null)stored=applied;
        var cells=stored is null?[]:ReadCells(stored);
        var changes=stored is null?null:Changes(stored,native,tilesets,tileSize);
        // Nothing drawn: there is no work to protect, follow the current sources.
        if(changes is not null&&cells.Length==0){Working["maps"]![id.ToString()]=FusionMapRuntimeService.Compile(native,tilesets,tileSize,[]);changes=null;}
        var entry=changes is null?FusionMapRuntimeService.Compile(native,tilesets,tileSize,cells):stored!.DeepClone().AsObject();
        var error=changes is null?null:StaleMessage(changes);
        // While blocked the map may have shrunk: keep every cell under a unique key until it is realigned.
        var keyed=changes is null?cells.ToDictionary(c=>Index(native,c),c=>c):cells.Select((c,i)=>(c,i)).ToDictionary(p=>p.i,p=>p.c);
        _maps.Add(id,new(native,entry,entry.ToJsonString(),keyed,error,stored is not null));
    }
    private static string StaleMessage(string changes)=>$"Fuori da Disegno {changes}. Il tuo disegno è conservato: riallinealo alle sorgenti attuali oppure scartalo.";
    /// <summary>What changed since the entry was drawn, in words; null when its sources are the same.</summary>
    public static string? Changes(JsonObject entry,JsonObject native,JsonArray tilesets,int tileSize)
    {
        var changes=new List<string>();
        if(entry["geometryHash"]?.GetValue<string>()!=FusionMapRuntimeService.GeometryHash(native,tileSize))changes.Add("la mappa è stata modificata (tile, dimensioni o tileset)");
        foreach(var (id,hash) in entry["sourceHashes"] as JsonObject??[])
        {
            var tileset=tilesets.OfType<JsonObject>().FirstOrDefault(t=>t["id"]?.GetValue<int>().ToString()==id);
            if(tileset is null)changes.Add($"il tileset {id} non esiste più");
            else if(!string.Equals(hash?.GetValue<string>(),FusionMapRuntimeService.SourceHash(tileset),StringComparison.OrdinalIgnoreCase))
                changes.Add($"il tileset {id} «{tileset["name"]?.GetValue<string>()}» è cambiato (immagini o proprietà)");
        }
        return changes.Count==0?null:string.Join(" e ",changes);
    }
    /// <summary>
    /// Rebuilds a blocked map on the current sources, keeping the drawn tiles or dropping them.
    /// Tiles that no longer fit the map or its tileset cannot be kept; their number is returned.
    /// </summary>
    public int Realign(int id,JsonObject native,JsonArray tilesets,int tileSize,bool keep)
    {
        Safety.AssertEditable();
        if(Saving||!_maps.TryGetValue(id,out var m)||m.Error is null)throw new InvalidOperationException("Questa mappa non è bloccata.");
        var next=new Dictionary<int,FusionMapCell>();var dropped=0;
        var width=native["width"]!.GetValue<int>();var height=native["height"]!.GetValue<int>();var baseId=native["tilesetId"]!.GetValue<int>();
        foreach(var cell in keep?m.Cells.Values.ToArray():[])
        {
            var source=cell.TileId==0?cell with{TilesetId=baseId}:cell;
            if(source.X>=width||source.Y>=height){dropped++;continue;}
            try{FusionMapRuntimeService.Compile(native,tilesets,tileSize,[source]);}
            catch(System.Text.Json.JsonException){dropped++;continue;}
            var index=Index(native,source);
            // A tile the source already has is no longer a change of ours.
            if(source.TileId!=native["data"]![index]!.GetValue<int>()||source.TileId!=0&&source.TilesetId!=baseId)next[index]=source;
        }
        var compiled=FusionMapRuntimeService.Compile(native,tilesets,tileSize,next.Values.ToArray());
        m.Native=native;m.Cells=next;m.Entry=compiled;m.Error=null;m.History.Clear();m.Cursor=0;m.WasPresent=true;
        Working["maps"]![id.ToString()]=compiled.DeepClone();Revision++;return dropped;
    }
    public void Apply(int id,IReadOnlyList<FusionMapCell> cells,JsonArray tilesets,int tileSize,int revision,object? attached=null)
    {
        Safety.AssertEditable();
        if(Saving||revision!=Revision)throw new InvalidOperationException("Il disegno è cambiato: ripeti il tratto.");
        var m=_maps[id];if(m.Error is not null)throw new InvalidOperationException(m.Error);
        if(cells.Count>m.Native["width"]!.GetValue<int>()*m.Native["height"]!.GetValue<int>()*4)throw new InvalidOperationException("Tratto troppo grande.");
        // Validate the request on its own before normalising IDs or removing no-op cells.
        FusionMapRuntimeService.Compile(m.Native,tilesets,tileSize,cells);
        var next=new Dictionary<int,FusionMapCell>(m.Cells);var before=new Dictionary<int,FusionMapCell?>();var after=new Dictionary<int,FusionMapCell?>();
        foreach(var c in cells)
        {
            var index=Index(m.Native,c);var old=next.GetValueOrDefault(index);
            var source=c.TileId==0?c with{TilesetId=m.Native["tilesetId"]!.GetValue<int>()}:c;
            FusionMapCell? value=source.TileId==m.Native["data"]![index]!.GetValue<int>()&&(source.TileId==0||source.TilesetId==m.Native["tilesetId"]!.GetValue<int>())?null:source;
            if(old==value)continue;before[index]=old;after[index]=value;if(value is null)next.Remove(index);else next[index]=value;
        }
        if(before.Count==0&&attached is null)return;
        var compiled=FusionMapRuntimeService.Compile(m.Native,tilesets,tileSize,next.Values.ToArray());
        Safety.AssertEditable();
        m.Cells=next;m.Entry=compiled;m.History.RemoveRange(m.Cursor,m.History.Count-m.Cursor);m.History.Add(new(before,after){Attached=attached});m.Cursor++;
        while(m.History.Count>100||m.History.Sum(h=>h.Before.Count)>1_000_000){m.History.RemoveAt(0);m.Cursor--;}
        UpdateWorking(id,m);Revision++;
    }
    public bool Undo(int id,JsonArray tilesets,int tileSize)=>Move(id,false,tilesets,tileSize);
    public void RestoreOriginal(int id,int x,int y,int width,int height,IReadOnlyList<int> layers,JsonArray tilesets,int tileSize,int revision)
    {
        Safety.AssertEditable();var map=Native(id);var mw=map["width"]!.GetValue<int>();var mh=map["height"]!.GetValue<int>();
        if(x<0||y<0||width<1||height<1||(long)x+width>mw||(long)y+height>mh||layers.Count is <1 or >4||layers.Any(z=>z is <0 or >3)||layers.Distinct().Count()!=layers.Count)
            throw new InvalidOperationException("Seleziona un’area interna alla mappa e almeno un livello valido.");
        var source=map["tilesetId"]!.GetValue<int>();var cells=new List<FusionMapCell>();
        foreach(var z in layers)for(var dy=0;dy<height;dy++)for(var dx=0;dx<width;dx++)
            cells.Add(new(x+dx,y+dy,z,source,map["data"]![(z*mh+y+dy)*mw+x+dx]!.GetValue<int>()));
        Apply(id,cells,tilesets,tileSize,revision);
    }
    public bool Redo(int id,JsonArray tilesets,int tileSize)=>Move(id,true,tilesets,tileSize);
    /// <summary>Un passo di Annulla che non tocca i tile (un evento prefabbricato).</summary>
    public void Record(int id,object attached)
    {
        var m=_maps[id];m.History.RemoveRange(m.Cursor,m.History.Count-m.Cursor);m.History.Add(new(new(),new()){Attached=attached});m.Cursor++;Revision++;
    }
    /// <summary>Ciò che accompagnava il tratto appena annullato o ripetuto (le quote di uno stampo).</summary>
    public object? LastMoved {get;private set;}
    private bool Move(int id,bool redo,JsonArray tilesets,int tileSize)
    {
        Safety.AssertEditable();
        if(Saving||!_maps.TryGetValue(id,out var m)||m.Error is not null||!(redo?CanRedo(id):CanUndo(id)))return false;
        var operation=m.History[redo?m.Cursor++:--m.Cursor];
        LastMoved=operation.Attached;
        foreach(var (index,value) in redo?operation.After:operation.Before)if(value is null)m.Cells.Remove(index);else m.Cells[index]=value;
        if(operation.Before.Count>0){m.Entry=FusionMapRuntimeService.Compile(m.Native,tilesets,tileSize,m.Cells.Values.ToArray());UpdateWorking(id,m);}
        Revision++;return true;
    }
    private void UpdateWorking(int id,MapState m){if(m.Cells.Count==0&&!m.WasPresent)Working["maps"]!.AsObject().Remove(id.ToString());else Working["maps"]![id.ToString()]=m.Entry.DeepClone();}
    public void AcceptSaved(string hash){DraftHash=hash;foreach(var (id,m) in _maps){m.Saved=m.CurrentJson;if(Working["maps"]![id.ToString()] is not null)m.WasPresent=true;}}
    public static FusionMapCell[] ReadCells(JsonObject entry)=>entry["cells"]!.AsArray().Select(c=>new FusionMapCell(c![0]!.GetValue<int>(),c[1]!.GetValue<int>(),c[2]!.GetValue<int>(),c[3]!.GetValue<int>(),c[4]!.GetValue<int>())).ToArray();
    private static int Index(JsonObject map,FusionMapCell c)=>(c.Layer*map["height"]!.GetValue<int>()+c.Y)*map["width"]!.GetValue<int>()+c.X;
    private sealed class MapState(JsonObject native,JsonObject entry,string saved,Dictionary<int,FusionMapCell> cells,string? error,bool wasPresent)
    {
        private JsonObject _entry=entry;
        public JsonObject Native {get;set;}=native;public JsonObject Entry {get=>_entry;set{_entry=value;CurrentJson=value.ToJsonString();}}public string Saved {get;set;}=saved;
        public string CurrentJson {get;private set;}=saved;public bool WasPresent {get;set;}=wasPresent;
        public Dictionary<int,FusionMapCell> Cells {get;set;}=cells;public string? Error {get;set;}=error;
        public List<Operation> History {get;}=[];public int Cursor {get;set;}
    }
    private sealed record Operation(Dictionary<int,FusionMapCell?> Before,Dictionary<int,FusionMapCell?> After){public object? Attached {get;init;}}
}
