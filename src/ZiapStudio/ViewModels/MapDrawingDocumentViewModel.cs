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
    public event PropertyChangedEventHandler? PropertyChanged;
    public MapDrawingWorkspaceDocument Document=>document;
    public JsonObject? ViewState {get;set;}
    public int SelectedMapId=>_mapId;
    public bool IsDetached {get;private set;}
    public bool IsClosing {get;private set;}
    public event EventHandler? ExternalSurfacesCloseRequested;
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
    public bool CanUndo=>_session?.CanUndo(_mapId)==true;
    public bool CanRedo=>_session?.CanRedo(_mapId)==true;
    public Func<Task<DocumentSaveResult?>>? SaveHandler {get;set;}
    public async Task<MapDrawingMapData> LoadMapAsync(int id)
    {
        var load=++_loadId;_session=await(_loading??=service.LoadDraftAsync(document));
        var map=await service.LoadMapAsync(document,_session,id);if(load==_loadId){_mapId=id;Changed();}return map;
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
    public bool Redo()=>MoveHistory(true);
    private bool MoveHistory(bool redo)
    {
        try{var changed=_session is not null&&(redo?_session.Redo(_mapId,document.Tilesets,document.TileSize):_session.Undo(_mapId,document.Tilesets,document.TileSize));if(changed)Changed();return changed;}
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
