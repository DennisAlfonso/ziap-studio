using System.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Dialogs;

public sealed partial class GitCloneProgressDialog : ContentDialog, INotifyPropertyChanged
{
    private readonly CancellationTokenSource _cancellation;

    public GitCloneProgressDialog(GitCloneProgressModel model, string destination, CancellationTokenSource cancellation)
    {
        Model = model;
        Destination = $"Destinazione: {destination}";
        _cancellation = cancellation;
        InitializeComponent();
        model.PropertyChanged += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SpeedAndEta)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public GitCloneProgressModel Model { get; }

    public string Destination { get; }

    public string SpeedAndEta => string.Join(
        "  ·  ",
        new[] { Model.SpeedText, Model.EtaText }.Where(text => text.Length > 0));

    private void Cancel_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (!Model.CanCancel)
        {
            args.Cancel = true; // l'estrazione finale non è interrompibile
            return;
        }

        _cancellation.Cancel();
    }
}
