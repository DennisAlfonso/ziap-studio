using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

public sealed class CollisionDocumentView : UserControl
{
    private WebView2 _web = CreateWebView();
    private static WebView2 CreateWebView() => new() { DefaultBackgroundColor = Windows.UI.Color.FromArgb(255, 17, 20, 27) };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private CollisionDocumentViewModel? _model;
    private bool _initialized, _closed;
    private int _generation;
    public CollisionDocumentView()
    {
        Content = _web;
        Loaded += async (_, _) => { if (_closed) ResetRenderer(); await InitializeAsync(); };
        DataContextChanged += async (_, _) => { if (IsLoaded && !ReferenceEquals(_model, DataContext)) { ResetRenderer(); await InitializeAsync(); } };
        Unloaded += (_, _) => { if (_model is not null) { _model.PropertyChanged -= ModelChanged; _model.MapContext.Received -= ContextReceived; } _closed = true; _web.Close(); };
    }
    private void ResetRenderer()
    {
        _generation++;
        if (_model is not null) { _model.PropertyChanged -= ModelChanged; _model.MapContext.Received -= ContextReceived; }
        if (_web.CoreWebView2 is { } core) core.WebMessageReceived -= OnMessage;
        if (!_closed) _web.Close();
        _web = CreateWebView(); Content = _web; _initialized = false; _closed = false; _model = null;
    }
    private async Task InitializeAsync()
    {
        if (_initialized || _closed || DataContext is not CollisionDocumentViewModel model) return;
        _initialized = true; _model = model;
        model.PropertyChanged += ModelChanged; model.MapContext.Received += ContextReceived;
        var generation = _generation;
        try
        {
            await _web.EnsureCoreWebView2Async();
            if (_closed || generation != _generation) return;
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.NavigationStarting += (_, args) => {
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "collisions.ziap") args.Cancel = true;
            };
            core.SetVirtualHostNameToFolderMapping("collisions.ziap", Path.Combine(AppContext.BaseDirectory, "Assets", "CollisionPreview"), CoreWebView2HostResourceAccessKind.DenyCors);
            EditorUiAssets.Map(core);
            core.SetVirtualHostNameToFolderMapping("project.ziap", model.Document.ProjectPath, CoreWebView2HostResourceAccessKind.Allow);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) => {
                if (!IsAllowedResource(args.Request.Uri, model.Document.Plugins.Where(p => p.Active && p.Name.EndsWith("YEP_EventHitboxResize", StringComparison.OrdinalIgnoreCase)).Select(p => p.SourcePath)))
                    args.Response = core.Environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
            };
            core.WebMessageReceived += OnMessage;
            core.ProcessFailed += (_, args) => Post(new { type = "hostError", message = $"Renderer interrotto: {args.ProcessFailedKind}. Riapri Collisioni." });
            _web.Source = new Uri("https://collisions.ziap/index.html");
        }
        catch (Exception e) { if (generation == _generation && !_closed) Content = new TextBlock { Text = "Collisioni non disponibili: " + e.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24) }; }
    }
    internal static bool IsAllowedResource(string raw, IEnumerable<string> pluginPaths)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is "blob" or "data" or "about") return true;
        if (uri.Scheme != "https") return false;
        if (uri.Host == "collisions.ziap") return true;
        if (EditorUiAssets.IsAllowed(uri)) return true;
        if (uri.Host != "project.ziap") return false;
        var path = Uri.UnescapeDataString(uri.AbsolutePath).Replace('\\', '/');
        if (path.Split('/').Any(s => s is "." or "..")) return false;
        return path == "/js/libs/pixi.js" || path == "/js/plugins.js" ||
            new[] { "core", "managers", "objects", "scenes", "sprites", "windows" }.Any(n => path == $"/js/rmmz_{n}.js") ||
            pluginPaths.Any(p => path == "/" + p) ||
            Regex.IsMatch(path, @"^/data/(System|Actors|Classes|Skills|Items|Weapons|Armors|Enemies|Troops|States|Animations|Tilesets|CommonEvents|MapInfos)\.json$") ||
            path is "/data/PKD_MapEnhancer/CollisionsDatabase.json" or "/data/PKD_MapEnhancer/LayersDatabase.json" or "/data/fusion/maps.json" ||
            path.StartsWith("/img/", StringComparison.Ordinal) && (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png_", StringComparison.OrdinalIgnoreCase));
    }
    private void ContextReceived(object? sender, EventArgs e) { if (_model is { } model) Post(new { type = "mapContext", payload = model.MapContext.Envelope }); }
    private void Post(object message) { if (!_closed) _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, JsonOptions)); }
    private void ModelChanged(object? sender, PropertyChangedEventArgs e) => Post(new { type = "editing", state = _model?.EditingState() });
    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        int? requestId = null;
        try
        {
            if (_closed || _model is null || !Uri.TryCreate(args.Source, UriKind.Absolute, out var origin) || origin.Host != "collisions.ziap") return;
            var generation = _generation;
            var message = JsonNode.Parse(args.WebMessageAsJson)!.AsObject();
            if (message["type"]?.GetValue<string>() == "mapContextNavigate" && message["viewState"] is JsonObject contextView) _model.ViewState = contextView.DeepClone().AsObject();
            if (MapNavigationHost.Handles(message)) { var navigationResponse=await MapNavigationHost.HandleAsync(_model.Document.ProjectPath, message); if(generation==_generation)Post(navigationResponse); return; }
            if (RegionRegistryHost.Handles(message)) { var regionResponse=await RegionRegistryHost.HandleAsync(_model.Document.ProjectPath, message); if(generation==_generation)Post(regionResponse); return; }
            if (await MapContextHost.HandleAsync(_model.MapContext, message)) return;
            if (MapPlaytestHost.Handles(message)) { var response = await MapPlaytestHost.HandleAsync(_model.Document.ProjectPath, message, _model.PlaytestSceneAsync); if (generation == _generation) Post(response); return; }
            requestId = message["requestId"]?.GetValue<int>();
            switch (message["type"]?.GetValue<string>())
            {
                case "ready": Post(new { type = "bootstrap", workspace = _model.Document, viewState = _model.ViewState, runtimeSnapshot = _model.RuntimeSnapshot, sharedContext = _model.MapContext.Envelope, localContext = _model.MapContext.Current, contextTools = _model.MapContext.AvailableTools }); break;
                case "loadMap":
                    var map = await _model.LoadMapAsync(message["mapId"]!.GetValue<int>());
                    if (generation != _generation) return;
                    Post(new { type = "map", requestId, data = map, editing = _model.EditingState() }); break;
                case "edit":
                    _model.Apply(message["mapId"]!.GetValue<int>(), message["tilesetId"]!.GetValue<int>(),
                        message["tw"]!.GetValue<int>(), message["th"]!.GetValue<int>(), message["variant"]!.AsObject(), message["revision"]!.GetValue<int>());
                    break;
                case "undo": _model.Undo(); ModelChanged(null, new(null)); break;
                case "actorProfile": _model.ApplyActor(message["actorId"]!.GetValue<int>(), message["profile"] as JsonObject, message["revision"]!.GetValue<int>()); break;
                case "redo": _model.Redo(); ModelChanged(null, new(null)); break;
                case "save":
                    var result = await _model.SaveFromUiAsync();
                    if (generation == _generation) Post(new { type = "saved", state = _model.EditingState(), message = result?.Message,
                        success = result?.Status is ZiapStudio.Services.Editing.DocumentSaveStatus.Saved or ZiapStudio.Services.Editing.DocumentSaveStatus.NoChanges });
                    break;
                case "publish":
                    var published = await _model.PublishFromUiAsync();
                    if (generation == _generation) Post(new { type = "published", state = _model.EditingState(), message = published?.Message,
                        success = published?.Status is ZiapStudio.Services.Editing.DocumentSaveStatus.Saved or ZiapStudio.Services.Editing.DocumentSaveStatus.NoChanges });
                    break;
                case "viewState": _model.ViewState = message["state"]?.DeepClone() as JsonObject; MapContextHost.Remember(_model.MapContext,_model.ViewState); break;
                case "reviewSources":
                    var review = await _model.ReviewSourcesAsync(message["allMaps"]?.GetValue<bool>() == true, message["archiveInvalid"]?.GetValue<bool>() == true);
                    if (generation == _generation) Post(new { type = "sourceReview", review });
                    break;
                case "revalidateSources":
                    var backup = await _model.CommitRevalidationAsync(message["token"]!.GetValue<string>());
                    if (generation == _generation) Post(new { type = "revalidated", backup });
                    break;
                case "exportDraft":
                    var exported = await _model.ExportDraftAsync();
                    if (generation == _generation) Post(new { type = "recoverySaved", path = exported });
                    break;
                case "restoreDraft":
                    if (message["draft"]!.ToJsonString().Length > 16 * 1024 * 1024) throw new InvalidOperationException("Bozza troppo grande.");
                    var recovered = await _model.RestoreDraftAsync(message["draft"]!.AsObject());
                    if (generation == _generation) Post(new { type = "draftRecovered", path = recovered, state = _model.EditingState() });
                    break;
                case "runtimeState": _model.RuntimeSnapshot = message["state"]?.DeepClone() as JsonObject; break;
            }
        }
        catch (Exception e) { Post(new { type = "hostError", requestId, message = e.Message, editing = _model?.EditingState() }); }
    }
}
