using System.ComponentModel;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Tilesets;

namespace ZiapStudio.ViewModels;

public sealed class TilesetDocumentViewModel(TilesetWorkspaceDocument document,TilesetWorkspaceService service) : INotifyPropertyChanged
{
    private TilesetEditSession? _session;
    private Task<TilesetEditSession>? _loading;
    private bool _bridge;
    private TilesetImageCatalog? _images;
    private Services.Maps.MapDrawingSafetyState? _lastSafety;
    public event PropertyChangedEventHandler? PropertyChanged;
    public TilesetWorkspaceDocument Document=>document;
    public JsonObject? ViewState {get;set;}
    public string Mode {get;private set;}="native";
    public bool IsDirty=>_session is not null&&(_session.NativeDirty||_session.PixelDirty);
    public bool CanUndo=>service.Safety.CanEditCached&&_session?.CanUndo(Mode)==true;
    public bool CanRedo=>service.Safety.CanEditCached&&_session?.CanRedo(Mode)==true;
    public Func<Task<DocumentSaveResult?>>? SaveHandler {get;set;}
    public async Task<object> BootstrapAsync()
    {
        _session=await(_loading??=service.LoadAsync(document));_bridge=await service.BridgeReadyAsync(document.ProjectPath);_images=service.Images(document.ProjectPath);
        return new{type="bootstrap",state=EditingState(),usage=await service.UsageAsync(document.ProjectPath),system=await service.SystemAsync(document.ProjectPath),viewState=ViewState};
    }
    public object EditingState()=>new{native=_session?.Native,pixel=_session?.Pixel,tileSize=_session?.TileSize??48,revision=_session?.Revision??0,
        mode=Mode,dirty=IsDirty,nativeDirty=_session?.NativeDirty==true,pixelDirty=_session?.PixelDirty==true,pixelDraftSaved=_session?.DraftHash is not null,canUndo=CanUndo,canRedo=CanRedo,
        saving=_session?.Saving==true,pixelPublished=_session?.PixelPublished==true,bridgeReady=_bridge,images=_images,safety=service.Safety.Refresh()};
    public int AddTileset(int revision){service.Safety.AssertEditable();var id=Require().AddTileset(revision);Mode="native";Changed();return id;}
    public void UpdateTileset(int id,JsonObject changes,int revision){service.Safety.AssertEditable();Require().UpdateTileset(id,changes,revision);Mode="native";Changed();}
    public void RefreshImages(){_images=service.Images(document.ProjectPath);Changed();}
    public void SetMode(string mode){Mode=TilesetEditSession.Mode(mode);Changed();}
    public void RequestSelection(int tilesetId,string mode)
    {
        Mode=TilesetEditSession.Mode(mode);ViewState??=new();ViewState["tilesetId"]=tilesetId;ViewState["mode"]=Mode;ViewState["sheet"]="A";ViewState.Remove("selection");
        PropertyChanged?.Invoke(this,new(nameof(ViewState)));
    }
    public void RefreshSafety(){var value=service.Safety.Refresh();if(value!=_lastSafety){_lastSafety=value;Changed();}}
    public void ApplyFlags(IReadOnlyList<TilesetFlagEdit> changes,int revision){service.Safety.AssertEditable();Require().ApplyFlags(changes,revision);Changed();}
    public void ApplyPixel(int id,JsonObject changes,int revision){service.Safety.AssertEditable();Require().ApplyPixel(id,changes,revision);Changed();}
    public bool Undo()=>Move(false);
    public bool Redo()=>Move(true);
    private bool Move(bool redo){service.Safety.AssertEditable();var changed=Require().MoveHistory(Mode,redo);if(changed)Changed();return changed;}
    public async Task<DocumentSaveResult> SaveAsync()
    {
        if(_session is null||!IsDirty)return new(){Status=DocumentSaveStatus.NoChanges};
        try{var task=service.SaveAsync(document,_session);Changed();await task;return new(){Status=DocumentSaveStatus.Saved};}
        catch(Exception e)when(e is IOException or InvalidOperationException or System.Text.Json.JsonException){return new(){Status=DocumentSaveStatus.Failed,Message=e.Message,Exception=e};}
        finally{Changed();}
    }
    public async Task<DocumentSaveResult?> SaveFromUiAsync()=>SaveHandler is not null?await SaveHandler():await SaveAsync();
    public async Task PublishAsync()
    {
        if(IsDirty){var result=await SaveFromUiAsync();if(result?.Status is not (DocumentSaveStatus.Saved or DocumentSaveStatus.NoChanges))throw new InvalidOperationException(result?.Message??"Salva le modifiche prima di applicare.");}
        var task=service.PublishAsync(document,Require());Changed();try{await task;}finally{Changed();}
    }
    public async Task InstallBridgeAsync(){await service.InstallBridgeAsync(document,Require(),await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Assets/CollisionPreview/ZDP_FusionCollisions.js")));_bridge=await service.BridgeReadyAsync(document.ProjectPath);Changed();}
    public async Task RevalidateAsync(){await service.RevalidateAsync(document,Require());Changed();}
    public async Task<string> RebasePixelAsync(int id){var path=await service.RebasePixelAsync(document,Require(),id);Changed();return path;}
    public Task<string> ExportRecoveryAsync()=>service.ExportRecoveryAsync(document,Require());
    private TilesetEditSession Require()=>_session??throw new InvalidOperationException("Tilesets non ancora caricati.");
    private void Changed()=>PropertyChanged?.Invoke(this,new(null));
}
