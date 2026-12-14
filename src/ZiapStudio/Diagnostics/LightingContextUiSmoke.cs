#if ZIAP_UI_SMOKE_TEST
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Collisions;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Lighting;
using ZiapStudio.ViewModels;
using ZiapStudio.Views;

namespace ZiapStudio.Diagnostics;

/// <summary>Exercises the real WebView2 virtual hosts, including the missing optional Fusion Maps database.</summary>
internal static class LightingContextUiSmoke
{
    public static Window CreateWindow()
    {
        var root=Path.GetFullPath(Environment.GetEnvironmentVariable("ZIAP_LIGHTING_CONTEXT_PROJECT")??throw new InvalidOperationException("Indicare il progetto isolato."));
        if(!root.Contains(Path.DirectorySeparatorChar+".codex-temp"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Il test richiede un progetto isolato.");
        var output=Path.GetDirectoryName(root)!;var host=new Grid();var window=new Window{Title="Contesto Collisioni → Illuminazione",Content=host};
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1540,1000));window.AppWindow.Move(new(-20000,-20000));
        host.Loaded+=async(_,_)=>
        {
            window.AppWindow.Hide();
            try
            {
                File.Delete(Path.Combine(output,"report.json"));File.Delete(Path.Combine(output,"failure.txt"));
                var native=new[]{"data/Map042.json","data/Tilesets.json","js/plugins.js"};
                async Task<string[]> Hashes()=>await Task.WhenAll(native.Select(async p=>Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(root,p))))));
                var before=await Hashes();if(File.Exists(Path.Combine(root,"data/fusion/maps.json")))throw new IOException("La fixture deve essere priva del database opzionale.");
                var files=new FileSystemService();var registry=new RpgMakerPluginRegistryService(files);
                var project=new ZiapProject{Id="lighting-context",Name="Lighting context",Path=root,ProjectType=KnownProjectTypes.RpgMakerMz};
                var collisionService=new CollisionWorkspaceService(files,registry);var collisionDocument=await collisionService.LoadAsync(project,new());
                var collision=new CollisionDocumentViewModel(collisionDocument,collisionService){ViewState=new(){["mapId"]=42}};
                var lightingService=new LightingWorkspaceService(files,registry);var lighting=new LightingDocumentViewModel(await lightingService.LoadAsync(project,new()),lightingService);
                JsonObject? transferred=null;
                collision.MapContext.Navigate=(tool,context)=>
                {
                    if(tool!="lighting")throw new InvalidOperationException("Destinazione inattesa.");
                    transferred=context.DeepClone().AsObject();lighting.MapContext.Receive(context);host.Children.Clear();host.Children.Add(new LightingEditorView{DataContext=lighting});return Task.CompletedTask;
                };
                host.Children.Add(new CollisionDocumentView{DataContext=collision});
                WebView2? Web()=>Descendants(host).OfType<WebView2>().FirstOrDefault();
                async Task Until(string expression)
                {
                    for(var i=0;i<450;i++)
                    {
                        if(Web()?.CoreWebView2 is{} core)
                        {
                            if(await core.ExecuteScriptAsync(expression)=="true")return;
                            var notice=await core.ExecuteScriptAsync("document.getElementById('notice')?.textContent||''");
                            if(notice.Contains("Failed to fetch",StringComparison.Ordinal))throw new IOException(notice);
                        }
                        await Task.Delay(100);
                    }
                    throw new TimeoutException("Contesto nativo non applicato: "+(Web()?.CoreWebView2 is{} c?await c.ExecuteScriptAsync("document.body.innerText.slice(0,2000)"):"nessun renderer"));
                }
                await Until("!!window.ZiapCollisionEditor?.state.scene&&ZiapCollisionEditor.state.mapId===42&&!ZiapCollisionEditor.state.loading&&!document.getElementById('map-context').disabled");
                await Web()!.CoreWebView2.ExecuteScriptAsync("document.getElementById('map-context').click();document.querySelector('[data-context-tool=lighting]').click()");
                await Until("!!window.ZiapLightingEditor?.sharedContext.capture()&&ZiapLightingEditor.state.mapId===42&&!ZiapLightingEditor.sharedContext.pending&&!ZiapLightingEditor.state.loading");
                // The renderer's acknowledgement is a separate native message after the script result.
                for(var i=0;lighting.MapContext.Incoming is not null&&i<100;i++)await Task.Delay(20);
                if(transferred is null||lighting.MapContext.Incoming is not null)
                {
                    var details=await Web()!.CoreWebView2.ExecuteScriptAsync("JSON.stringify({notice:document.getElementById('notice').textContent,pending:ZiapLightingEditor.sharedContext.pending,current:ZiapLightingEditor.sharedContext.current})");
                    throw new IOException("Il contesto non è stato confermato. "+details+" · incoming="+lighting.MapContext.Incoming?.ToJsonString());
                }
                // Applying a scenario uses the same optional-file policy as initial map loading.
                await Web()!.CoreWebView2.ExecuteScriptAsync("document.getElementById('variables').value='{\"2\":17}';document.getElementById('apply-state').click()");
                await Until("!!window.ZiapLightingEditor?.sharedContext.capture()&&$gameVariables.value(2)===17&&document.getElementById('notice').textContent.indexOf('Failed to fetch')<0");
                if(!before.SequenceEqual(await Hashes())||File.Exists(Path.Combine(root,"data/fusion/maps.json")))throw new IOException("Il test ha modificato i file nativi.");
                await File.WriteAllTextAsync(Path.Combine(output,"report.json"),JsonSerializer.Serialize(new{passed=true,nativeWebView2=true,from="collisions",to="lighting",mapId=42,optionalDatabaseAbsent=true,contextAcknowledged=true,scenarioApplied=true,nativeFilesPreserved=true}));
            }
            catch(Exception e){await File.WriteAllTextAsync(Path.Combine(output,"failure.txt"),e.ToString());}
            finally{host.Children.Clear();window.Close();Application.Current.Exit();}
        };
        return window;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var nested in Descendants(child))yield return nested;}
    }
}
#endif
