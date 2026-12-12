using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

public sealed partial class FusionWorldDocumentView : UserControl
{
    public event EventHandler<TilesetEditorRequestedEventArgs>? TilesetEditorRequested;
    public FusionWorldDocumentView()
    {
        InitializeComponent();
    }
    private void OpenTilesetEditor_Click(object sender,RoutedEventArgs e)
    {
        if(DataContext is FusionWorldDocumentViewModel {SelectedTileset: {} selected}&&sender is Button {Tag:string mode})
            TilesetEditorRequested?.Invoke(this,new(selected.Id,mode));
    }
}
public sealed class TilesetEditorRequestedEventArgs(int tilesetId,string mode):EventArgs
{
    public int TilesetId {get;}=tilesetId;
    public string Mode {get;}=mode;
}
