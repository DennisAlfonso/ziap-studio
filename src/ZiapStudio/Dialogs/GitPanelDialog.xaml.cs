using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Dialogs;

public sealed partial class GitPanelDialog : ContentDialog
{
    public GitPanelDialog(GitPanelModel model)
    {
        Model = model;
        InitializeComponent();
        Loaded += async (_, _) => await Model.RefreshAsync();
    }

    public GitPanelModel Model { get; }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Model.RefreshAsync();

    private async void Fetch_Click(object sender, RoutedEventArgs e) => await Model.FetchAsync();

    private async void Sync_Click(object sender, RoutedEventArgs e) => await Model.SyncAsync();

    private async void Commit_Click(object sender, RoutedEventArgs e) => await Model.CommitAsync();

    private void ChangeSelection_Click(object sender, RoutedEventArgs e) => Model.NotifySelectionChanged();
}
