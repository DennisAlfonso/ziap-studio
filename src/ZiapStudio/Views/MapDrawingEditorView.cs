using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using ZiapStudio.Services.Maps;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

public sealed class MapDrawingEditorView : UserControl
{
    private WebView2 _web=new(){DefaultBackgroundColor=Windows.UI.Color.FromArgb(255,24,28,34)};
    private MapDrawingDocumentViewModel? _model;private bool _ready,_closed;private int _generation;
    private readonly DispatcherTimer _safetyTimer=new(){Interval=TimeSpan.FromMilliseconds(250)};
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);
    public MapDrawingEditorView()
    {
        Content=_web;Loaded+=async(_,_)=>await Initialize();
        _safetyTimer.Tick+=(_,_)=>_model?.RefreshSafety();
        Unloaded+=(_,_)=>ReleaseRenderer();
        DataContextChanged+=async(_,_)=>{if(IsLoaded&&!ReferenceEquals(DataContext,_model))await Initialize();};
    }
    internal void ReleaseRenderer()
    {
        if(_closed)return;_safetyTimer.Stop();_generation++;
        if(_model is not null){_model.PropertyChanged-=Changed;_model.MapContext.Received-=ContextReceived;}
        if(_web.CoreWebView2 is{} core)core.WebMessageReceived-=Message;
        _ready=false;_closed=true;_web.Close();
    }
    internal async Task CaptureViewStateAsync()
    {
        var model=_model;if(!_ready||_closed||model is null||_web.CoreWebView2 is not{} core)return;
        try
        {
            var json=await core.ExecuteScriptAsync("window.ZiapMapDrawingEditor?.exportViewState() ?? null").AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            if(JsonNode.Parse(json) is JsonObject state&&state["mapId"]?.GetValue<int>()==model.SelectedMapId)model.ViewState=state;
        }
        catch(Exception e)when(e is InvalidOperationException or TimeoutException or JsonException or System.Runtime.InteropServices.COMException)
        {System.Diagnostics.Debug.WriteLine("Map drawing view state: "+e.Message);}
    }
    private async Task Initialize()
    {
        if(DataContext is not MapDrawingDocumentViewModel model||ReferenceEquals(model,_model)&&!_closed)return;
        var generation=++_generation;
        if(_model is not null){_model.PropertyChanged-=Changed;_model.MapContext.Received-=ContextReceived;}
        if(_closed||_model is not null){if(!_closed)_web.Close();_web=new(){DefaultBackgroundColor=Windows.UI.Color.FromArgb(255,24,28,34)};Content=_web;}
        _closed=false;_ready=false;_model=model;model.PropertyChanged+=Changed;model.MapContext.Received+=ContextReceived;
        model.RefreshSafety();_safetyTimer.Start();
        try
        {
            await _web.EnsureCoreWebView2Async();if(_closed||generation!=_generation)return;
            var core=_web.CoreWebView2;core.Settings.AreDevToolsEnabled=false;core.Settings.AreHostObjectsAllowed=false;core.Settings.IsZoomControlEnabled=false;
            core.Settings.AreDefaultScriptDialogsEnabled=false;core.Settings.IsStatusBarEnabled=false;
            core.PermissionRequested+=(_,a)=>a.State=CoreWebView2PermissionState.Deny;core.NewWindowRequested+=(_,a)=>a.Handled=true;
            core.NavigationStarting+=(_,a)=>{if(!Uri.TryCreate(a.Uri,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.Host!="drawing.ziap")a.Cancel=true;};
            core.SetVirtualHostNameToFolderMapping("drawing.ziap",Path.Combine(AppContext.BaseDirectory,"Assets/MapDrawing"),CoreWebView2HostResourceAccessKind.DenyCors);
            EditorUiAssets.Map(core);core.SetVirtualHostNameToFolderMapping("project.ziap",model.Document.ProjectPath,CoreWebView2HostResourceAccessKind.Allow);
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(_,a)=>{if(!IsAllowedResource(a.Request.Uri))a.Response=core.Environment.CreateWebResourceResponse(null,403,"Forbidden","");};
            core.WebMessageReceived+=Message;core.Navigate("https://drawing.ziap/index.html");
        }
        catch(Exception e){Content=new TextBlock{Text="Disegno mappe: "+e.Message,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(24)};}
    }
    internal static bool IsAllowedResource(string raw)
    {
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var uri))return false;
        if(uri.Scheme is "blob" or "data" or "about")return true;
        if(uri.Scheme!="https")return false;
        if(uri.Host=="drawing.ziap"||EditorUiAssets.IsAllowed(uri))return true;
        if(uri.Host!="project.ziap")return false;
        var p=Uri.UnescapeDataString(uri.AbsolutePath).Replace('\\','/');if(p.Split('/').Any(s=>s is "." or ".."))return false;
        return p=="/js/libs/pixi.js"||new[]{"core","managers","objects","scenes","sprites","windows"}.Any(n=>p==$"/js/rmmz_{n}.js")||
            p.StartsWith("/data/",StringComparison.Ordinal)&&p.EndsWith(".json",StringComparison.OrdinalIgnoreCase)||
            p.StartsWith("/img/",StringComparison.Ordinal)&&(p.EndsWith(".png",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".png_",StringComparison.OrdinalIgnoreCase));
    }
    private void ContextReceived(object? sender,EventArgs e){if(_ready&&_model is{} model)Post(new{type="mapContext",payload=model.MapContext.Envelope});}
    private void Post(object message){if(!_closed)_web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message,JsonOptions));}
    private void Changed(object? sender,PropertyChangedEventArgs e)
    {
        if(!_ready)return;
        if(e.PropertyName==nameof(MapDrawingDocumentViewModel.IsDetached))Post(new{type="windowState",detached=_model?.IsDetached==true});
        else Post(new{type="editing",state=_model?.EditingState()});
    }
    private async Task QuoteNoticeAsync(int generation)
    {
        var work=_model!.QuoteWork;if(work.IsCompletedSuccessfully&&work.Result is null)return;
        var message=await work;
        if(generation!=_generation)return;
        if(message is not null)Post(new{type="quotes",message});
        if(_model!.PrefabsChanged){_model.PrefabsChanged=false;var map=_model.SelectedMapId;var data=await _model.PrefabsAsync(map);if(generation==_generation)Post(new{type="prefabs",data,state=_model.EditingState()});}
    }
    // «Prova rompicapo»: la bozza va solo nella sessione temporanea, sulla mappa aperta.
    private async Task<JsonObject> PsychicTrialAsync(JsonObject m)
    {
        var request=new JsonObject{["type"]="mapPlaytest",["action"]="launch",["mapId"]=m["mapId"]!.DeepClone()};
        try
        {
            var scene=await _model!.PlaytestSceneAsync(m["mapId"]!.GetValue<int>());
            var presets=await new ZiapStudio.Services.Maps.MapPlaytestService().LoadAsync(_model.Document.ProjectPath);
            request["x"]=scene.Map["width"]!.GetValue<int>()/2;request["y"]=scene.Map["height"]!.GetValue<int>()/2;request["direction"]=2;
            request["actorId"]=presets["defaultActorId"]!.DeepClone();request["switches"]=new JsonObject();request["variables"]=new JsonObject();
            request["psychic"]=new JsonObject{["open"]=true,["puzzle"]=m["puzzle"]!.DeepClone(),["title"]=m["title"]?.DeepClone()};
            var response=await MapPlaytestHost.HandleAsync(_model.Document.ProjectPath,request,_model.PlaytestSceneAsync);
            return new(){["type"]="psychic",["action"]="try",["error"]=response["error"]?.DeepClone(),["folder"]=response["folder"]?.DeepClone()};
        }
        catch(Exception e){return new(){["type"]="psychic",["action"]="try",["error"]=e.Message};}
    }
    private async void Message(object? sender,CoreWebView2WebMessageReceivedEventArgs args)
    {
        if(_model is null||_closed)return;var generation=_generation;int? request=null;
        try
        {
            if(args.WebMessageAsJson.Length>32*1024*1024)throw new InvalidOperationException("Messaggio troppo grande.");
            var m=JsonNode.Parse(args.WebMessageAsJson)!.AsObject();request=m["requestId"]?.GetValue<int>();
            if(m["type"]?.GetValue<string>()=="mapContextNavigate"&&m["viewState"] is JsonObject contextView)_model.ViewState=contextView.DeepClone().AsObject();
            if (MapNavigationHost.Handles(m)) { var navigationResponse=await MapNavigationHost.HandleAsync(_model.Document.ProjectPath, m); if(generation==_generation)Post(navigationResponse); return; }
            if (RegionRegistryHost.Handles(m)) { var regionResponse=await RegionRegistryHost.HandleAsync(_model.Document.ProjectPath, m); if(generation==_generation)Post(regionResponse); return; }
            if(await MapContextHost.HandleAsync(_model.MapContext,m))return;
            if (MapPlaytestHost.Handles(m)) { var response = await MapPlaytestHost.HandleAsync(_model.Document.ProjectPath, m, _model.PlaytestSceneAsync); if (generation == _generation) Post(response); return; }
            switch(m["type"]?.GetValue<string>())
            {
                case "ready":_ready=true;var library=await _model.LoadLibraryAsync();if(generation==_generation)Post(new{type="bootstrap",workspace=_model.Document,viewState=_model.ViewState,clipboard=_model.Clipboard,library,sharedContext=_model.MapContext.Envelope,localContext=_model.MapContext.Current,contextTools=_model.MapContext.AvailableTools,safety=_model.RefreshSafety(),detached=_model.IsDetached});break;
                case "libraryReload":case "libraryEdit":
                    try
                    {
                        var resultLibrary=m["type"]!.GetValue<string>()=="libraryReload"?await _model.LoadLibraryAsync(true):await _model.MutateLibraryAsync(m);
                        if(generation==_generation)Post(new{type="library",library=resultLibrary});
                    }
                    catch(Exception e){if(generation==_generation)Post(new{type="libraryError",message=e.Message});}
                    break;
                case "prefabs":var listed=await _model.PrefabsAsync(m["mapId"]!.GetValue<int>());if(generation==_generation)Post(new{type="prefabs",data=listed,state=_model.EditingState()});break;
                case "psychic":var answer=await _model.PsychicAsync(m);if(generation==_generation)Post(answer);break;
                case "psychicTry":
                    var trial=await PsychicTrialAsync(m);if(generation==_generation)Post(trial);break;
                case "prefabEdit":
                    var prefabMap=m["mapId"]!.GetValue<int>();var prefabId=await _model.EditPrefabAsync(prefabMap,m["change"]!.AsObject());
                    var changed=await _model.PrefabsAsync(prefabMap,m["change"]!["op"]!.GetValue<string>()=="remove"?null:prefabId);
                    if(generation==_generation)Post(new{type="prefabs",requestId=request,data=changed,state=_model.EditingState()});break;
                case "loadMap":var data=await _model.LoadMapAsync(m["mapId"]!.GetValue<int>());if(generation==_generation)Post(new{type="map",requestId=request,data,state=_model.EditingState()});break;
                case "edit":
                    var cells=m["cells"]!.AsArray().Select(c=>new FusionMapCell(c![0]!.GetValue<int>(),c[1]!.GetValue<int>(),c[2]!.GetValue<int>(),c[3]!.GetValue<int>(),c[4]!.GetValue<int>())).ToArray();
                    if(m["stamp"] is JsonObject stamp)await _model.PasteAsync(m["mapId"]!.GetValue<int>(),cells,m["revision"]!.GetValue<int>(),stamp);
                    else _model.Apply(m["mapId"]!.GetValue<int>(),cells,m["revision"]!.GetValue<int>());
                    if(generation!=_generation)break;
                    Post(new{type="ack",requestId=request,state=_model.EditingState()});await QuoteNoticeAsync(generation);break;
                case "undo":if(!_model.Undo())Post(new{type="editing",state=_model.EditingState()});else await QuoteNoticeAsync(generation);break;
                case "realign":
                    var realigned=await _model.RealignAsync(m["mapId"]!.GetValue<int>(),m["keep"]!.GetValue<bool>());
                    if(generation==_generation)Post(new{type="realigned",requestId=request,message=realigned,state=_model.EditingState()});break;
                case "restoreOriginal":
                    var area=m["area"]!.AsObject();
                    _model.RestoreOriginal(m["mapId"]!.GetValue<int>(),area["x"]!.GetValue<int>(),area["y"]!.GetValue<int>(),area["width"]!.GetValue<int>(),area["height"]!.GetValue<int>(),m["layers"]!.AsArray().Select(n=>n!.GetValue<int>()).ToArray(),m["revision"]!.GetValue<int>());
                    Post(new{type="ack",requestId=request,state=_model.EditingState()});break;
                case "redo":if(!_model.Redo())Post(new{type="editing",state=_model.EditingState()});else await QuoteNoticeAsync(generation);break;
                case "save":var saved=await _model.SaveFromUiAsync();if(generation==_generation)Post(new{type="result",message=saved?.Message??"Bozza salvata.",state=_model.EditingState()});break;
                case "publish":var result=await _model.PublishAsync();if(generation==_generation)Post(new{type="result",message=result.Message??"Pubblicazione non completata.",status=result.Status.ToString(),state=_model.EditingState(),comparison=_model.ComparisonState()});break;
                case "revalidate":await _model.RevalidateAsync();if(generation==_generation)Post(new{type="revalidated",state=_model.EditingState()});break;
                case "toggleDetach":
                    _model.ViewState=m["viewState"]?.DeepClone() as JsonObject;
                    if(_model.IsDetached)await MapDrawingWindowCoordinator.AttachAsync(_model,captureState:false);
                    else MapDrawingWindowCoordinator.Detach(_model);
                    break;
                case "viewState":_model.ViewState=m["state"]?.DeepClone() as JsonObject;MapContextHost.Remember(_model.MapContext,_model.ViewState);break;
                case "clipboard":_model.Clipboard=m["clipboard"]?.DeepClone() as JsonObject;break;
            }
        }
        catch(Exception e){if(generation==_generation)Post(new{type="hostError",requestId=request,message=e.Message,state=_model.EditingState()});}
    }
}
