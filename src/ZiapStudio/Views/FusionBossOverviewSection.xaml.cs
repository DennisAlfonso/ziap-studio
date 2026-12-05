using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Panoramica: come si svolge lo scontro (grafo delle fasi) e il racconto della fase scelta.
/// È la pagina d'ingresso, pensata per chi vuole capire lo scontro senza leggere contratti.
/// </summary>
public sealed partial class FusionBossOverviewSection : UserControl
{
    private readonly FusionBossEditCommitter _committer;

    public FusionBossOverviewSection()
    {
        InitializeComponent();
        _committer = new FusionBossEditCommitter(() => ViewModel);
        DataContextChanged += (_, args) =>
        {
            ViewModel = args.NewValue as FusionBossDocumentViewModel;
            Bindings.Update();
        };
    }

    public FusionBossDocumentViewModel? ViewModel { get; private set; }

    private void OpenSequences_Click(object sender, RoutedEventArgs e) =>
        ViewModel?.ShowSequence(ViewModel.SelectedPhase?.DefaultSequence);

    private void Sequence_ItemClick(object sender, ItemClickEventArgs e) =>
        ViewModel?.ShowSequence(e.ClickedItem as FusionBossSequenceViewModel);

    private void Transition_ItemClick(object sender, ItemClickEventArgs e) =>
        ViewModel?.ShowPhase((e.ClickedItem as FusionBossTransitionViewModel)?.Target);

    private void EditField_TextChanged(object sender, TextChangedEventArgs e) => _committer.Touch();

    private void EditField_LostFocus(object sender, RoutedEventArgs e) => _committer.Flush();
}
