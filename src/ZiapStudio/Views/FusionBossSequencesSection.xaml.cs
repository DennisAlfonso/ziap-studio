using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Sequenze di una fase: elenco semplice, linea del tempo e azioni scritte in italiano.
/// L'elenco e il pannello dell'azione si sincronizzano a mano con il ViewModel, così una
/// selezione fatta altrove (timeline, arena, Pre-Flight) si riflette qui senza cicli.
/// </summary>
public sealed partial class FusionBossSequencesSection : UserControl
{
    private readonly FusionBossEditCommitter _committer;
    private FusionBossDocumentViewModel? _subscribed;
    private bool _syncing;

    public FusionBossSequencesSection()
    {
        InitializeComponent();
        _committer = new FusionBossEditCommitter(() => ViewModel);
        DataContextChanged += (_, args) =>
        {
            ViewModel = args.NewValue as FusionBossDocumentViewModel;
            Subscribe();
            Bindings.Update();
            QueueSelectionSync();
        };
        Loaded += (_, _) =>
        {
            Subscribe();
            QueueSelectionSync();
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
            nameof(FusionBossDocumentViewModel.VisibleSequences) or
            nameof(FusionBossDocumentViewModel.SelectedSequence) or
            nameof(FusionBossDocumentViewModel.TimelineSteps) or
            nameof(FusionBossDocumentViewModel.SelectedTimelineStep))
        {
            QueueSelectionSync();
        }
    }

    /// <summary>
    /// Rimanda l'allineamento al termine della notifica corrente: x:Bind deve prima aver
    /// aggiornato gli elenchi, altrimenti la selezione verrebbe applicata a dati vecchi.
    /// </summary>
    private void QueueSelectionSync() => DispatcherQueue.TryEnqueue(SyncSelection);

    private void SyncSelection()
    {
        if (ViewModel is null)
        {
            return;
        }
        _syncing = true;
        try
        {
            if (!ReferenceEquals(SequenceList.SelectedItem, ViewModel.SelectedSequence))
            {
                SequenceList.SelectedItem = ViewModel.SelectedSequence;
            }
            if (!ReferenceEquals(StepList.SelectedItem, ViewModel.SelectedTimelineStep))
            {
                StepList.SelectedItem = ViewModel.SelectedTimelineStep;
            }
            if (ViewModel.SelectedTimelineStep is { } step)
            {
                StepList.ScrollIntoView(step);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SequenceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || ViewModel is null)
        {
            return;
        }
        if (e.AddedItems.FirstOrDefault() is FusionBossSequenceViewModel sequence &&
            !ReferenceEquals(ViewModel.SelectedSequence, sequence))
        {
            ViewModel.SelectedSequence = sequence;
        }
    }

    private void StepList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || ViewModel is null)
        {
            return;
        }
        if (e.AddedItems.FirstOrDefault() is FusionBossTimelineStepViewModel step &&
            !ReferenceEquals(ViewModel.SelectedTimelineStep, step))
        {
            ViewModel.SelectedTimelineStep = step;
        }
    }

    private void BackToOverview_Click(object sender, RoutedEventArgs e) =>
        ViewModel?.ShowSection(FusionBossSection.Overview);

    private void ShowInArena_Click(object sender, RoutedEventArgs e) =>
        ViewModel?.ShowSection(FusionBossSection.Arena);

    private void EditField_TextChanged(object sender, TextChangedEventArgs e) => _committer.Touch();

    private void EditField_LostFocus(object sender, RoutedEventArgs e) => _committer.Flush();
}
