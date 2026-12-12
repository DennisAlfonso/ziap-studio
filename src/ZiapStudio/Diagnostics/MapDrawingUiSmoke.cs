#if ZIAP_UI_SMOKE_TEST
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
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

internal static class MapDrawingUiSmoke
{
    private sealed class Maker : IRpgMakerProcessProvider
    {
        public bool Running;
        public bool IsRpgMakerRunning()=>Running;
    }
    public static Window CreateWindow()
    {
        var root=Path.GetFullPath(Environment.GetEnvironmentVariable("ZIAP_MAP_DRAWING_TEST_PROJECT")??throw new InvalidOperationException("Indicare il progetto isolato."));
        if(!root.Contains(Path.DirectorySeparatorChar+".codex-temp"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Il test richiede un progetto isolato.");
        var output=Path.GetDirectoryName(root)!;Directory.CreateDirectory(output);
        var window=new Window{Title="Disegno · verifica finestre"};window.AppWindow.Resize(new SizeInt32(1400,950));
        var host=new Grid{RequestedTheme=ElementTheme.Dark};window.Content=host;
        host.Loaded+=async(_,_)=>
        {
            window.AppWindow.Hide();MapDrawingDocumentViewModel? model=null;
            try
            {
                var files=new FileSystemService();var maker=new Maker();var coordinator=new ProjectWriteCoordinator(files,processMonitor:new RpgMakerProcessMonitor(maker));coordinator.OpenProject(root);
                var service=new MapDrawingWorkspaceService(files,new AtomicJsonFileWriter(files,coordinator),coordinator,new(maker,coordinator));
                var project=new ZiapProject{Id="drawing-native",Name="Drawing native lab",Path=root,ProjectType=KnownProjectTypes.RpgMakerMz};
                var descriptor=(await new MapDrawingIntegrationProvider(files).GetDocumentsAsync(project)).Single();
                var document=await service.LoadAsync(project,descriptor);model=new(document,service);model.ViewState=new(){["mapId"]=22};model.SaveHandler=async()=>await model.SaveAsync();
                var tab=DocumentTabViewModel.CreateMapDrawing(document,model);
                var view=new MapDrawingDocumentView{DataContext=model};host.Children.Add(view);
                async Task Until(Func<Task<bool>> condition)
                {
                    for(var i=0;i<250;i++){if(await condition())return;await Task.Delay(100);}
                    throw new TimeoutException("Map drawing native smoke timed out.");
                }
                async Task<WebView2> Ready(DependencyObject surface)
                {
                    WebView2? web=null;
                    await Until(async()=>{web=Descendants(surface).OfType<WebView2>().FirstOrDefault();return web?.CoreWebView2 is{} c&&await c.ExecuteScriptAsync("!!window.ZiapMapDrawingEditor?.state.model&&!ZiapMapDrawingEditor.state.loading&&!ZiapMapDrawingEditor.state.paletteLoading&&document.getElementById('notice').hidden")=="true";});
                    return web!;
                }
                async Task<string> Snapshot(WebView2 web)=>await web.CoreWebView2.ExecuteScriptAsync("JSON.stringify(ZiapMapDrawingEditor.exportViewState())");
                async Task CheckSnapshot(WebView2 web,string expected,string label)
                {
                    var actual=await Snapshot(web);
                    if(JsonNode.DeepEquals(JsonNode.Parse(JsonSerializer.Deserialize<string>(actual)!),JsonNode.Parse(JsonSerializer.Deserialize<string>(expected)!)))return;
                    await File.WriteAllTextAsync(Path.Combine(output,"expected-state.json"),expected);
                    await File.WriteAllTextAsync(Path.Combine(output,"actual-state.json"),actual);
                    throw new InvalidOperationException(label+" view state differs.");
                }
                var main=await Ready(view);
                await main.CoreWebView2.ExecuteScriptAsync("(()=>{const s=ZiapMapDrawingEditor.state;chrome.webview.postMessage({type:'edit',mapId:s.mapId,revision:s.revision,cells:[[2,2,3,s.map.tilesetId,1]]})})()");
                await Until(()=>Task.FromResult(model.IsDirty&&model.CanUndo));
                await main.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-sheet=\"D\"]').click()");
                await Until(async()=>await main.CoreWebView2.ExecuteScriptAsync("!ZiapMapDrawingEditor.state.paletteLoading")=="true");
                await main.CoreWebView2.ExecuteScriptAsync("ZiapMapDrawingEditor.setTool('ellipse');ZiapMapDrawingEditor.setLayer('2');document.getElementById('size').value='4';document.getElementById('size').dispatchEvent(new Event('change'));ZiapMapDrawingEditor.state.camera={x:24,y:-48,zoom:.75};ZiapMapDrawingEditor.rebuild();document.getElementById('grid').checked=false;document.getElementById('animations').checked=false");
                var expected=await Snapshot(main);
                await main.CoreWebView2.ExecuteScriptAsync("document.getElementById('detach').click()");
                await Until(()=>Task.FromResult(model.IsDetached&&MapDrawingWindowCoordinator.FindWindow(model) is not null));
                var detached=MapDrawingWindowCoordinator.FindWindow(model)!;detached.AppWindow.Hide();
                await File.WriteAllTextAsync(Path.Combine(output,"host-transfer.json"),model.ViewState!.ToJsonString());
                var external=await Ready((DependencyObject)detached.Content);
                if(Descendants(view).OfType<WebView2>().Any())throw new InvalidOperationException("Duplicate drawing renderer.");
                await CheckSnapshot(external,expected,"Detached");
                if(!model.IsDirty||!tab.CanUndo)throw new InvalidOperationException("Detached history lost.");
                await external.CoreWebView2.ExecuteScriptAsync("document.getElementById('undo').click()");await Until(()=>Task.FromResult(!model.IsDirty&&model.CanRedo));
                await external.CoreWebView2.ExecuteScriptAsync("document.getElementById('redo').click()");await Until(()=>Task.FromResult(model.IsDirty&&model.CanUndo));
                await external.CoreWebView2.ExecuteScriptAsync("document.getElementById('detach').click()");await Until(()=>Task.FromResult(!model.IsDetached));
                main=await Ready(view);await CheckSnapshot(main,expected,"Reattached");
                // Closing the native window returns the current view to the document.
                await main.CoreWebView2.ExecuteScriptAsync("document.getElementById('detach').click()");await Until(()=>Task.FromResult(model.IsDetached));
                detached=MapDrawingWindowCoordinator.FindWindow(model)!;detached.AppWindow.Hide();external=await Ready((DependencyObject)detached.Content);
                await external.CoreWebView2.ExecuteScriptAsync("ZiapMapDrawingEditor.state.camera.zoom=.6;ZiapMapDrawingEditor.rebuild()");expected=await Snapshot(external);
                await detached.ReattachAsync(captureState:true);await Until(()=>Task.FromResult(!model.IsDetached));main=await Ready(view);
                await CheckSnapshot(main,expected,"Native window close");
                // The MZ guard follows the shared session across window transfers.
                await main.CoreWebView2.ExecuteScriptAsync("document.getElementById('detach').click()");await Until(()=>Task.FromResult(model.IsDetached));
                detached=MapDrawingWindowCoordinator.FindWindow(model)!;detached.AppWindow.Hide();external=await Ready((DependencyObject)detached.Content);
                maker.Running=true;await Until(async()=>await external.CoreWebView2.ExecuteScriptAsync("ZiapMapDrawingEditor.state.safety.makerRunning")=="true");
                await external.CoreWebView2.ExecuteScriptAsync("document.getElementById('detach').click()");await Until(()=>Task.FromResult(!model.IsDetached));
                await Until(async()=>{main=Descendants(view).OfType<WebView2>().FirstOrDefault()!;return main?.CoreWebView2 is{} c&&await c.ExecuteScriptAsync("window.ZiapMapDrawingEditor?.state.safety.blocked===true")=="true";});
                maker.Running=false;await Until(async()=>await main.CoreWebView2.ExecuteScriptAsync("!ZiapMapDrawingEditor.state.safety.makerRunning")=="true");
                await main.CoreWebView2.ExecuteScriptAsync("document.getElementById('revalidate').click()");main=await Ready(view);
                await Until(async()=>await main.CoreWebView2.ExecuteScriptAsync("!ZiapMapDrawingEditor.state.safety.blocked")=="true");
                // Tab disposal closes the detached surface without reopening a renderer.
                await main.CoreWebView2.ExecuteScriptAsync("document.getElementById('detach').click()");await Until(()=>Task.FromResult(model.IsDetached));
                tab.Dispose();await Until(()=>Task.FromResult(MapDrawingWindowCoordinator.FindWindow(model) is null));
                if(!model.IsClosing||Descendants(view).OfType<WebView2>().Any())throw new InvalidOperationException("Document shutdown left a renderer alive.");
                await File.WriteAllTextAsync(Path.Combine(output,"report.json"),JsonSerializer.Serialize(new{passed=true,singleRenderer=true,detachReattach=true,viewStatePreserved=true,sharedHistory=true,nativeCloseCapture=true,makerSafetyPreserved=true,documentClose=true}));
            }
            catch(Exception e){await File.WriteAllTextAsync(Path.Combine(output,"failure.txt"),e.ToString());}
            finally{model?.CloseExternalSurfaces();window.Close();Application.Current.Exit();}
        };
        return window;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);yield return child;
            foreach(var nested in Descendants(child))yield return nested;
        }
    }
}
#endif
