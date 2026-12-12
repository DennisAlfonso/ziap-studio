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
            var live=FusionMapRuntimeService.Compile(native,tilesets,tileSize,previous.Cells.Values.ToArray());
            if(previous.Entry["geometryHash"]?.GetValue<string>()!=live["geometryHash"]!.GetValue<string>()||!JsonNode.DeepEquals(previous.Entry["sourceHashes"],live["sourceHashes"]))previous.Error="Mappa o tileset cambiati fuori da Studio. La bozza resta conservata.";
            else{previous.Native=native;previous.Error=null;}return;
        }
        var stored=Working["maps"]?[id.ToString()] as JsonObject;
        var cells=stored is null?[]:ReadCells(stored);
        var compiled=FusionMapRuntimeService.Compile(native,tilesets,tileSize,cells);
        string? error=null;
        if(stored is not null&&(stored["geometryHash"]?.GetValue<string>()!=compiled["geometryHash"]!.GetValue<string>()||
            !JsonNode.DeepEquals(stored["sourceHashes"],compiled["sourceHashes"])))error="Mappa o proprietà dei tileset cambiate fuori da Studio. La bozza è conservata; riaprila dopo aver riallineato le sorgenti.";
        var entry=error is null?compiled:stored!.DeepClone().AsObject();
        _maps.Add(id,new(native,entry,entry.ToJsonString(),cells.ToDictionary(c=>Index(native,c),c=>c),error,stored is not null));
    }
    public void Apply(int id,IReadOnlyList<FusionMapCell> cells,JsonArray tilesets,int tileSize,int revision)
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
        if(before.Count==0)return;
        var compiled=FusionMapRuntimeService.Compile(m.Native,tilesets,tileSize,next.Values.ToArray());
        Safety.AssertEditable();
        m.Cells=next;m.Entry=compiled;m.History.RemoveRange(m.Cursor,m.History.Count-m.Cursor);m.History.Add(new(before,after));m.Cursor++;
        while(m.History.Count>100||m.History.Sum(h=>h.Before.Count)>1_000_000){m.History.RemoveAt(0);m.Cursor--;}
        UpdateWorking(id,m);Revision++;
    }
    public bool Undo(int id,JsonArray tilesets,int tileSize)=>Move(id,false,tilesets,tileSize);
    public bool Redo(int id,JsonArray tilesets,int tileSize)=>Move(id,true,tilesets,tileSize);
    private bool Move(int id,bool redo,JsonArray tilesets,int tileSize)
    {
        Safety.AssertEditable();
        if(Saving||!_maps.TryGetValue(id,out var m)||m.Error is not null||!(redo?CanRedo(id):CanUndo(id)))return false;
        var operation=m.History[redo?m.Cursor++:--m.Cursor];
        foreach(var (index,value) in redo?operation.After:operation.Before)if(value is null)m.Cells.Remove(index);else m.Cells[index]=value;
        m.Entry=FusionMapRuntimeService.Compile(m.Native,tilesets,tileSize,m.Cells.Values.ToArray());UpdateWorking(id,m);Revision++;return true;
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
    private sealed record Operation(Dictionary<int,FusionMapCell?> Before,Dictionary<int,FusionMapCell?> After);
}
