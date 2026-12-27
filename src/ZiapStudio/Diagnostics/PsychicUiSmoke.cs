#if ZIAP_UI_SMOKE_TEST
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.ViewModels;
using ZiapStudio.Views;

namespace ZiapStudio.Diagnostics;

/// <summary>
/// Ospita il vero editor Disegno su un progetto isolato finché non compare il file «stop»: lo scenario Risonanza Psichica
/// lo guida dall'esterno (tools/qa-psychic-resonance.mjs) con il debug remoto di WebView2.
/// </summary>
internal static class PsychicUiSmoke
{
    private sealed class NoMaker : IRpgMakerProcessProvider { public bool IsRpgMakerRunning()=>false; }
    public static Window CreateWindow()
    {
        var root=Path.GetFullPath(Environment.GetEnvironmentVariable("ZIAP_MAP_DRAWING_TEST_PROJECT")??throw new InvalidOperationException("Indicare il progetto isolato."));
        if(!root.Contains(Path.DirectorySeparatorChar+".codex-temp"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Il test richiede un progetto isolato.");
        var mapId=int.Parse(Environment.GetEnvironmentVariable("ZIAP_PSYCHIC_TEST_MAP")??"902");
        var output=Path.GetDirectoryName(root)!;
        var window=new Window{Title="Disegno · verifica Risonanza Psichica"};window.AppWindow.Resize(new SizeInt32(1400,950));
        var host=new Grid{RequestedTheme=ElementTheme.Dark};window.Content=host;
        host.Loaded+=async(_,_)=>
        {
            MapDrawingDocumentViewModel? model=null;
            try
            {
                var files=new FileSystemService();var maker=new NoMaker();var coordinator=new ProjectWriteCoordinator(files,processMonitor:new RpgMakerProcessMonitor(maker));coordinator.OpenProject(root);
                var service=new MapDrawingWorkspaceService(files,new AtomicJsonFileWriter(files,coordinator),coordinator,new(maker,coordinator));
                var project=new ZiapProject{Id="psychic-native",Name="Psychic native lab",Path=root,ProjectType=KnownProjectTypes.RpgMakerMz};
                var descriptor=(await new MapDrawingIntegrationProvider(files).GetDocumentsAsync(project)).Single();
                var document=await service.LoadAsync(project,descriptor);model=new(document,service);model.ViewState=new(){["mapId"]=mapId};model.SaveHandler=async()=>await model.SaveAsync();
                host.Children.Add(new MapDrawingDocumentView{DataContext=model});
                var stop=Path.Combine(output,"stop");
                for(var i=0;i<12000&&!File.Exists(stop);i++)await Task.Delay(100);
            }
            catch(Exception e){await File.WriteAllTextAsync(Path.Combine(output,"failure.txt"),e.ToString());}
            finally{model?.CloseExternalSurfaces();window.Close();Application.Current.Exit();}
        };
        return window;
    }
}
#endif
