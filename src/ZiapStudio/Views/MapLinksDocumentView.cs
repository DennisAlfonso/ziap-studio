using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

public sealed class MapLinksDocumentView : UserControl
{
    private WebView2 _web = new();
    private MapLinksDocumentViewModel? _model;
    private bool _initialized, _closed;
    private int _generation;
    private readonly SemaphoreSlim _messages = new(1, 1);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    public MapLinksDocumentView()
    {
        Content = _web; Loaded += async (_, _) => await Initialize();
        DataContextChanged += async (_, _) => { if (IsLoaded && !ReferenceEquals(_model, DataContext)) { Release(); await Initialize(); } };
        Unloaded += (_, _) => Release();
    }
    private void Release() { _generation++; _closed = true; _initialized = false; _web.Close(); }
    private async Task Initialize()
    {
        if (_initialized || DataContext is not MapLinksDocumentViewModel model) return;
        if (_closed) { _web = new(); Content = _web; _closed = false; }
        _initialized = true; _model = model; var generation = _generation;
        try
        {
            await _web.EnsureCoreWebView2Async(); if (_closed || generation != _generation) return;
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false; core.Settings.AreHostObjectsAllowed = false; core.Settings.AreDefaultScriptDialogsEnabled = false; core.Settings.IsStatusBarEnabled = false;
            core.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny; core.NewWindowRequested += (_, a) => a.Handled = true;
            core.NavigationStarting += (_, a) => { if (!Uri.TryCreate(a.Uri, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host != "maplinks.ziap") a.Cancel = true; };
            core.SetVirtualHostNameToFolderMapping("maplinks.ziap", Path.Combine(AppContext.BaseDirectory, "Assets/MapLinks"), CoreWebView2HostResourceAccessKind.DenyCors);
            EditorUiAssets.Map(core); core.SetVirtualHostNameToFolderMapping("project.ziap", model.Document.ProjectPath, CoreWebView2HostResourceAccessKind.Allow);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, a) => { if (!Allowed(a.Request.Uri)) a.Response = core.Environment.CreateWebResourceResponse(null, 403, "Forbidden", ""); };
            core.WebMessageReceived += Message; core.Navigate("https://maplinks.ziap/index.html");
        }
        catch (Exception e) { if (!_closed && generation == _generation) Content = new TextBlock { Text = "Collegamenti mappe: " + e.Message, Margin = new(24), TextWrapping = TextWrapping.Wrap }; }
    }
    private static bool Allowed(string raw)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is "blob" or "data" or "about") return true;
        if (uri.Scheme != "https") return false;
        if (uri.Host == "maplinks.ziap" || EditorUiAssets.IsAllowed(uri)) return true;
        if (uri.Host != "project.ziap") return false;
        var p = Uri.UnescapeDataString(uri.AbsolutePath).Replace('\\', '/'); if (p.Split('/').Any(s => s is "." or "..")) return false;
        return p is "/js/libs/pixi.js" or "/js/rmmz_core.js" or "/js/rmmz_managers.js" or "/data/System.json" or "/data/Tilesets.json" or "/data/fusion/maps.json" ||
            p.StartsWith("/img/tilesets/", StringComparison.Ordinal) && (p.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".png_", StringComparison.OrdinalIgnoreCase));
    }
    private void Post(object message) { if (!_closed) _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, Options)); }
    private async void Message(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_closed || _model is null || !Uri.TryCreate(args.Source, UriKind.Absolute, out var uri) || uri.Host != "maplinks.ziap") return;
        var model = _model; var generation = _generation; await _messages.WaitAsync();
        try
        {
            if (_closed || generation != _generation) return;
            if (args.WebMessageAsJson.Length > 1024 * 1024) throw new InvalidOperationException("Messaggio troppo grande.");
            var m = JsonNode.Parse(args.WebMessageAsJson)!.AsObject(); var type = m["type"]?.GetValue<string>();
            object? response = null;
            if (type == "ready") response = new { type = "catalog", catalog = model.Document.Catalog, viewState = model.ViewState };
            else if (type == "refresh") { await model.RefreshAsync(); response = new { type = "catalog", catalog = model.Document.Catalog }; }
            else if (type == "map") response = new { type, mapId = m["mapId"]!.GetValue<int>(), map = await model.MapAsync(m["mapId"]!.GetValue<int>()) };
            else if (type == "prepareReturn") response = new { type = "proposal", proposal = await model.PrepareAsync(m["linkId"]!.GetValue<string>(), m) };
            else if (type == "commitReturn") response = new { type = "created", created = await model.CommitAsync(m["token"]!.GetValue<string>()), catalog = model.Document.Catalog };
            else if (type == "revalidate") { await model.RevalidateAsync(); response = new { type = "validated" }; }
            else if (type == "openEvent") await model.OpenEventAsync(m["linkId"]!.GetValue<string>(), m["root"]?.GetValue<bool>() == true);
            else if (type == "viewState") model.ViewState = m["state"]?.DeepClone() as JsonObject;
            if (!_closed && generation == _generation && response is not null) Post(response);
        }
        catch (Exception e) { if (!_closed && generation == _generation) Post(new { type = "error", message = e.Message }); }
        finally { _messages.Release(); }
    }
}
