using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Dialogs;

public sealed partial class GitPanelDialog : ContentDialog
{
    private string? _undoHeadSha;
    public GitPanelDialog(GitPanelModel model)
    {
        Model = model;
        InitializeComponent();
        Loaded += async (_, _) => await Model.RefreshAsync();
    }

    public GitPanelModel Model { get; }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Model.RefreshAsync();

    private async void Fetch_Click(object sender, RoutedEventArgs e) => await Model.FetchAsync();

    private async void Pull_Click(object sender, RoutedEventArgs e) => await Model.PullAsync();

    private async void Merge_Click(object sender, RoutedEventArgs e) => await Model.MergeAsync();

    private async void Push_Click(object sender, RoutedEventArgs e) => await Model.PushAsync();

    private async void Sync_Click(object sender, RoutedEventArgs e) => await Model.SyncAsync();

    private async void Commit_Click(object sender, RoutedEventArgs e) => await Model.CommitAsync();

    private async void PrepareRemoteReset_Click(object sender, RoutedEventArgs e) => await Model.PrepareRemoteResetAsync();

    private async void ApplyRemoteReset_Click(object sender, RoutedEventArgs e) => await Model.ApplyRemoteResetAsync();

    private void CancelRemoteReset_Click(object sender, RoutedEventArgs e) => Model.CancelRemoteReset();

    private void SelectAll_Click(object sender, RoutedEventArgs e) => Model.SelectAllChanges(true);

    private void SelectNone_Click(object sender, RoutedEventArgs e) => Model.SelectAllChanges(false);

    private void UndoCommit_Click(object sender, RoutedEventArgs e)
    {
        _undoHeadSha = Model.LastCommitSha;
        UndoConfirmationText.Text = $"Annullare il commit {_undoHeadSha[..7]} «{Model.LastCommitMessage}»? " +
            "File e modifiche rimarranno sul computer. Prima viene verificato che il commit non sia già pubblicato su origin.";
        UndoConfirmation.IsOpen = true;
    }

    private async void ConfirmUndo_Click(object sender, RoutedEventArgs e)
    {
        var sha = _undoHeadSha;
        _undoHeadSha = null;
        UndoConfirmation.IsOpen = false;
        if (sha is not null) await Model.UndoLastCommitAsync(sha);
    }

    private void CancelUndo_Click(object sender, RoutedEventArgs e)
    {
        _undoHeadSha = null;
        UndoConfirmation.IsOpen = false;
    }
}
