#if ZIAP_UI_SMOKE_TEST
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Tilesets;
using ZiapStudio.ViewModels;
using ZiapStudio.Views;

namespace ZiapStudio.Diagnostics;

internal static class TilesetUiSmoke
{
    private sealed class Maker:IRpgMakerProcessProvider{public bool IsRpgMakerRunning()=>false;}
    public static Window CreateWindow()
    {
        var root=Path.GetFullPath(Environment.GetEnvironmentVariable("ZIAP_TILESET_PROJECT")??throw new InvalidOperationException("Indicare il progetto isolato."));
        if(!root.Contains(Path.DirectorySeparatorChar+".codex-temp"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Il test richiede un progetto .codex-temp.");
        var output=Environment.GetEnvironmentVariable("ZIAP_TILESET_UI_OUTPUT")??Path.GetDirectoryName(root)!;Directory.CreateDirectory(output);
        var host=new Grid();var window=new Window{Title="ZIAP Studio · Tilesets UI smoke",Content=host};window.AppWindow.Resize(new SizeInt32(1540,1000));window.AppWindow.Move(new PointInt32(-20000,-20000));
        host.Loaded+=async(_,_)=>
        {
            WebView2? web=null;
            try
            {
                var f=new FileSystemService();var maker=new Maker();var coordinator=new ProjectWriteCoordinator(f,processMonitor:new RpgMakerProcessMonitor(maker));coordinator.OpenProject(root);
                var service=new TilesetWorkspaceService(f,new(f,coordinator),coordinator,new(maker,coordinator,"Tilesets"));
                var document=new TilesetWorkspaceDocument{Descriptor=new(){Id=new("tileset-smoke"),DisplayName="Tilesets",ResourceId=new("rpgmaker://database/tilesets")},ProjectPath=root};
                var model=new TilesetDocumentViewModel(document,service){ViewState=new(){["tilesetId"]=13}};
                var view=new TilesetDocumentView{DataContext=model};host.Children.Add(view);
                async Task Until(Func<Task<bool>> condition){for(var i=0;i<300;i++){if(await condition())return;await Task.Delay(100);}throw new TimeoutException("Tilesets native smoke timed out.");}
                async Task<bool> Ready(){web=Descendants(host).OfType<WebView2>().FirstOrDefault();return web?.CoreWebView2 is{} c&&await c.ExecuteScriptAsync("!!window.ZiapTilesetEditor?.state.data&&!ZiapTilesetEditor.state.loading&&!ZiapTilesetEditor.state.pending")=="true";}
                await Until(Ready);var core=web!.CoreWebView2;
                var tile=int.Parse(await core.ExecuteScriptAsync("ZiapTilesetEditor.state.selection[0][0]"));
                var original=JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root,"data/Tilesets.json")))!;var old=original[13]!["flags"]![tile]!.GetValue<int>();
                await core.ExecuteScriptAsync("document.querySelector('[data-native-tool=ladder]').click()");
                async Task<JsonObject> Point(double x,double y)=>JsonNode.Parse(await core.ExecuteScriptAsync($"(()=>{{const r=document.getElementById('stage').getBoundingClientRect(),z=ZiapTilesetEditor.state.zoom;return{{x:r.x+{x.ToString(System.Globalization.CultureInfo.InvariantCulture)}*z,y:r.y+{y.ToString(System.Globalization.CultureInfo.InvariantCulture)}*z}}}})()"))!.AsObject();
                async Task Mouse(string type,JsonObject p)=>await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",new JsonObject{["type"]=type,["x"]=p["x"]!.DeepClone(),["y"]=p["y"]!.DeepClone(),["button"]="left",["clickCount"]=1,["buttons"]=type=="mouseReleased"?0:1}.ToJsonString());
                var first=JsonNode.Parse(await core.ExecuteScriptAsync("ZiapTilesetAuthoring.layout(ZiapTilesetEditor.state.data.native[13],'A',48).records[0]"))!;
                var at=await Point(first["x"]!.GetValue<double>()+24,first["y"]!.GetValue<double>()+24);await Mouse("mousePressed",at);await Mouse("mouseReleased",at);
                await Until(async()=>await core.ExecuteScriptAsync("ZiapTilesetEditor.state.data.nativeDirty&&!ZiapTilesetEditor.state.pending")=="true");
                await core.ExecuteScriptAsync("document.getElementById('save').click()");await Until(async()=>await core.ExecuteScriptAsync("!ZiapTilesetEditor.state.pending&&!ZiapTilesetEditor.state.data.nativeDirty")=="true");
                var saved=JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root,"data/Tilesets.json")))!;if(saved[13]!["flags"]![tile]!.GetValue<int>()!=(old^32))throw new InvalidOperationException("Native flag write differs.");
                await core.ExecuteScriptAsync("document.querySelector('button[data-mode=pixel]').click();document.querySelector('[data-tool=rect]').click()");await Until(Ready);
                await core.ExecuteScriptAsync("document.querySelector('[data-tool=rect]').click()");
                var a=await Point(8,30);var b=await Point(39,44);await Mouse("mousePressed",a);await Mouse("mouseMoved",b);await Mouse("mouseReleased",b);
                await Until(async()=>await core.ExecuteScriptAsync("ZiapTilesetEditor.state.data.pixelDirty&&!ZiapTilesetEditor.state.pending")=="true");
                await core.ExecuteScriptAsync("document.getElementById('install-bridge').click()");await Until(async()=>await core.ExecuteScriptAsync("ZiapTilesetEditor.state.data.bridgeReady&&!ZiapTilesetEditor.state.pending")=="true");
                await core.ExecuteScriptAsync("document.getElementById('publish').click()");await Until(async()=>await core.ExecuteScriptAsync("ZiapTilesetEditor.state.data.pixelPublished&&!ZiapTilesetEditor.state.pending")=="true");
                var runtime=JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root,TilesetWorkspaceService.RuntimePath)))!;
                if(runtime["tilesets"]?["13"]?["tiles"]?[tile.ToString()]?["movement"]?["shapes"]?.AsArray().Count!=1)throw new InvalidOperationException("Pixel publication missing.");
                host.Children.Clear();await Task.Delay(100);host.Children.Add(new TilesetDocumentView{DataContext=model});await Until(Ready);core=web!.CoreWebView2;
                if(await core.ExecuteScriptAsync("ZiapTilesetEditor.state.mode==='pixel'&&ZiapTilesetEditor.state.tilesetId===13&&ZiapTilesetEditor.state.data.pixelPublished")!="true")throw new InvalidOperationException("Reopening lost mode or publication state.");
                using(var stream=new Windows.Storage.Streams.InMemoryRandomAccessStream())
                {await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);using var reader=new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));await reader.LoadAsync((uint)stream.Size);var image=new byte[(int)stream.Size];reader.ReadBytes(image);await File.WriteAllBytesAsync(Path.Combine(output,"webview.png"),image);}
                await File.WriteAllTextAsync(Path.Combine(output,"report.json"),JsonSerializer.Serialize(new{passed=true,nativePointerWrite=true,pixelPointerWrite=true,realPublication=true,reopen=true,nativeWebView2=core.Environment.BrowserVersionString}));
            }
            catch(Exception e)
            {
                await File.WriteAllTextAsync(Path.Combine(output,"failure.txt"),e.ToString());
                if(web?.CoreWebView2 is{} c)await File.WriteAllTextAsync(Path.Combine(output,"diagnostics.txt"),await c.ExecuteScriptAsync("JSON.stringify({notice:document.getElementById('notice')?.textContent,state:window.ZiapTilesetEditor?.state,loading:document.getElementById('loading')?.textContent})"));
            }
            finally{window.Close();Application.Current.Exit();}
        };return window;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent){for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var c=VisualTreeHelper.GetChild(parent,i);yield return c;foreach(var n in Descendants(c))yield return n;}}
}
#endif
