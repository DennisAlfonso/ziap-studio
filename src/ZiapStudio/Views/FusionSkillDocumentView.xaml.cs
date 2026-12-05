using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

public sealed partial class FusionSkillDocumentView : UserControl
{
    public FusionSkillDocumentView()
    {
        InitializeComponent();
    }

    private void AddNoteTag_Click(object sender, RoutedEventArgs e) =>
        (DataContext as FusionSkillDocumentViewModel)?.AddNoteTag();
}
