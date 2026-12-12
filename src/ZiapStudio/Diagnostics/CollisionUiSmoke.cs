#if ZIAP_UI_SMOKE_TEST
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Collisions;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.ViewModels;
using ZiapStudio.Views;

namespace ZiapStudio.Diagnostics;

/// <summary>Opt-in native WebView2 test. No normal startup services or game writes.</summary>
internal static class CollisionUiSmoke
{
    public static Window CreateWindow()
    {
        var host = new Microsoft.UI.Xaml.Controls.Grid();
        var window = new Window { Title = "ZIAP Studio · Collision UI smoke", Content = host };
        window.AppWindow.Resize(new SizeInt32(1540, 1000));
        window.AppWindow.Move(new PointInt32(-20000, -20000));
        host.Loaded += async (_, _) =>
        {
            var output = Environment.GetEnvironmentVariable("ZIAP_COLLISION_UI_OUTPUT") ?? Path.Combine(AppContext.BaseDirectory, "collision-ui-smoke");
            Directory.CreateDirectory(output);
            var failurePath = Path.Combine(output, "failure.txt");
            if (File.Exists(failurePath)) File.Delete(failurePath);
            var diagnosticsPath = Path.Combine(output, "diagnostics.txt");
            if (File.Exists(diagnosticsPath)) File.Delete(diagnosticsPath);
            try
            {
                var root = Environment.GetEnvironmentVariable("ZIAP_COLLISION_PROJECT") ?? throw new InvalidOperationException("Set ZIAP_COLLISION_PROJECT.");
                var project = new ZiapProject { Id = "collision-ui", Name = "Collision UI test", ProjectType = KnownProjectTypes.RpgMakerMz, Path = root };
                var files = new FileSystemService();
                var publishTest = Environment.GetEnvironmentVariable("ZIAP_COLLISION_ALLOW_TEMP_PUBLISH") == "1";
                AtomicJsonFileWriter? writer = null;
                if (publishTest)
                {
                    var absolute = Path.GetFullPath(root);
                    if (!absolute.Contains(Path.DirectorySeparatorChar + ".codex-temp" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Publication smoke requires an isolated .codex-temp project.");
                    var coordinator = new ProjectWriteCoordinator(files); coordinator.OpenProject(root); writer = new(files, coordinator);
                }
                var service = new CollisionWorkspaceService(files, new(files), writer);
                var descriptor = (await new CollisionIntegrationProvider(files).GetDocumentsAsync(project)).Single();
                var document = await service.LoadAsync(project, descriptor);
                var model = new CollisionDocumentViewModel(document, service);
                var view = new CollisionDocumentView { DataContext = model }; host.Children.Add(view);
                WebView2? web = null;
                async Task Until(Func<Task<bool>> condition)
                {
                    for (var i = 0; i < 250; i++) { if (await condition()) return; await Task.Delay(100); }
                    throw new TimeoutException("Collision native WebView2 timed out.");
                }
                async Task<bool> Ready(int mapId)
                {
                    web = Descendants(view).OfType<WebView2>().FirstOrDefault();
                    if (web?.CoreWebView2 is not { } core) return false;
                    return await core.ExecuteScriptAsync($"!!window.ZiapCollisionEditor?.state.scene && !ZiapCollisionEditor.state.loading && ZiapCollisionEditor.state.mapId==={mapId}") == "true";
                }
                try { await Until(() => Ready(22)); }
                catch
                {
                    var diagnostics = web?.CoreWebView2 is { } core ? await core.ExecuteScriptAsync("JSON.stringify({url:location.href,editor:!!window.ZiapCollisionEditor,loading:document.getElementById('loading')?.textContent,notice:document.getElementById('notice')?.textContent})") : "No native WebView2 core";
                    await File.WriteAllTextAsync(Path.Combine(output, "diagnostics.txt"), diagnostics); throw;
                }
                var initial = await web!.CoreWebView2.ExecuteScriptAsync("JSON.stringify({maps:ZiapCollisionEditor.state.workspace.maps.length,sources:ZiapCollisionEditor.state.scene.records.length,notice:document.getElementById('notice').textContent})");
                // ExecuteScriptAsync does not await JavaScript promises: publish
                // the fetch result on the page and poll it through the real host.
                await web.CoreWebView2.ExecuteScriptAsync("window.__iconHostReady=null;fetch('https://studio.ziap/Icons/Ionicons/save-outline.svg').then(r=>window.__iconHostReady=r.ok).catch(()=>window.__iconHostReady=false)");
                await Until(async()=>await web.CoreWebView2.ExecuteScriptAsync("window.__iconHostReady===true&&!!window.ZiapEditorUi&&document.querySelectorAll('button[data-ui-icon]').length>20")=="true");
                await web.CoreWebView2.ExecuteScriptAsync("ZiapCollisionEditor.loadMap(30)"); await Until(() => Ready(30));
                var yepWidth = await web.CoreWebView2.ExecuteScriptAsync("ZiapCollisionEditor.state.scene.records.find(r=>r.id==='event:4:interaction').shape.width");
                if (yepWidth != "768") throw new InvalidOperationException("Native YEP geometry differs: " + yepWidth);
                await Task.Delay(250);
                if (model.ViewState?["mapId"]?.GetValue<int>() != 30) throw new InvalidOperationException("Host view state not persisted.");
                // Real WebView message -> host validation -> document dirty -> undo/redo. No project writes.
                await web.CoreWebView2.ExecuteScriptAsync("(()=>{const e=ZiapCollisionEditor,s=e.state;chrome.webview.postMessage({type:'edit',mapId:s.mapId,tilesetId:s.scene.tilesetId,tw:s.scene.tw,th:s.scene.th,revision:s.editing.revision,variant:{shapes:[{id:'native-smoke',label:'Fossa',channels:['movement'],shape:{type:'rect',x:10,y:12,width:19,height:7}}],groundOverrides:[]}})})()");
                await Until(async () => model.IsDirty && await web.CoreWebView2.ExecuteScriptAsync("!!document.querySelector('[data-source-id=\"draft:movement:native-smoke\"]')") == "true");
                if (!model.CanUndo || model.CanRedo) throw new InvalidOperationException("Host edit history missing.");
                await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('draft-undo').click()");
                await Until(() => Task.FromResult(!model.IsDirty && model.CanRedo));
                await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('draft-redo').click()");
                await Until(() => Task.FromResult(model.IsDirty && model.CanUndo));
                // Same live control, different document/model: it must recreate its renderer.
                view.DataContext = new CollisionDocumentViewModel(document, service);
                await Until(() => Ready(22));
                using (var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                {
                    await web!.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
                    using var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
                    await reader.LoadAsync((uint)stream.Size);
                    var image = new byte[(int)stream.Size]; reader.ReadBytes(image);
                    await File.WriteAllBytesAsync(Path.Combine(output, "webview.png"), image);
                }
                host.Children.Clear(); await Task.Delay(100);
                host.Children.Add(new CollisionDocumentView { DataContext = model });
                view = (CollisionDocumentView)host.Children[0];
                await Until(() => Ready(30));
                if (!model.IsDirty || await web!.CoreWebView2.ExecuteScriptAsync("!!document.querySelector('[data-source-id=\"draft:movement:native-smoke\"]')") != "true")
                    throw new InvalidOperationException("Reopening lost the collision draft.");
                model.Undo(); if (model.IsDirty) throw new InvalidOperationException("Undo did not restore clean state.");
                if (publishTest)
                {
                    var publishingModel = new CollisionDocumentViewModel(document, service); view.DataContext = publishingModel;
                    await Until(() => Ready(22));
                    await web!.CoreWebView2.ExecuteScriptAsync("(()=>{const s=ZiapCollisionEditor.state;chrome.webview.postMessage({type:'edit',mapId:22,tilesetId:13,tw:48,th:48,revision:s.editing.revision,variant:{shapes:[{id:'e2e-fossa',label:'Fossa',channels:['movement'],shape:{type:'rect',x:480,y:480,width:1,height:144}},{id:'e2e-projectiles',label:'Copertura proiettili',channels:['projectiles'],shape:{type:'rect',x:620,y:480,width:1,height:144}}],groundOverrides:[]}})})()");
                    await Until(async () => publishingModel.IsDirty && await web.CoreWebView2.ExecuteScriptAsync("!document.getElementById('draft-publish').disabled") == "true");
                    await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('draft-publish').click()");
                    await Until(async () => await web.CoreWebView2.ExecuteScriptAsync("ZiapCollisionEditor.state.editing.published===true") == "true");
                    if (publishingModel.IsDirty || !File.Exists(Path.Combine(root, CollisionRuntimeService.DataPath))) throw new InvalidOperationException("Native publication did not commit.");
                    // A normal RPG Maker edit invalidates only publication;
                    // the UI must retain the draft and complete a reviewed rebase.
                    var mapPath = Path.Combine(root,"data","Map022.json");
                    await File.AppendAllTextAsync(mapPath,"\n");
                    await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('reload').click()");
                    await Until(async()=>await web.CoreWebView2.ExecuteScriptAsync("!!ZiapCollisionEditor.state.editing.error&&!ZiapCollisionEditor.state.loading")=="true");
                    await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('review-map').click()");
                    await Until(async()=>await web.CoreWebView2.ExecuteScriptAsync("!!ZiapCollisionEditor.state.reviewToken")=="true");
                    var newHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(mapPath)));
                    await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('commit-review').click()");
                    await Until(async()=>await Ready(22)&&await web!.CoreWebView2.ExecuteScriptAsync($"ZiapCollisionEditor.state.sourceHash==='{newHash}'&&!ZiapCollisionEditor.state.editing.error")=="true");
                    if(!Directory.EnumerateFiles(Path.Combine(root,".ziap","collisions","backups"),"*.json").Any())throw new InvalidOperationException("Recovery backup missing.");
                    await web!.CoreWebView2.ExecuteScriptAsync("(()=>{const panel=document.getElementById('actor-profile');const inputs=panel.querySelectorAll('input');inputs[2].value='12';[...panel.querySelectorAll('button')].find(b=>b.textContent==='Assegna corpo').click()})()");
                    await Until(async()=>await web.CoreWebView2.ExecuteScriptAsync("ZiapCollisionEditor.state.editing.actors?.[1]?.body.radius===12&&ZiapCollisionEditor.state.scene.records.find(r=>r.id==='actor:1:aCollider').shape.radius===12")=="true");
                    await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('draft-publish').click()");
                    await Until(async()=>await web.CoreWebView2.ExecuteScriptAsync("ZiapCollisionEditor.state.editing.published===true")=="true");
                    var runtime=System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root,CollisionRuntimeService.DataPath)))!;
                    if(runtime["actors"]?["1"]?["body"]?["radius"]?.GetValue<int>()!=12)throw new InvalidOperationException("Actor profile was not published.");
                }
                await File.WriteAllTextAsync(Path.Combine(output, "report.json"), JsonSerializer.Serialize(new {
                    passed = true, initial, yepWidth = 768, modelSwitch = true, reopenRestoresMap = true, draftHostEditing = true, nativePublication = publishTest,
                    nativeRecovery = publishTest, actorProfilePublication = publishTest, sharedIconHost = true, nativeWebView2 = web!.CoreWebView2.Environment.BrowserVersionString }));
            }
            catch (Exception e) {
                await File.WriteAllTextAsync(Path.Combine(output, "failure.txt"), e.ToString());
                var failedWeb=Descendants(host).OfType<WebView2>().FirstOrDefault();
                if(failedWeb?.CoreWebView2 is { } failedCore)
                    await File.WriteAllTextAsync(Path.Combine(output,"diagnostics.txt"),await failedCore.ExecuteScriptAsync("JSON.stringify({notice:document.getElementById('notice')?.textContent,editing:window.ZiapCollisionEditor?.state.editing,scenario:window.ZiapCollisionEditor?.state.scenario,actor:document.getElementById('actor-profile')?.innerText,body:window.ZiapCollisionEditor?.state.scene?.records.find(r=>r.id==='actor:1:aCollider')})"));
            }
            finally { window.Close(); Application.Current.Exit(); }
        };
        return window;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
#endif
