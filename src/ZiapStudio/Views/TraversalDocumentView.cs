using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

public sealed class TraversalDocumentView : UserControl
{
    private WebView2 _web = new() { DefaultBackgroundColor = Windows.UI.Color.FromArgb(255, 17, 20, 27) };
    private TraversalDocumentViewModel? _model;
    private bool _initialized, _closed;
    private int _generation;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public TraversalDocumentView()
    {
        Content = _web;
        Loaded += async (_, _) => await Initialize();
        DataContextChanged += async (_, _) => { if (IsLoaded && !ReferenceEquals(_model, DataContext)) { Release(); await Initialize(); } };
        Unloaded += (_, _) => Release();
    }
    private void Release()
    {
        _generation++; _closed = true; _initialized = false;
        if (_model is not null) { _model.PropertyChanged -= ModelChanged; _model.MapContext.Received -= ContextReceived; }
        _model = null; _web.Close();
    }
    private async Task Initialize()
    {
        if (_initialized || DataContext is not TraversalDocumentViewModel model) return;
        if (_closed) { _web = new() { DefaultBackgroundColor = Windows.UI.Color.FromArgb(255, 17, 20, 27) }; Content = _web; _closed = false; }
        _initialized = true; _model = model; model.PropertyChanged += ModelChanged; model.MapContext.Received += ContextReceived; var generation = _generation;
        try
        {
            await _web.EnsureCoreWebView2Async(); if (_closed || generation != _generation) return;
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false; core.Settings.AreHostObjectsAllowed = false; core.Settings.AreDefaultScriptDialogsEnabled = false; core.Settings.IsStatusBarEnabled = false;
            core.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny; core.NewWindowRequested += (_, a) => a.Handled = true;
            core.NavigationStarting += (_, a) => { if (!Uri.TryCreate(a.Uri, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host != "traversal.ziap") a.Cancel = true; };
            core.SetVirtualHostNameToFolderMapping("traversal.ziap", Path.Combine(AppContext.BaseDirectory, "Assets", "Traversal"), CoreWebView2HostResourceAccessKind.DenyCors);
            EditorUiAssets.Map(core); core.SetVirtualHostNameToFolderMapping("project.ziap", model.Document.ProjectPath, CoreWebView2HostResourceAccessKind.Allow);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, a) => { if (!Allowed(a.Request.Uri)) a.Response = core.Environment.CreateWebResourceResponse(null, 403, "Forbidden", ""); };
            core.WebMessageReceived += Message; core.Navigate("https://traversal.ziap/index.html");
        }
        catch (Exception e) { if (!_closed && generation == _generation) Content = new TextBlock { Text = "Quote: " + e.Message, Margin = new(24), TextWrapping = TextWrapping.Wrap }; }
    }
    internal static bool Allowed(string raw)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is "blob" or "data" or "about") return true;
        if (uri.Scheme != "https") return false;
        if (uri.Host == "traversal.ziap" || EditorUiAssets.IsAllowed(uri)) return true;
        if (uri.Host != "project.ziap") return false;
        var p = Uri.UnescapeDataString(uri.AbsolutePath).Replace('\\', '/'); if (p.Split('/').Any(s => s is "." or "..")) return false;
        return p is "/js/libs/pixi.js" or "/js/rmmz_core.js" or "/js/rmmz_managers.js" or "/data/System.json" or "/data/Tilesets.json" ||
            p.StartsWith("/img/tilesets/", StringComparison.Ordinal) && (p.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".png_", StringComparison.OrdinalIgnoreCase));
    }
    private void Post(object message) { if (!_closed) _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, Options)); }
    private void ModelChanged(object? sender, PropertyChangedEventArgs e) { if (_model is { } model) Post(new { type = "editing", state = model.EditingState() }); }
    private void ContextReceived(object? sender, EventArgs e) { if (_model is { } model) Post(new { type = "mapContext", payload = model.MapContext.Envelope }); }
    private async void Message(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_closed || _model is null || !Uri.TryCreate(args.Source, UriKind.Absolute, out var uri) || uri.Host != "traversal.ziap") return;
        var model = _model; var generation = _generation;
        try
        {
            if (args.WebMessageAsJson.Length > 4 * 1024 * 1024) throw new InvalidOperationException("Messaggio troppo grande.");
            var m = JsonNode.Parse(args.WebMessageAsJson)!.AsObject();
            if (MapPlaytestHost.Handles(m)) { var response = await MapPlaytestHost.HandleAsync(model.Document.ProjectPath, m, model.PlaytestSceneAsync); if (generation == _generation) Post(response); return; }
            if (await MapContextHost.HandleAsync(model.MapContext, m)) return;
            switch (m["type"]?.GetValue<string>())
            {
                case "ready": Post(new { type = "catalog", maps = model.MapList, parallaxes = model.Document.Parallaxes, runtimeInstalled = model.Document.RuntimeInstalled, needsNote = model.Document.EngineNeedsNote, viewState = model.ViewState, state = model.EditingState(), sharedContext = model.MapContext.Envelope, localContext = model.MapContext.Current, contextTools = model.MapContext.AvailableTools }); break;
                case "loadMap":
                    var id = m["mapId"]!.GetValue<int>(); var map = await model.MapAsync(id);
                    var drawing = await model.DrawingAsync(id);
                    if (generation == _generation) Post(new { type = "map", mapId = id, map, drawing });
                    break;
                case "edit": model.Apply(m["mapId"]!.GetValue<int>(), m["entry"]?.DeepClone() as JsonObject); break;
                case "enableMap":
                    var target = m["mapId"]!.GetValue<int>(); await model.EnableMapAsync(target);
                    if (generation == _generation) Post(new { type = "mapEnabled", mapId = target });
                    break;
                case "undo": model.Undo(); break;
                case "redo": model.Redo(); break;
                case "save":
                    var result = await model.SaveFromUiAsync();
                    if (generation == _generation) Post(new { type = "saved", state = model.EditingState(), message = result?.Message,
                        success = result?.Status is ZiapStudio.Services.Editing.DocumentSaveStatus.Saved or ZiapStudio.Services.Editing.DocumentSaveStatus.NoChanges });
                    break;
                case "viewState": model.ViewState = m["state"]?.DeepClone() as JsonObject; break;
            }
        }
        catch (Exception e) { if (!_closed && generation == _generation) Post(new { type = "error", message = e.Message, state = model.EditingState() }); }
    }
}
