using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>Hosts one renderer, either here or in the detached document window.</summary>
public sealed class MapDrawingDocumentView : UserControl
{
    private readonly Grid _root=new();
    private MapDrawingDocumentViewModel? _model;
    private MapDrawingEditorView? _editor;
    public MapDrawingDocumentView()
    {
        Content=_root;Loaded+=(_,_)=>AttachModel();
        DataContextChanged+=(_,_)=>{if(IsLoaded)AttachModel();};
        Unloaded+=(_,_)=>{if(_model is not null)_model.PropertyChanged-=Changed;_model=null;ClearSurface();};
    }
    private void AttachModel()
    {
        var model=DataContext as MapDrawingDocumentViewModel;
        if(!ReferenceEquals(model,_model))
        {
            if(_model is not null)_model.PropertyChanged-=Changed;
            ClearSurface();_model=model;if(model is not null)model.PropertyChanged+=Changed;
        }
        RefreshSurface();
    }
    private void Changed(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is nameof(MapDrawingDocumentViewModel.IsDetached) or nameof(MapDrawingDocumentViewModel.IsClosing))RefreshSurface();
    }
    private void ClearSurface(){_editor?.ReleaseRenderer();_editor=null;_root.Children.Clear();}
    private void RefreshSurface()
    {
        if(_model is null||_model.IsClosing){ClearSurface();return;}
        if(!_model.IsDetached&&_editor is not null)return;
        ClearSurface();
        if(!_model.IsDetached){_editor=new(){DataContext=_model};_root.Children.Add(_editor);return;}
        var panel=new StackPanel{Spacing=14,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,MaxWidth=460,Margin=new Thickness(24)};
        panel.Children.Add(new TextBlock{Text="Disegno aperto in una finestra separata",FontSize=20,TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(new TextBlock{Text="Le modifiche e i comandi Salva, Annulla e Ripeti restano condivisi con questo documento.",TextWrapping=TextWrapping.Wrap,Opacity=.7});
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};
        var show=new Button{Content="Mostra finestra"};show.Click+=(_,_)=>{if(_model is{} model)MapDrawingWindowCoordinator.Show(model);};
        var attach=new Button{Content="Riaggancia a ZIAP Studio"};
        attach.Click+=async(_,_)=>{if(_model is not{} model)return;attach.IsEnabled=false;await MapDrawingWindowCoordinator.AttachAsync(model);};
        buttons.Children.Add(show);buttons.Children.Add(attach);panel.Children.Add(buttons);_root.Children.Add(panel);
    }
}
