using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Controlli: lo stato dello scontro in una frase, i problemi con il pulsante «Mostra» e
/// l'esito dell'ultima prova in gioco. Il dettaglio tecnico sta in Avanzate.
/// </summary>
public sealed partial class FusionBossChecksSection : UserControl
{
    public FusionBossChecksSection()
    {
        InitializeComponent();
        DataContextChanged += (_, args) =>
        {
            ViewModel = args.NewValue as FusionBossDocumentViewModel;
            Bindings.Update();
        };
    }

    public FusionBossDocumentViewModel? ViewModel { get; private set; }

    private void ShowDiagnostic_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null &&
            sender is FrameworkElement { DataContext: FusionBossDiagnosticViewModel diagnostic })
        {
            ViewModel.NavigateTo(diagnostic.NavigationTarget);
        }
    }

    private void OpenArena_Click(object sender, RoutedEventArgs e) =>
        ViewModel?.ShowSection(FusionBossSection.Arena);

    private void OpenRuntimeReview_Click(object sender, RoutedEventArgs e) =>
        ViewModel?.ShowAdvancedModule(FusionBossAdvancedModule.RuntimeReview);
}
