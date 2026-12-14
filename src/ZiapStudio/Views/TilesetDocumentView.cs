using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using ZiapStudio.Core.Documents;
using ZiapStudio.Platform.Windows;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

public sealed class TilesetDocumentView : UserControl
{
    private WebView2 _web=new(){DefaultBackgroundColor=Windows.UI.Color.FromArgb(255,24,28,34)};
    private TilesetDocumentViewModel? _model;
    private bool _ready,_closed;
    private int _generation;
    private readonly DispatcherTimer _timer=new(){Interval=TimeSpan.FromSeconds(1)};
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);
    public TilesetDocumentView()
    {
        Content=_web;Loaded+=async(_,_)=>await Initialize();DataContextChanged+=async(_,_)=>{if(IsLoaded)await Initialize();};
        Unloaded+=(_,_)=>Release();_timer.Tick+=(_,_)=>_model?.RefreshSafety();
    }
    private void Release(){_timer.Stop();_generation++;if(_model is not null)_model.PropertyChanged-=Changed;_closed=true;_ready=false;_web.Close();}
    private async Task Initialize()
    {
        if(DataContext is not TilesetDocumentViewModel model||ReferenceEquals(model,_model)&&!_closed)return;
        if(_model is not null)_model.PropertyChanged-=Changed;
        if(_closed||_model is not null){if(!_closed)_web.Close();_web=new(){DefaultBackgroundColor=Windows.UI.Color.FromArgb(255,24,28,34)};Content=_web;}
        _model=model;_closed=false;_ready=false;var generation=++_generation;model.PropertyChanged+=Changed;
        try
        {
            await _web.EnsureCoreWebView2Async();if(_closed||generation!=_generation)return;var core=_web.CoreWebView2;
            core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultScriptDialogsEnabled=false;core.Settings.AreHostObjectsAllowed=false;core.Settings.IsStatusBarEnabled=false;core.Settings.IsZoomControlEnabled=false;
            core.SetVirtualHostNameToFolderMapping("tilesets.ziap",Path.Combine(AppContext.BaseDirectory,"Assets/TilesetEditor"),CoreWebView2HostResourceAccessKind.DenyCors);
            EditorUiAssets.Map(core);core.SetVirtualHostNameToFolderMapping("project.ziap",model.Document.ProjectPath,CoreWebView2HostResourceAccessKind.Allow);
            core.NavigationStarting+=(_,e)=>{if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.Host!="tilesets.ziap")e.Cancel=true;};
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(_,e)=>{if(!AllowedResource(e.Request.Uri))e.Response=core.Environment.CreateWebResourceResponse(null,403,"Forbidden","");};
            core.WebMessageReceived+=Message;_web.Source=new("https://tilesets.ziap/index.html");_timer.Start();
        }
        catch(Exception e){if(generation==_generation&&!_closed)Content=new TextBlock{Text="Tilesets non disponibile: "+e.Message,TextWrapping=TextWrapping.Wrap,Margin=new(24)};}
    }
    internal static bool AllowedResource(string raw)
    {
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var uri))return false;
        if(uri.Scheme is "blob" or "data" or "about")return true;if(uri.Scheme!="https")return false;
        if(uri.Host=="tilesets.ziap"||EditorUiAssets.IsAllowed(uri))return true;
        if(uri.Host!="project.ziap")return false;var path=Uri.UnescapeDataString(uri.AbsolutePath);
        if(path.Split('/').Any(s=>s is "." or ".."))return false;
        return path=="/js/rmmz_core.js"||path=="/js/libs/pixi.js"||path.StartsWith("/img/tilesets/",StringComparison.Ordinal)&&(path.EndsWith(".png",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".png_",StringComparison.OrdinalIgnoreCase));
    }
    private void Post(object message){if(!_closed)_web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message,JsonOptions));}
    private void Changed(object? sender,PropertyChangedEventArgs e){if(_ready){if(e.PropertyName==nameof(TilesetDocumentViewModel.ViewState))Post(new{type="select",viewState=_model?.ViewState});else Post(new{type="state",state=_model?.EditingState()});}}
    private async void Message(object? sender,CoreWebView2WebMessageReceivedEventArgs args)
    {
        if(_closed||_model is null||!Uri.TryCreate(args.Source,UriKind.Absolute,out var uri)||uri.Host!="tilesets.ziap")return;
        var model=_model;var generation=_generation;
        try
        {
            var m=JsonNode.Parse(args.WebMessageAsJson)!.AsObject();if(args.WebMessageAsJson.Length>8*1024*1024)throw new InvalidOperationException("Operazione troppo grande.");
            switch(m["type"]?.GetValue<string>())
            {
                case "ready":var bootstrap=await model.BootstrapAsync();if(generation!=_generation)return;_ready=true;Post(bootstrap);break;
                case "mode":model.SetMode(m["mode"]!.GetValue<string>());break;
                case "viewState":model.ViewState=m["state"]?.DeepClone().AsObject();return;
                case "addTileset":var added=model.AddTileset(m["revision"]!.GetValue<int>());if(generation==_generation)Post(new{type="tilesetAdded",tilesetId=added,state=model.EditingState()});return;
                case "tileset":model.UpdateTileset(m["tilesetId"]!.GetValue<int>(),m["changes"]!.AsObject(),m["revision"]!.GetValue<int>());if(generation==_generation)Post(new{type="tilesetUpdated",state=model.EditingState()});return;
                case "refreshImages":model.RefreshImages();if(generation==_generation)Post(new{type="imagesRefreshed",state=model.EditingState()});return;
                case "openTilesetsFolder":
                    try
                    {
                        new WindowsShellService().OpenFolder(Path.GetFullPath(Path.Combine(model.Document.ProjectPath,"img","tilesets")));
                        if(generation==_generation)Post(new{type="tilesetsFolderOpened",ok=true});
                    }
                    catch(Exception e)
                    {
                        if(generation==_generation)Post(new{type="tilesetsFolderOpened",ok=false,message="Impossibile aprire la cartella tilesets: "+e.Message});
                    }
                    return;
                case "flags":model.ApplyFlags(JsonSerializer.Deserialize<TilesetFlagEdit[]>(m["changes"]!.ToJsonString(),JsonOptions)!,m["revision"]!.GetValue<int>());break;
                case "pixel":model.ApplyPixel(m["tilesetId"]!.GetValue<int>(),m["changes"]!.AsObject(),m["revision"]!.GetValue<int>());break;
                case "undo":model.Undo();break;case "redo":model.Redo();break;
                case "save":var result=await model.SaveFromUiAsync();if(generation==_generation)Post(new{type="result",ok=result?.Status is Services.Editing.DocumentSaveStatus.Saved or Services.Editing.DocumentSaveStatus.NoChanges,message=result?.Message??"Modifiche salvate.",state=model.EditingState()});return;
                case "publish":await model.PublishAsync();if(generation==_generation)Post(new{type="result",ok=true,message="Pixel-Free applicato. Riavvia o ricarica il playtest.",state=model.EditingState()});return;
                case "install":await model.InstallBridgeAsync();break;
                case "revalidate":await model.RevalidateAsync();break;
                case "rebase":var backup=await model.RebasePixelAsync(m["tilesetId"]!.GetValue<int>());if(generation==_generation)Post(new{type="result",ok=true,message="Profilo riallineato. Copia precedente: "+backup,state=model.EditingState()});return;
                case "export":var recovery=await model.ExportRecoveryAsync();if(generation==_generation)Post(new{type="result",ok=true,message="Copia del lavoro creata: "+recovery,state=model.EditingState()});return;
            }
            if(generation==_generation&&_ready)Post(new{type="ack",state=model.EditingState()});
        }
        catch(Exception e){if(generation==_generation)Post(new{type="error",message=e.Message,state=model.EditingState()});}
    }
}
