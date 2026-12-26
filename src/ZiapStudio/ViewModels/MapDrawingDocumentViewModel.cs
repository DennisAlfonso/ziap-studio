using System.ComponentModel;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.ViewModels;

public sealed class MapDrawingDocumentViewModel(MapDrawingWorkspaceDocument document,MapDrawingWorkspaceService service) : INotifyPropertyChanged
{
    private Task<MapDrawingSession>? _loading;
    private MapDrawingSession? _session;private int _mapId,_loadId;
    private MapDrawingSafetyState? _lastSafety;
    private MapMaterialLibrarySession? _library;
    public event PropertyChangedEventHandler? PropertyChanged;
    public MapDrawingWorkspaceDocument Document=>document;
    public MapContextEndpoint MapContext { get; } = new("drawing");
    public JsonObject? ViewState {get;set;}
    public JsonObject? Clipboard {get;set;}
    public int SelectedMapId=>_mapId;
    public bool IsDetached {get;private set;}
    public bool IsClosing {get;private set;}
    public event EventHandler? ExternalSurfacesCloseRequested;
    public void ReturnExternalSurfaces() => ExternalSurfacesCloseRequested?.Invoke(this, EventArgs.Empty);
    internal void SetDetached(bool detached)
    {
        if(IsDetached==detached)return;IsDetached=detached;
        PropertyChanged?.Invoke(this,new(nameof(IsDetached)));
    }
    public void CloseExternalSurfaces()
    {
        if(IsClosing)return;IsClosing=true;
        PropertyChanged?.Invoke(this,new(nameof(IsClosing)));
        ExternalSurfacesCloseRequested?.Invoke(this,EventArgs.Empty);
    }
    public bool IsDirty=>_session?.IsDirty==true;
    /// <summary>Le quote del Traversal di una mappa: le collega la finestra principale (scheda Quote aperta, altrimenti il file).</summary>
    public Func<int,Task<JsonObject?>>? ReadQuotes {get;set;}
    public Func<int,Func<JsonObject?,JsonObject?>,Task>? ChangeQuotes {get;set;}
    /// <summary>La scrittura delle quote in corso e ciò che va detto a chi disegna.</summary>
    public Task<string?> QuoteWork {get;private set;}=Task.FromResult<string?>(null);
    /// <summary>Ciò che un passo di Annulla porta con sé oltre ai tile.</summary>
    private interface IAttached { Task<string?> MoveAsync(MapDrawingDocumentViewModel model,bool add); }
    private sealed class StampQuotes(int mapId,JsonObject quotes,int x,int y,int width,int height):IAttached
    {
        public async Task<string?> MoveAsync(MapDrawingDocumentViewModel model,bool add)
        {
            if(model.ChangeQuotes is null)return null;
            try
            {
                if(!add){await model.ChangeQuotes(MapId,Remove);return "Tolte anche le quote dello stampo.";}
                if(Plan is null)Decide(model.ReadQuotes is null?null:await model.ReadQuotes(MapId));
                if(Plan!.Count>0)await model.ChangeQuotes(MapId,Add);
                return $"Quote salvate (piattaforme: {Plan.Surfaces.Count}, pareti: {Plan.Walls.Count}{(Plan.Platforms.Count>0?$", mobili: {Plan.Platforms.Count}":"")})"+(Plan.Skipped>0?$" · {Plan.Skipped} fuori mappa, saltate":"")+".";
            }
            catch(Exception e){return "Disegno fatto, ma le quote no: "+e.Message;}
        }
        public int MapId=>mapId;
        public ZiapStudio.Services.Traversal.TraversalPlacement? Plan;
        private bool _existed;
        // La posa si decide una volta, sulle quote che si vedono: poi file e scheda aperta aggiungono le stesse righe.
        public void Decide(JsonObject? current){_existed=current is not null;Plan=ZiapStudio.Services.Traversal.TraversalStamp.Plan(current,quotes,x,y,width,height);}
        public JsonObject? Add(JsonObject? entry)=>ZiapStudio.Services.Traversal.TraversalStamp.Add(entry,Plan!,width,height);
        public JsonObject? Remove(JsonObject? entry)=>Plan is null?entry:ZiapStudio.Services.Traversal.TraversalStamp.Remove(entry,Plan,_existed,width,height);
    }
    private void Move(IAttached attached,bool add)
    {
        var previous=QuoteWork;
        QuoteWork=Run();
        async Task<string?> Run(){await previous;return await attached.MoveAsync(this,add);}
    }

