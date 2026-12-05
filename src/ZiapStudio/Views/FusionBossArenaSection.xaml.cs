using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Arena: l'anteprima occupa tutto lo spazio disponibile; sopra restano solo i tre
/// selettori che servono davvero (arena, mappa, prova registrata). Fase e sequenza
/// arrivano dalla barra comune del workspace.
/// </summary>
public sealed partial class FusionBossArenaSection : UserControl
{
    private FusionBossDocumentViewModel? _subscribed;

    public FusionBossArenaSection()
    {
        InitializeComponent();
        DataContextChanged += (_, args) =>
        {
            ViewModel = args.NewValue as FusionBossDocumentViewModel;
            Subscribe();
            Bindings.Update();
            UpdatePreviewSurface();
        };
        Loaded += (_, _) =>
        {
            Subscribe();
            UpdatePreviewSurface();
        };
        Unloaded += (_, _) => Unsubscribe();
    }

    public FusionBossDocumentViewModel? ViewModel { get; private set; }

    private void Subscribe()
    {
        if (ReferenceEquals(_subscribed, ViewModel))
        {
            return;
        }
        Unsubscribe();
        ReleaseEmbeddedPreview();
        _subscribed = ViewModel;
        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void Unsubscribe()
    {
        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged -= ViewModel_PropertyChanged;
        }
        _subscribed = null;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(FusionBossDocumentViewModel.IsArenaPreviewDetached))
        {
            UpdatePreviewSurface();
        }
    }

    private void UpdatePreviewSurface()
    {
        var detached = ViewModel?.IsArenaPreviewDetached == true;
        EmbeddedArenaPreviewHost.Visibility = detached ? Visibility.Collapsed : Visibility.Visible;
        DetachedArenaPreviewPlaceholder.Visibility = detached ? Visibility.Visible : Visibility.Collapsed;

        if (detached || ViewModel is null)
        {
            ReleaseEmbeddedPreview();
            return;
        }
        if (EmbeddedArenaPreviewHost.Children.Count == 0)
        {
            EmbeddedArenaPreviewHost.Children.Add(new FusionArenaPreviewView
            {
                DataContext = ViewModel,
            });
        }
    }

    /// <summary>Libera il renderer WebView2: senza, resterebbe un processo orfano.</summary>
    private void ReleaseEmbeddedPreview()
    {
        if (EmbeddedArenaPreviewHost.Children.FirstOrDefault() is FusionArenaPreviewView preview)
        {
            preview.ReleaseRenderer();
        }
        EmbeddedArenaPreviewHost.Children.Clear();
    }

    private void ArenaCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel is not null &&
            e.AddedItems.FirstOrDefault() is FusionBossArenaViewModel arena &&
            !ReferenceEquals(ViewModel.SelectedArena, arena))
        {
            ViewModel.SelectedArena = arena;
        }
    }

    private void MapCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel is not null &&
            e.AddedItems.FirstOrDefault() is FusionBossMapSceneViewModel map &&
            !ReferenceEquals(ViewModel.SelectedMap, map))
        {
            ViewModel.SelectedMap = map;
        }
    }

    private void TraceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel is not null &&
            e.AddedItems.FirstOrDefault() is FusionRuntimeTraceViewModel trace &&
            !ReferenceEquals(ViewModel.SelectedRuntimeTrace, trace))
        {
            ViewModel.SelectedRuntimeTrace = trace;
        }
    }

    private async void RefreshTraces_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            await ViewModel.ReloadRuntimeTracesAsync();
        }
    }

    private void OpenPreviewWindow_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }
        if (ViewModel.IsArenaPreviewDetached)
        {
            FusionArenaPreviewWindowCoordinator.Show(ViewModel);
        }
        else
        {
            FusionArenaPreviewWindowCoordinator.Detach(ViewModel);
        }
    }

    private void ShowDetachedPreview_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            FusionArenaPreviewWindowCoordinator.Show(ViewModel);
        }
    }

    private void AttachPreview_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            FusionArenaPreviewWindowCoordinator.Attach(ViewModel);
        }
    }
}
