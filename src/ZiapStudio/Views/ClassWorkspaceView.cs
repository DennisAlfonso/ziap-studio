using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>Ospita la pagina Classi. La pagina disegna soltanto: non legge né scrive file del progetto.</summary>
public sealed class ClassWorkspaceView : UserControl
{
    private const string Host = "classes.ziap";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private WebView2 _web = NewSurface();
    private ClassWorkspaceViewModel? _model;
    private bool _ready;
    private bool _closed;
    private int _generation;

    public ClassWorkspaceView()
    {
        Content = _web;
        Loaded += async (_, _) => await Initialize();
        DataContextChanged += async (_, _) => { if (IsLoaded) await Initialize(); };
        Unloaded += (_, _) => Release();
    }

    private static WebView2 NewSurface() => new() { DefaultBackgroundColor = Windows.UI.Color.FromArgb(255, 24, 28, 34) };

    private void Release()
    {
        _generation++;
        if (_model is not null) _model.PropertyChanged -= Changed;
        _closed = true;
        _ready = false;
        _web.Close();
    }

    private async Task Initialize()
    {
        if (DataContext is not ClassWorkspaceViewModel model || ReferenceEquals(model, _model) && !_closed) return;
        if (_model is not null) _model.PropertyChanged -= Changed;
        if (_closed || _model is not null)
        {
            if (!_closed) _web.Close();
            _web = NewSurface();
            Content = _web;
        }
        _model = model;
        _closed = false;
        _ready = false;
        var generation = ++_generation;
        model.PropertyChanged += Changed;
        try
        {
            await _web.EnsureCoreWebView2Async();
            if (_closed || generation != _generation) return;
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "Assets"),
                CoreWebView2HostResourceAccessKind.DenyCors);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var resource) || resource.Scheme != "https" || resource.Host != Host
                    || !(resource.AbsolutePath is "/ClassWorkspace/index.html" or "/ClassWorkspace/classes.js" or "/ClassWorkspace/classes.css"
                        or "/Math/formula-renderer.js" or "/Math/formula-renderer.css"
                        or "/Math/katex-0.19.1/katex.min.js" or "/Math/katex-0.19.1/katex.min.css"
                        || System.Text.RegularExpressions.Regex.IsMatch(resource.AbsolutePath, @"^/Math/katex-0\.19\.1/fonts/KaTeX_[A-Za-z]+-[A-Za-z]+\.(woff2?|ttf)$")))
                    e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
            };
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri != $"https://{Host}/ClassWorkspace/index.html") e.Cancel = true;
            };
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += Message;
            _web.Source = new($"https://{Host}/ClassWorkspace/index.html");
        }
        catch (Exception e)
        {
            if (generation == _generation && !_closed)
                Content = new TextBlock { Text = "Workspace non disponibile: " + e.Message, TextWrapping = TextWrapping.Wrap, Margin = new(24) };
        }
    }

    private void Post()
    {
        if (_closed || !_ready || _model is null) return;
        _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "state", workspace = _model.Workspace, editor = _model.Editor }, JsonOptions));
    }

    private void Changed(object? sender, PropertyChangedEventArgs e) => Post();

    private static IReadOnlyList<ZiapStudio.Services.Fusion.Combat.CombatChange> Changes(JsonNode message) =>
        (message["changes"]?.AsArray() ?? []).Select(node => new ZiapStudio.Services.Fusion.Combat.CombatChange(
            node!["key"]!.GetValue<string>(), node["value"]?.ToString() ?? string.Empty)).ToArray();

    private void Reply(string type, object payload) =>
        _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { type, payload }, JsonOptions));

    private async void Message(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_closed || _model is null || args.Source != $"https://{Host}/ClassWorkspace/index.html") return;
        try
        {
            var message = JsonNode.Parse(args.WebMessageAsJson)!;
            switch (message["type"]?.GetValue<string>())
            {
                case "ready": _ready = true; Post(); break;
                case "reload": await _model.ReloadAsync(); break;
                case "protect":
                    _model.Protect(message["baselines"]!.AsArray().Select(name => name!.GetValue<string>()).ToArray());
                    break;
                case "unprotect": _model.Unprotect(message["baselines"]?.AsArray().Select(name => name!.GetValue<string>()).ToArray()); break;
                case "plan":
                    Reply("plan", await _model.PlanAsync(Changes(message)));
                    break;
                case "apply":
                    Reply("applied", await _model.ApplyAsync(Changes(message), message["label"]?.GetValue<string>() ?? "Modifica da Classi"));
                    Post();
                    break;
                case "undo": _model.Undo(); Post(); break;
                case "redo": _model.Redo(); Post(); break;
                case "save":
                    var saved = await _model.SaveAsync();
                    Reply("saved", new { status = saved.Status.ToString(), message = saved.Message, files = saved.Files, report = saved.ReportPath, ok = saved.IsSuccess });
                    Post();
                    break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or ZiapStudio.Services.Documents.DocumentLoadException)
        {
            // async void: l'errore va sulla pagina, non deve chiudere l'applicazione.
            _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "error", message = e.Message }, JsonOptions));
        }
    }
}
