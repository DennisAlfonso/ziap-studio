using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using ZiapStudio.Core.Lighting;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>The browser owns rendering and controls; the desktop owns edits, history and filesystem commits.</summary>
public sealed class LightingEditorView : UserControl
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly WebView2 _web = new() { DefaultBackgroundColor = Windows.UI.Color.FromArgb(255, 16, 18, 24) };
    private readonly SemaphoreSlim _messages = new(1, 1);
    private LightingDocumentViewModel? _model;
    private bool _ready, _initialized, _handlingMessage, _released;
    private int _sentRevision = -1;

    public LightingEditorView()
    {
        Content = _web;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += async (_, _) => { if (IsLoaded) await InitializeAsync(); };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await InitializeAsync();
    private void OnUnloaded(object sender, RoutedEventArgs e) => ReleaseRenderer();

    internal void ReleaseRenderer()
    {
        if (_released) return;
        _released = true;
        if (_model is not null) { _model.PropertyChanged -= OnModelChanged; _model.MapContext.Received -= ContextReceived; }
        _model = null;
        // x:Load removes this view when switching documents. Release Chromium resources too.
        if (_web.CoreWebView2 is { } core) core.WebMessageReceived -= OnMessage;
        _web.Close();
    }

    internal async Task CaptureViewStateAsync()
    {
        var model = _model;
        if (!_ready || _released || model is null || _web.CoreWebView2 is not { } core) return;
        try
        {
            var json = await core.ExecuteScriptAsync("window.ZiapLightingEditor ? window.ZiapLightingEditor.exportViewState() : null")
                .AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            if (JsonNode.Parse(json) is JsonObject state && state["mapId"]?.GetValue<int>() == model.SelectedMap?.MapId)
                model.ViewState = state;
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or JsonException or System.Runtime.InteropServices.COMException)
        {
            // The edit session remains authoritative if Chromium is already shutting down.
            System.Diagnostics.Debug.WriteLine("Lighting view state: " + e.Message);
        }
    }

    private async Task InitializeAsync()
    {
        if (_released || DataContext is not LightingDocumentViewModel model) return;
        if (!ReferenceEquals(model, _model))
        {
            if (_model is not null) { _model.PropertyChanged -= OnModelChanged; _model.MapContext.Received -= ContextReceived; }
            _model = model; _model.PropertyChanged += OnModelChanged; _model.MapContext.Received += ContextReceived;
            if (_ready) SendBootstrap();
        }
        if (_initialized) return;
        _initialized = true;
        try
        {
            await _web.EnsureCoreWebView2Async();
            if (_released) return;
            var core = _web.CoreWebView2;
            EditorUiAssets.Map(core);
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.NavigationStarting += (_, args) =>
            {
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "lighting.ziap") args.Cancel = true;
            };
            core.SetVirtualHostNameToFolderMapping("lighting.ziap", Path.Combine(AppContext.BaseDirectory, "Assets", "LightingPreview"), CoreWebView2HostResourceAccessKind.DenyCors);
            core.SetVirtualHostNameToFolderMapping("project.ziap", model.Document.ProjectPath, CoreWebView2HostResourceAccessKind.Allow);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) =>
            {
                if (!IsAllowedResource(args.Request.Uri, model.Document.PluginName))
                    args.Response = core.Environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
            };
            core.WebMessageReceived += OnMessage;
            core.ProcessFailed += (_, args) => Post(new { type = "hostError", message = $"Renderer interrotto: {args.ProcessFailedKind}. Riapri Illuminazione." });
            _web.Source = new Uri("https://lighting.ziap/index.html");
        }
        catch (Exception e) { Content = new TextBlock { Text = "Illuminazione non disponibile: " + e.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24) }; }
    }

    internal static bool IsAllowedResource(string raw, string pluginName)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is "blob" or "data" or "about") return true;
        if (uri.Scheme != "https") return false;
        if (uri.Host == "lighting.ziap") return true;
        if (EditorUiAssets.IsAllowed(uri)) return true;
        if (uri.Host != "project.ziap") return false;
        var path = Uri.UnescapeDataString(uri.AbsolutePath).Replace('\\', '/');
        if (path.Split('/').Any(segment => segment is "." or "..")) return false;
        return path == "/js/libs/pixi.js" || path == "/js/plugins.js" ||
            new[] { "core", "managers", "objects", "scenes", "sprites", "windows" }.Any(name => path == $"/js/rmmz_{name}.js") ||
            path == "/js/plugins/" + pluginName + ".js" ||
            path.StartsWith("/data/", StringComparison.Ordinal) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/img/", StringComparison.Ordinal) && (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png_", StringComparison.OrdinalIgnoreCase));
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if(e.PropertyName == nameof(LightingDocumentViewModel.IsDetached))
        {
            if(_ready)Post(new {type="windowState",detached=_model?.IsDetached == true});
            return;
        }
        if (_ready && !_handlingMessage)
        {
            if(_sentRevision!=_model?.Revision)SendMap();
            else Post(new {type="ack",dirty=_model.IsDirty,canUndo=_model.CanUndo,canRedo=_model.CanRedo});
        }
    }
    private void ContextReceived(object? sender, EventArgs e) { if (_ready && _model is { } model) Post(new { type = "mapContext", payload = model.MapContext.Envelope }); }
    private void SendBootstrap() => Post(new { type = "bootstrap", workspace = _model!.Document, viewState = _model.ViewState, sharedContext = _model.MapContext.Envelope, localContext = _model.MapContext.Current, contextTools = _model.MapContext.AvailableTools, detached = _model.IsDetached });
    private void SendMap(string? selectedSourceKey = null, bool clearSelection = false, string? selectedTileKey = null)
    {
        if (_model?.SelectedMap is not { } map) return;
        _sentRevision = _model.Revision;
        Post(new { type = "map", mapId = map.MapId, map = map.WorkingState,
            hasMapDrawingData = File.Exists(Path.Combine(_model.Document.ProjectPath, ZiapStudio.Services.Maps.FusionMapRuntimeService.DataPath)),
            sources = map.GetSources().Select(s => new { s.Key, s.EventId, s.EventName, s.PageIndex, s.Tag, when = map.GetWhen(s.Key), actions = map.GetSourceActions(s.Key) }), commands = map.GetCommands(), tileRules = map.GetTileRules(), selectedSourceKey, selectedTileKey, clearSelection, dirty = _model.IsDirty, canUndo = _model.CanUndo, canRedo = _model.CanRedo });
    }
    private void Post(object message)
    {
        if (!_released) _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, JsonOptions));
    }
    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        await _messages.WaitAsync();
        _handlingMessage = true;
        try
        {
            if (_model is null || _released) return;
            if (!Uri.TryCreate(args.Source, UriKind.Absolute, out var origin) || origin.Host != "lighting.ziap") return;
            var message = JsonNode.Parse(args.WebMessageAsJson)!.AsObject();
            if (message["type"]?.GetValue<string>() == "mapContextNavigate" && message["viewState"] is JsonObject contextView) _model.ViewState = contextView.DeepClone().AsObject();
            if (MapNavigationHost.Handles(message)) { var navigationResponse=await MapNavigationHost.HandleAsync(_model.Document.ProjectPath, message); Post(navigationResponse); return; }
            if (RegionRegistryHost.Handles(message)) { Post(await RegionRegistryHost.HandleAsync(_model.Document.ProjectPath, message)); return; }
            if (await MapContextHost.HandleAsync(_model.MapContext, message)) return;
            if (MapPlaytestHost.Handles(message))
            {
                var response = await MapPlaytestHost.HandleAsync(_model.Document.ProjectPath, message, async id =>
                {
                    var current = _model.SelectedMap;
                    if (current is null || current.MapId != id || current.IsSaving) throw new InvalidOperationException("La mappa selezionata è cambiata o è occupata.");
                    static string Hash(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
                    if (Hash(await File.ReadAllBytesAsync(current.SourceSnapshot.SourcePath)) != current.SourceSnapshot.ContentHash ||
                        Hash(await File.ReadAllBytesAsync(_model.Document.PluginPath)) != _model.Document.PluginHash ||
                        Hash(await File.ReadAllBytesAsync(Path.Combine(_model.Document.ProjectPath, "js/plugins.js"))) != _model.Document.RegistryHash)
                        throw new InvalidOperationException("Mappa o plugin cambiati fuori da Studio. Riapri Illuminazione prima della prova.");
                    return new ZiapStudio.Services.Maps.MapPlaytestScene(id, current.WorkingState.DeepClone().AsObject(), Lighting: message["snapshot"]?.DeepClone() as JsonObject);
                });
                Post(response); return;
            }
            var type = message["type"]?.GetValue<string>();
            if (type == "ready") { _ready = true; SendBootstrap(); return; }
            if (type == "viewState") { _model.ViewState = message["state"]?.DeepClone() as JsonObject; MapContextHost.Remember(_model.MapContext,_model.ViewState); return; }
            if (type == "toggleDetach")
            {
                if(message["viewState"] is JsonObject state)_model.ViewState=(JsonObject)state.DeepClone();
                if(_model.IsDetached)await LightingWindowCoordinator.AttachAsync(_model,captureState:false);
                else LightingWindowCoordinator.Detach(_model);
                return;
            }
            if (type == "loadMap") { await _model.SelectMapAsync(message["mapId"]!.GetValue<int>()); SendMap(); return; }
            if (type == "save")
            {
                var result = await _model.SaveFromUiAsync();
                if(result is null)return;
                Post(new { type = "saved", ok = result.IsSuccess, message = result.Message ?? (result.IsSuccess ? "Mappe salvate." : "Salvataggio non riuscito.") });
            }
            else if (_model.SelectedMap is { } map)
            {
                if (message["mapId"]?.GetValue<int>() != map.MapId) throw new InvalidOperationException("La mappa selezionata è cambiata.");
                var gesture = message["gesture"]?.GetValue<string>();
                switch (type)
                {
                    case "tag": map.SetTag(message["key"]!.GetValue<string>(), message["tag"]!.GetValue<string>(), gesture); break;
                    case "addTileRule":
                        var tileKey = map.AddTileRule(message["settings"]!.Deserialize<LightingTileSettings>(JsonOptions)!,message["cell"]?.Deserialize<LightingTileCell>(JsonOptions));
                        SendMap(selectedTileKey: tileKey); break;
                    case "setTileRule":
                        map.SetTileRule(message["key"]!.GetValue<string>(), message["settings"]!.Deserialize<LightingTileSettings>(JsonOptions)!, gesture);
                        Post(new { type = "tileAck", tileRules = map.GetTileRules(), requestId = message["requestId"]?.GetValue<int>() }); break;
                    case "removeTileRule": map.RemoveTileRule(message["key"]!.GetValue<string>()); SendMap(); break;
                    case "migrateTileRule": map.MigrateTileRule(message["key"]!.GetValue<string>()); SendMap(); break;
                    case "paintRegions":
                        var painting = map.PaintRegions(message["regionId"]!.GetValue<int>(), message["cells"]!.Deserialize<LightingTileCell[]>(JsonOptions)!, message["replace"]?.GetValue<bool>() ?? false, message["eraseOnly"]?.GetValue<int>());
                        SendMap(); Post(new { type = "notice", message = $"{painting.Changed} caselle aggiornate · {painting.Protected} Regioni esistenti preservate." }); break;
                    case "deleteLight": map.DeleteLight(message["key"]!.GetValue<string>()); SendMap(clearSelection: true); break;
                    case "copyLight":
                        _model.LightClipboard = map.CaptureLightCopy(message["key"]!.GetValue<string>(), message["direction"]?.GetValue<int>());
                        _model.LightClipboardToken = Guid.NewGuid().ToString("N");
                        Post(new { type = "copyReady", mapId = map.MapId, token = _model.LightClipboardToken, eventId = _model.LightClipboard.EventId, requestId = message["requestId"]?.GetValue<string>() });
                        break;
                    case "pasteLight":
                        if (_model.LightClipboard is not { } copy || message["token"]?.GetValue<string>() != _model.LightClipboardToken)
                            throw new InvalidOperationException("La copia non è più disponibile. Premi nuovamente Copia.");
                        var copyParameters = _model.Document.Parameters;
                        var copiedKey = map.PasteLight(copy, message["x"]!.GetValue<int>(), message["y"]!.GetValue<int>(),
                            copyParameters.GetValueOrDefault("Kill Switch", "None"), bool.TryParse(copyParameters.GetValueOrDefault("Kill Switch Auto", "false"), out var copyAutoKill) && copyAutoKill);
                        SendMap(copiedKey);
                        break;
                    case "when":
                        var conditions = message["conditions"]!.Deserialize<LightingCondition[]>(JsonOptions) ?? throw new InvalidOperationException("Condizioni mancanti.");
                        var parameters = _model.Document.Parameters;
                        map.SetWhen(message["key"]!.GetValue<string>(), conditions,
                            parameters.GetValueOrDefault("Kill Switch", "None"), bool.TryParse(parameters.GetValueOrDefault("Kill Switch Auto", "false"), out var autoKill) && autoKill);
                        SendMap();
                        break;
                    case "command": map.SetCommandArguments(message["key"]!.GetValue<string>(), message["arguments"]!.AsObject(), gesture); break;
                    case "daynight": map.SetDaynight(message["enabled"]!.GetValue<bool>()); SendMap(); break;
                    case "addLight": map.AddLight(message["x"]!.GetValue<int>(), message["y"]!.GetValue<int>()); SendMap(); break;
                    case "attachLight":
                        var sourceKey = map.AddLightToEvent(message["eventId"]!.GetValue<int>(), message["pageIndex"]?.GetValue<int>());
                        SendMap(sourceKey);
                        break;
                    case "addAmbient": map.AddAmbient(message["color"]!.GetValue<string>()); SendMap(); break;
                    case "undo": _model.Undo(); SendMap(); break;
                    case "redo": _model.Redo(); SendMap(); break;
                    case "discard": map.Discard(); SendMap(); break;
                    case "capture":
                        var data = message["png"]!.GetValue<string>();
                        if (!data.StartsWith("data:image/png;base64,", StringComparison.Ordinal) || data.Length > 40_000_000) throw new InvalidOperationException("Immagine non valida.");
                        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zenkaiverse", "ZIAP Studio", "lighting-captures");
                        Directory.CreateDirectory(folder);
                        var path = Path.Combine(folder, $"Map{map.MapId:000}-{DateTime.Now:yyyyMMdd-HHmmssfff}.png");
                        await File.WriteAllBytesAsync(path, Convert.FromBase64String(data[22..]));
                        Post(new { type = "notice", message = "PNG salvato: " + path });
                        break;
                    case "playtest":
                        var playtest = new ZiapStudio.Services.Lighting.LightingPlaytestService();
                        var launch = await playtest.LaunchAsync(_model.Document, map, message["snapshot"]!.AsObject());
                        Post(new { type = "notice", message = "Playtest avviato con la scena corrente. F7 acquisisce PNG e stato; i file appariranno in " + launch });
                        break;
                }
            }
            Post(new { type = "ack", dirty = _model.IsDirty, canUndo = _model.CanUndo, canRedo = _model.CanRedo });
        }
        catch (Exception e)
        {
            Post(new { type = "hostError", message = e.Message });
            SendMap();
        }
        finally { _handlingMessage = false; _messages.Release(); }
    }
}
