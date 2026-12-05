using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Avanzate: i moduli per chi lavora sui contratti JSON e sul runtime. Tutto ciò che
/// richiede ID, frame o JSON grezzo sta qui, lontano dal flusso quotidiano.
/// </summary>
public sealed partial class FusionBossAdvancedSection : UserControl
{
    private FusionBossDocumentViewModel? _subscribed;
    private bool _syncing;

    public FusionBossAdvancedSection()
    {
        InitializeComponent();
        DataContextChanged += (_, args) =>
        {
            ViewModel = args.NewValue as FusionBossDocumentViewModel;
            Subscribe();
            Bindings.Update();
            QueueSync();
        };
        Loaded += (_, _) =>
        {
            Subscribe();
            QueueSync();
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
        if (args.PropertyName is
            nameof(FusionBossDocumentViewModel.ActiveAdvancedModule) or
            nameof(FusionBossDocumentViewModel.RuntimeAttackComparisons) or
            nameof(FusionBossDocumentViewModel.SelectedRuntimeAttack))
        {
            QueueSync();
        }
    }

    private void QueueSync() => DispatcherQueue.TryEnqueue(SyncSelection);

    private void SyncSelection()
    {
        if (ViewModel is null)
        {
            return;
        }
        _syncing = true;
        try
        {
            var moduleIndex = (int)ViewModel.ActiveAdvancedModule;
            if (ModuleList.SelectedIndex != moduleIndex)
            {
                ModuleList.SelectedIndex = moduleIndex;
            }
            if (!ReferenceEquals(ComparisonList.SelectedItem, ViewModel.SelectedRuntimeAttack))
            {
                ComparisonList.SelectedItem = ViewModel.SelectedRuntimeAttack;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ModuleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || ViewModel is null || ModuleList.SelectedIndex < 0)
        {
            return;
        }
        ViewModel.ActiveAdvancedModule = (FusionBossAdvancedModule)ModuleList.SelectedIndex;
    }

    private void ComparisonList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || ViewModel is null)
        {
            return;
        }
        if (e.AddedItems.FirstOrDefault() is FusionRuntimeAttackComparisonViewModel comparison &&
            !ReferenceEquals(ViewModel.SelectedRuntimeAttack, comparison))
        {
            ViewModel.SelectedRuntimeAttack = comparison;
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

    private void ApplyStepJson_Click(object sender, RoutedEventArgs e) => ViewModel?.ApplyStepJson();

    private void OpenExecutionNodeSequence_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.CanOpenSelectedExecutionTimeline == true)
        {
            ViewModel.ShowSection(FusionBossSection.Sequences);
        }
    }

    private void EditDeclaration_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.SelectedRuntimeAttack is not null)
        {
            ViewModel.ShowAdvancedModule(FusionBossAdvancedModule.StepData);
        }
    }

    private void ShowRuntimeInArena_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.SelectedRuntimeAttack is not null)
        {
            ViewModel.ShowSection(FusionBossSection.Arena);
        }
    }

    private async void OpenDocumentation_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }
        try
        {
            await FusionBossDocumentationWindowCoordinator.ShowAsync(ViewModel.ProjectPath);
        }
        catch (Exception exception)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Documentazione non disponibile",
                Content = exception.Message,
                CloseButtonText = "Chiudi",
            };
            await dialog.ShowAsync();
        }
    }
}
