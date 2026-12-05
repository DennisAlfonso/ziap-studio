using System.ComponentModel;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

internal sealed class LightingEditorWindow : Window
{
    private readonly LightingDocumentViewModel _model;
    private readonly LightingEditorView _editor;
    private bool _allowClose, _closing, _closed;

    public LightingEditorWindow(LightingDocumentViewModel model)
    {
        _model = model;
        _editor = new LightingEditorView { DataContext = model, RequestedTheme = ElementTheme.Dark };
        Content = _editor;
        AppWindow.SetIcon("Assets/AppIcon.ico");
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min(1600, Math.Max(900, area.Width - 100));
        var height = Math.Min(1000, Math.Max(620, area.Height - 100));
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        AppWindow.Closing += OnClosing;
        _model.PropertyChanged += OnModelChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            AppWindow.Closing -= OnClosing;
            _model.PropertyChanged -= OnModelChanged;
            _editor.ReleaseRenderer();
        };
        UpdateTitle();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null) UpdateTitle();
    }

    private void UpdateTitle()
    {
        var name = _model.Document.Maps.FirstOrDefault(map => map.Id == _model.SelectedMap?.MapId)?.DisplayName;
        Title = $"Illuminazione{(_model.IsDirty ? " *" : "")} — {name ?? Path.GetFileName(_model.Document.ProjectPath)}";
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
    }

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose) return;
        args.Cancel = true;
        await ReattachAsync(captureState: true);
    }

    public async Task ReattachAsync(bool captureState)
    {
        if (_closing || _closed) return;
        _closing = true;
        if (captureState) await _editor.CaptureViewStateAsync();
        if (_closed) return;
        _allowClose = true;
        Close();
    }

    public void CloseForDocument()
    {
        if (_closed) return;
        _allowClose = true;
        Close();
    }
}

internal static class LightingWindowCoordinator
{
    private static readonly Dictionary<LightingDocumentViewModel, LightingEditorWindow> Windows = [];

    public static void Detach(LightingDocumentViewModel model)
    {
        if (model.IsClosing) return;
        if (Windows.TryGetValue(model, out var existing)) { existing.BringToFront(); return; }
        var window = new LightingEditorWindow(model);
        EventHandler closeRequested = (_, _) => window.CloseForDocument();
        model.ExternalSurfacesCloseRequested += closeRequested;
        window.Closed += (_, _) =>
        {
            model.ExternalSurfacesCloseRequested -= closeRequested;
            Windows.Remove(model);
            model.SetDetached(false);
        };
        Windows.Add(model, window);
        try { model.SetDetached(true); window.Activate(); }
        catch { window.CloseForDocument(); throw; }
    }

    public static void Show(LightingDocumentViewModel model)
    {
        if (Windows.TryGetValue(model, out var window)) window.BringToFront(); else Detach(model);
    }

    public static Task AttachAsync(LightingDocumentViewModel model, bool captureState = true)
    {
        if (Windows.TryGetValue(model, out var window)) return window.ReattachAsync(captureState);
        model.SetDetached(false);
        return Task.CompletedTask;
    }
}
