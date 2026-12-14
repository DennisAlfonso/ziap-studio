using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Windows.Storage.Pickers;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>Hosts the character appearance editor: the page draws, the view model owns rules and files.</summary>
public sealed class CharacterAppearanceView : UserControl
{
    private const string Host = "appearance.ziap";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private WebView2 _web = NewSurface();
    private CharacterAppearanceViewModel? _model;
    private bool _ready;
    private bool _closed;
    private int _generation;

    public CharacterAppearanceView()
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
        if (DataContext is not CharacterAppearanceViewModel model || ReferenceEquals(model, _model) && !_closed) return;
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
            core.Settings.IsZoomControlEnabled = false;
            core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "Assets/CharacterAppearance"),
                CoreWebView2HostResourceAccessKind.DenyCors);
            EditorUiAssets.Map(core);
            core.NavigationStarting += (_, e) =>
            {
                if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != Host) e.Cancel = true;
            };
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += Message;
            _web.Source = new($"https://{Host}/index.html");
        }
        catch (Exception e)
        {
            if (generation == _generation && !_closed)
                Content = new TextBlock { Text = "Editor non disponibile: " + e.Message, TextWrapping = TextWrapping.Wrap, Margin = new(24) };
        }
    }

    private void Post(bool sheets = false)
    {
        if (_closed || !_ready || _model is null) return;
        _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(_model.State(sheets), JsonOptions));
    }

    // Saving from the Studio toolbar changes the dirty state shown by the page.
    private void Changed(object? sender, PropertyChangedEventArgs e) => Post();

    private async void Message(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_closed || _model is null || !Uri.TryCreate(args.Source, UriKind.Absolute, out var uri) || uri.Host != Host) return;
        var model = _model;
        var generation = _generation;
        var sheets = false;
        try
        {
            var message = JsonNode.Parse(args.WebMessageAsJson)!.AsObject();
            switch (message["type"]?.GetValue<string>())
            {
                case "ready": _ready = true; sheets = true; break;
                case "mode": model.SetMode(message["mode"]!.GetValue<string>()); break;
                case "selection": model.Select(message); break;
                case "rule":
                    model.SetRule(message["source"]!.GetValue<string>(), message["layer"]!.GetValue<string>(), message["rule"]!.AsObject());
                    break;
                case "addFile":
                    var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId) { CommitButtonText = "Aggiungi" };
                    picker.FileTypeFilter.Add(".aseprite");
                    picker.FileTypeFilter.Add(".ase");
                    if (await picker.PickSingleFileAsync() is not { } file) return;
                    if (message["attack"]?.GetValue<bool>() == true) await model.AddAttackSourceAsync(file.Path);
                    else await model.AddSourceAsync(file.Path);
                    sheets = true;
                    break;
                case "removeFile": model.RemoveSource(message["source"]!.GetValue<string>()); sheets = true; break;
                case "removeAttackFile": model.RemoveAttackSource(message["source"]!.GetValue<string>()); sheets = true; break;
                case "assign":
                    model.Assign(message["moves"]!.AsArray().Select(m => m!.GetValue<string>()).ToArray(), message["clip"]!.GetValue<string>());
                    sheets = true;
                    break;
                case "animation":
                    model.SetAnimation(message["clip"]!.GetValue<string>(), message["legs"]?.GetValue<int>(),
                        message["layer"]?.GetValue<string>(), message["role"]?.GetValue<string>());
                    sheets = true;
                    break;
                case "reload": await model.ReloadSourcesAsync(); sheets = true; break;
                case "save": await model.SaveFromUiAsync(); break;
                case "export": await model.ExportAsync(); sheets = true; break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or InvalidDataException or ArgumentException)
        {
            // async void: report on the page instead of crashing the application.
            model.Report(false, e.Message);
        }
        if (generation == _generation) Post(sheets);
    }
}
