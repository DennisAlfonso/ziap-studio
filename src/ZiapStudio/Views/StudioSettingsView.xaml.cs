using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.Platform.Windows;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

public sealed partial class StudioSettingsView : UserControl
{
    public StudioSettingsView() => InitializeComponent();
    public StudioUpdatesViewModel Model { get; private set; } = null!;
    public Func<Task<string?>>? PickDirectory { get; set; }
    public event EventHandler? BackRequested;
    public event EventHandler? SignInRequested;

    public void SetModel(StudioUpdatesViewModel model)
    {
        Model = model; DataContext = model;
        Model.PropertyChanged += Model_Changed;
        UpdateChannel();
    }
    private void Model_Changed(object? sender, PropertyChangedEventArgs e) { if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(Model.Channel)) UpdateChannel(); }
    private void UpdateChannel() => ChannelPicker.SelectedIndex = Model.Channel == "preview" ? 1 : 0;
    private void Channel_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (Model is not null && ChannelPicker.SelectedItem is ComboBoxItem { Tag: string channel }) Model.Channel = channel; }
    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, EventArgs.Empty);
    private void SignIn_Click(object sender, RoutedEventArgs e) => SignInRequested?.Invoke(this, EventArgs.Empty);
    private async void Check_Click(object sender, RoutedEventArgs e) => await Model.CheckAsync();
    private async void Download_Click(object sender, RoutedEventArgs e) => await Model.DownloadSelectedAsync();
    private async void Install_Click(object sender, RoutedEventArgs e) => await Model.InstallSelectedAsync();
    private void Cancel_Click(object sender, RoutedEventArgs e) => Model.Cancel();
    private async void Ignore_Click(object sender, RoutedEventArgs e) => await Model.ToggleIgnoredAsync();
    private async void ChooseDirectory_Click(object sender, RoutedEventArgs e) { if (PickDirectory is not null && await PickDirectory() is { } path) await Model.SetDownloadDirectoryAsync(path); }
    private async void OpenDirectory_Click(object sender, RoutedEventArgs e) => await OpenFolderAsync(Model.DownloadDirectory);
    private async void OpenDownload_Click(object sender, RoutedEventArgs e) => await OpenFolderAsync(Path.GetDirectoryName(Model.SelectedPackagePath)!);
    private async Task OpenFolderAsync(string path)
    {
        try { Directory.CreateDirectory(path); new WindowsShellService().OpenFolder(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { await new ContentDialog { XamlRoot = XamlRoot, Title = "Cartella non disponibile", Content = "Scegli un'altra cartella per i download.", CloseButtonText = "Chiudi" }.ShowAsync(); }
    }
    private async void RemoveDownload_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Rimuovere il download?", Content = "Verrà eliminato soltanto lo ZIP scaricato. Puoi scaricarlo nuovamente dal catalogo.", PrimaryButtonText = "Rimuovi", CloseButtonText = "Annulla" };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) Model.RemoveSelectedDownload();
    }
}