    // ---------------------------------------------------------------- eventi prefabbricati
    /// <summary>Un evento creato, cambiato o tolto, con il suo piano nelle quote.</summary>
    private sealed class PrefabChange(int mapId,int id,JsonObject? before,JsonObject? after,JsonNode? planeBefore,JsonNode? planeAfter,bool quotesExisted,int width,int height):IAttached
    {
        public int MapId=>mapId;
        public async Task ApplyAsync(MapDrawingDocumentViewModel model,bool forward)
        {
            await model.Prefabs.WriteAsync(model.ProjectPath,mapId,id,forward?before:after,forward?after:before);
            var from=forward?planeBefore:planeAfter;var to=forward?planeAfter:planeBefore;
            if(!JsonNode.DeepEquals(from,to)&&model.ChangeQuotes is not null)
                await model.ChangeQuotes(mapId,entry=>ZiapStudio.Services.Traversal.TraversalStamp.SetPlane(entry,id,to,quotesExisted,width,height));
        }
        public async Task<string?> MoveAsync(MapDrawingDocumentViewModel model,bool add)
        {
            try{await ApplyAsync(model,add);model.PrefabsChanged=true;return add?"Evento ripristinato.":"Modifica all'evento annullata.";}
            catch(Exception e){return "L'evento non è cambiato: "+e.Message;}
        }
    }
    private ZiapStudio.Services.Maps.MapPrefabService Prefabs=>service.Prefabs;
    private string ProjectPath=>document.ProjectPath;
    /// <summary>Annulla o Ripeti ha toccato un evento: la pagina deve rileggerli.</summary>
    public bool PrefabsChanged {get;set;}
    public async Task<object> PrefabsAsync(int mapId,int? selected=null)
    {
        var map=await Prefabs.MapAsync(ProjectPath,mapId);
        var quotes=ReadQuotes is null?null:await ReadQuotes(mapId);
        var items=ZiapStudio.Services.Maps.MapPrefabService.Hookshots(map).Select(h=>new{id=h.Id,name=h.Name,x=h.X,y=h.Y,switchId=h.SwitchId,editable=h.Editable,removable=h.Removable,animated=h.Animated,
            z=quotes?["events"]?[h.Id.ToString()]?["z"]?.GetValue<double>()??0}).ToArray();
        return new{mapId,items,events=map["events"]!.DeepClone(),switches=await Prefabs.SwitchesAsync(ProjectPath),range=await Prefabs.RangeAsync(ProjectPath),
            traversal=!ZiapStudio.Services.Traversal.TraversalWorkspaceService.EngineNeedsNote(ProjectPath)
                ||map["note"]?.GetValue<string>().Contains(ZiapStudio.Services.Traversal.TraversalWorkspaceService.Tag,StringComparison.OrdinalIgnoreCase)==true,selected};
    }
    /// <summary>Aggiunge, cambia o toglie un Hookshot. Restituisce l'ID dell'evento.</summary>
    public async Task<int> EditPrefabAsync(int mapId,JsonObject request)
    {
        service.Safety.AssertEditable();
        await QuoteWork;
        if(mapId!=_mapId||_session is null||_session.Saving)throw new InvalidOperationException("Mappa non più selezionata.");
        if(_session.Error(mapId) is { } blocked)throw new InvalidOperationException(blocked);
        var map=await Prefabs.MapAsync(ProjectPath,mapId);
        int width=map["width"]!.GetValue<int>(),height=map["height"]!.GetValue<int>();
        var operation=request["op"]!.GetValue<string>();
        var id=operation=="add"?ZiapStudio.Services.Maps.MapPrefabService.FreeId(map):request["id"]!.GetValue<int>();
        var events=map["events"]!.AsArray();
        var before=operation=="add"?null:(id>0&&id<events.Count?events[id] as JsonObject:null)??throw new InvalidOperationException("L'evento non c'è più: ricarica la mappa.");
        if(before is not null&&!ZiapStudio.Services.Maps.MapPrefabService.IsHookshot(before))throw new InvalidOperationException("Quell'evento non è un Hookshot.");
        var quotes=ReadQuotes is null?null:await ReadQuotes(mapId);
        var planeBefore=quotes?["events"]?[id.ToString()]?.DeepClone();
        JsonObject? after=null;JsonNode? planeAfter=null;
        if(operation=="remove")
        {
            if(!ZiapStudio.Services.Maps.MapPrefabService.Hookshots(map).Single(h=>h.Id==id).Removable)
                throw new InvalidOperationException("Questo evento ha altro oltre all'Hookshot: toglilo da RPG Maker.");
        }
        else
        {
            var name=request["name"]!.GetValue<string>();int x=request["x"]!.GetValue<int>(),y=request["y"]!.GetValue<int>();
            var switchId=request["switchId"]?.GetValue<int>();var animated=request["animated"]?.GetValue<bool>();var z=request["z"]!.GetValue<double>();
            if(!double.IsFinite(z)||z is < 0 or > 4096)throw new InvalidOperationException("La quota va da 0 a 4096 pixel.");
            if(events.OfType<JsonObject>().Any(e=>e["id"]!.GetValue<int>()!=id&&e["x"]!.GetValue<int>()==x&&e["y"]!.GetValue<int>()==y))
                throw new InvalidOperationException("In quella casella c'è già un evento.");
            after=operation=="add"?ZiapStudio.Services.Maps.MapPrefabService.NewHookshot(id,name,x,y,switchId,animated??true):ZiapStudio.Services.Maps.MapPrefabService.Updated(before!,name,x,y,switchId,animated);
            if(z!=0||planeBefore is not null)
            {
                var plane=planeBefore?.DeepClone() as JsonObject??new JsonObject();
                plane["z"]=z==Math.Floor(z)?JsonValue.Create((long)z):JsonValue.Create(z);
                planeAfter=z==0&&plane["mobile"] is null?null:plane;
            }
            if(JsonNode.DeepEquals(before,after)&&JsonNode.DeepEquals(planeBefore,planeAfter))return id;
        }
        var change=new PrefabChange(mapId,id,before?.DeepClone() as JsonObject,after,planeBefore,planeAfter,quotes is not null,width,height);
        await change.ApplyAsync(this,true);
        _session.Record(mapId,change);Changed();
        return id;
    }

