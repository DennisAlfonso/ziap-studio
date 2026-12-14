using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace ZiapStudio.Views;

/// <summary>World and the map editors use the same palette and registry contract.</summary>
public sealed class RegionRegistryView : UserControl
{
    private WebView2 _web = CreateWebView();
    private static WebView2 CreateWebView()=>new() { DefaultBackgroundColor = Windows.UI.Color.FromArgb(255,24,33,45) };
    private string? _root;
    private bool _initialized, _closed;
    private readonly SemaphoreSlim _messages = new(1,1);
    public RegionRegistryView()
    {
        Content = _web; Loaded += async (_,_) => { if(_closed){_closed=false;_initialized=false;_web=CreateWebView();Content=_web;}await InitializeAsync(); }; Unloaded += (_,_) => { _closed=true; _web.Close(); };
        DataContextChanged+=async (_,_)=>
        {
            if(!IsLoaded||DataContext is not ViewModels.FusionWorldDocumentViewModel model||model.Document.ProjectPath==_root)return;
            _web.Close();_web=CreateWebView();Content=_web;_initialized=false;_closed=false;await InitializeAsync();
        };
    }
    private async Task InitializeAsync()
    {
        if (_initialized || _closed || DataContext is not ViewModels.FusionWorldDocumentViewModel model) return;
        _initialized=true; _root=model.Document.ProjectPath;
        try
        {
            var web=_web;await web.EnsureCoreWebView2Async(); if (_closed||!ReferenceEquals(web,_web)) return;
            var core=web.CoreWebView2; EditorUiAssets.Map(core);
            core.Settings.AreDevToolsEnabled=false;core.Settings.AreHostObjectsAllowed=false;core.Settings.IsZoomControlEnabled=false;
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.NavigationStarting+=(_,e)=>{if(e.Uri!="https://studio.ziap/EditorUi/region-registry.html")e.Cancel=true;};
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(_,e)=>{if(!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var uri)||!EditorUiAssets.IsAllowed(uri))e.Response=core.Environment.CreateWebResourceResponse(null,403,"Forbidden","");};
            core.WebMessageReceived+=OnMessage;_web.Source=new("https://studio.ziap/EditorUi/region-registry.html");
        }
        catch(Exception e){Content=new TextBlock{Text="Palette Regioni non disponibile: "+e.Message,TextWrapping=TextWrapping.Wrap,Margin=new(20)};}
    }
    private async void OnMessage(object? sender,CoreWebView2WebMessageReceivedEventArgs args)
    {
        await _messages.WaitAsync();
        try
        {
            if(_closed||_root is null||!ReferenceEquals(sender,_web.CoreWebView2)||args.Source!="https://studio.ziap/EditorUi/region-registry.html")return;
            if(JsonNode.Parse(args.WebMessageAsJson) is not JsonObject message)return;
            if(DataContext is ViewModels.FusionWorldDocumentViewModel model)
            {
                if(message["type"]?.GetValue<string>()=="regionRegistryViewState"){model.RegionPaletteState=message["state"]?.DeepClone() as JsonObject;return;}
                if(message["type"]?.GetValue<string>()=="regionRegistryReady")
                {_web.CoreWebView2?.PostWebMessageAsJson(new JsonObject{["type"]="regionRegistryRestore",["state"]=model.RegionPaletteState?.DeepClone()}.ToJsonString());return;}
            }
            if(RegionRegistryHost.Handles(message))
            {
                var web=_web;var response=await RegionRegistryHost.HandleAsync(_root,message);
                if(!_closed&&ReferenceEquals(web,_web))web.CoreWebView2?.PostWebMessageAsJson(response.ToJsonString());
            }
        }
        catch(Exception e){if(!_closed)_web.CoreWebView2?.PostWebMessageAsJson(new JsonObject{["type"]="regionRegistry",["error"]=e.Message}.ToJsonString());}
        finally{_messages.Release();}
    }
}