    /// <summary>Incolla con le quote: quelle dello stampo, o quelle dell'area da cui si è copiato.</summary>
    public async Task PasteAsync(int id,IReadOnlyList<FusionMapCell> cells,int revision,JsonObject stamp)
    {
        var quotes=stamp["quotes"] as JsonObject??await QuotesAsync(stamp["origin"] as JsonObject);
        if(quotes is null){Apply(id,cells,revision);return;}
        if(id!=_mapId||_session is null)throw new InvalidOperationException("Mappa non più selezionata.");
        ZiapStudio.Services.Traversal.TraversalFile.ValidateEntry(quotes.DeepClone().AsObject(),256,256);
        var native=_session.Native(id);
        var attached=new StampQuotes(id,quotes.DeepClone().AsObject(),stamp["x"]!.GetValue<int>(),stamp["y"]!.GetValue<int>(),native["width"]!.GetValue<int>(),native["height"]!.GetValue<int>());
        _session.Apply(id,cells,document.Tilesets,document.TileSize,revision,attached);Changed();
        Move(attached,true);
    }
    private async Task<JsonObject?> QuotesAsync(JsonObject? origin)=>origin is null||ReadQuotes is null?null:
        ZiapStudio.Services.Traversal.TraversalStamp.Extract(await ReadQuotes(origin["mapId"]!.GetValue<int>()),
            origin["x"]!.GetValue<int>(),origin["y"]!.GetValue<int>(),origin["width"]!.GetValue<int>(),origin["height"]!.GetValue<int>());
    public JsonObject? DrawingEntry(int id)=>_session?.LoadedMaps.Contains(id)==true?_session.Entry(id).DeepClone().AsObject():null;
    public bool CanUndo=>_session?.CanUndo(_mapId)==true;
    public bool CanRedo=>_session?.CanRedo(_mapId)==true;
    public Func<Task<DocumentSaveResult?>>? SaveHandler {get;set;}
    public async Task<object> LoadLibraryAsync(bool reload=false)
    {
        try
        {
            if(reload||_library is null)_library=await service.Library.LoadAsync(document.ProjectPath);
            return service.Library.State(document.ProjectPath,_library,document.Tilesets);
        }
        catch(Exception e)when(e is IOException or System.Text.Json.JsonException or InvalidOperationException or UnauthorizedAccessException)
        {_library=null;return new{error="Biblioteca non disponibile: "+e.Message};}
    }
    public async Task<object> MutateLibraryAsync(JsonObject request)
    {
        if(_library is null)throw new InvalidOperationException("Ricarica la biblioteca prima di modificarla.");
        if(request["payload"] is JsonObject payload&&payload["origin"] is JsonObject origin)
        {
            var copy=request.DeepClone().AsObject();var content=copy["payload"]!.AsObject();content.Remove("origin");content.Remove("quotes");
            if(await QuotesAsync(origin) is { } quotes)content["quotes"]=quotes;
            request=copy;
        }
        await service.Library.MutateAsync(document.ProjectPath,_library,request,document.Tilesets);
        return service.Library.State(document.ProjectPath,_library,document.Tilesets);
    }
    public async Task<MapDrawingMapData> LoadMapAsync(int id)
    {
        var load=++_loadId;_session=await(_loading??=service.LoadDraftAsync(document));
        var map=await service.LoadMapAsync(document,_session,id);if(load==_loadId){_mapId=id;Changed();}return map;
    }
    public async Task<MapPlaytestScene> PlaytestSceneAsync(int id)
    {
        service.Safety.AssertEditable();
        if (_session is null || id != _mapId || _session.Saving) throw new InvalidOperationException("Attendi il completamento delle modifiche alla mappa.");
        var current = await service.LoadMapAsync(document, _session, id);
        if (current.Error is not null) throw new InvalidOperationException(current.Error);
        var path = Path.Combine(document.ProjectPath, FusionMapRuntimeService.DataPath);
        var maps = File.Exists(path) ? JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject() : new JsonObject { ["schema"] = FusionMapRuntimeService.Schema, ["maps"] = new JsonObject() };
        maps["maps"]![id.ToString()] = _session.Entry(id).DeepClone();
        return new(id, current.Map.DeepClone().AsObject(), maps);
    }
    public object EditingState()=>new{mapId=_mapId,entry=_session is null||_mapId==0?null:_session.Entry(_mapId),revision=_session?.Revision??0,
        dirty=IsDirty,canUndo=CanUndo,canRedo=CanRedo,canPublish=service.Safety.CanEditCached&&_session?.Working["maps"]!.AsObject().Count>0,saving=_session?.Saving==true,error=_session?.Error(_mapId),safety=service.Safety.Refresh()};
    public MapDrawingSafetyState RefreshSafety()
    {
        var current=service.Safety.Refresh();if(current!=_lastSafety){_lastSafety=current;Changed();}return current;
    }
    public async Task RevalidateAsync()
    {
        if(_session is null)
        {
            service.Safety.AssertMakerClosed();var generation=service.Safety.Refresh().Generation;
            service.Safety.CompleteValidation(generation);_loading=null;
            try{_session=await(_loading=service.LoadDraftAsync(document));}catch{service.Safety.RequireValidation();throw;}
        }
        else await service.RevalidateAsync(document,_session);
        RefreshSafety();Changed();
    }
    public void Apply(int id,IReadOnlyList<FusionMapCell> cells,int revision)
    {
        if(id!=_mapId||_session is null)throw new InvalidOperationException("Mappa non più selezionata.");
        _session.Apply(id,cells,document.Tilesets,document.TileSize,revision);Changed();
    }
    public bool Undo()=>MoveHistory(false);
    public MapDrawingComparison? ComparisonState()=>_session is null||_mapId==0?null:_session.Comparison(_mapId,document.Tilesets,document.TileSize);
    public async Task<string> RealignAsync(int id,bool keep)
    {
        if(id!=_mapId||_session is null)throw new InvalidOperationException("Mappa non più selezionata.");
        var message=await service.RealignAsync(document,_session,id,keep);Changed();return message;
    }
    public void RestoreOriginal(int id,int x,int y,int width,int height,int[] layers,int revision)
    {
        if(id!=_mapId||_session is null)throw new InvalidOperationException("Mappa non più selezionata.");
        _session.RestoreOriginal(id,x,y,width,height,layers,document.Tilesets,document.TileSize,revision);Changed();
    }
    public bool Redo()=>MoveHistory(true);
    private bool MoveHistory(bool redo)
    {
        try{var changed=_session is not null&&(redo?_session.Redo(_mapId,document.Tilesets,document.TileSize):_session.Undo(_mapId,document.Tilesets,document.TileSize));if(changed){Changed();if(_session!.LastMoved is IAttached attached)Move(attached,redo);}return changed;}
        catch(ProjectWriteException){RefreshSafety();return false;}
    }
    public async Task<DocumentSaveResult> SaveAsync()
    {
        if(_session is null)return new(){Status=DocumentSaveStatus.NoChanges};
        var pending=service.SaveAsync(document,_session);Changed();try{return await pending;}finally{Changed();}
    }
    public Task<DocumentSaveResult?> SaveFromUiAsync()=>SaveHandler is not null?SaveHandler():SaveFallback();
    private async Task<DocumentSaveResult?> SaveFallback()=>await SaveAsync();
    public async Task<DocumentSaveResult> PublishAsync()
    {
        if(_session is null)return new(){Status=DocumentSaveStatus.ValidationFailed,Message="Apri una mappa disegnata prima di applicarla nel gioco."};
        // The global save handler returns null for an already-saved document.
        // Publication must proceed independently of that no-op; null on a dirty
        // document instead means the save was declined or another operation is busy.
        if(IsDirty)
        {
            var saved=await SaveFromUiAsync();
            if(saved is null)return new(){Status=DocumentSaveStatus.Failed,Message="Pubblicazione non eseguita: la bozza non è stata salvata. Attendi la fine delle altre operazioni e riprova."};
            if(saved.Status is not (DocumentSaveStatus.Saved or DocumentSaveStatus.NoChanges))return saved;
        }
        var plugin=await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Assets/MapRuntime/ZDP_FusionMaps.js"));
        var pending=service.PublishAsync(document,_session,plugin);Changed();try{return await pending;}finally{Changed();}
    }
    private void Changed()=>PropertyChanged?.Invoke(this,new(null));
}
