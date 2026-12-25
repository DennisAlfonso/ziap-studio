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
using ZiapStudio.Services.Traversal;
using ZiapStudio.ViewModels;
using ZiapStudio.Views;

namespace ZiapStudio.Diagnostics;

/// <summary>Stampo con le quote nella pagina Disegno vera: salva, posa, annulla, ripeti. Solo su copie di prova.</summary>
internal static class MapStampUiSmoke
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool IsRpgMakerRunning() => false; }
    public static Window CreateWindow()
    {
        var root = Path.GetFullPath(Environment.GetEnvironmentVariable("ZIAP_TRAVERSAL_PROJECT") ?? throw new InvalidOperationException("Indicare il progetto isolato."));
        if (!root.Contains("scratchpad", StringComparison.OrdinalIgnoreCase)) throw new IOException("La prova scrive solo su un progetto isolato.");
        var output = Path.GetFullPath(Environment.GetEnvironmentVariable("ZIAP_TRAVERSAL_UI_OUTPUT") ?? Path.GetDirectoryName(root)!);
        Directory.CreateDirectory(output);
        var window = new Window { Title = "Disegno · stampi con quote" }; window.AppWindow.Resize(new SizeInt32(1500, 1000));
        var host = new Grid { RequestedTheme = ElementTheme.Dark }; window.Content = host;
        host.Loaded += async (_, _) =>
        {
            window.AppWindow.Hide(); var checks = new List<string>();
            try
            {
                var files = new FileSystemService(); var coordinator = new ProjectWriteCoordinator(files, processMonitor: new RpgMakerProcessMonitor(new Maker())); coordinator.OpenProject(root);
                var service = new MapDrawingWorkspaceService(files, new AtomicJsonFileWriter(files, coordinator), coordinator, new(new Maker(), coordinator));
                var project = new ZiapProject { Id = "stamp-native", Name = "Stamp lab", Path = root, ProjectType = KnownProjectTypes.RpgMakerMz };
                var descriptor = (await new MapDrawingIntegrationProvider(files).GetDocumentsAsync(project)).Single();
                var document = await service.LoadAsync(project, descriptor);
                var model = new MapDrawingDocumentViewModel(document, service) { ViewState = new() { ["mapId"] = 900 } };
                model.SaveHandler = async () => await model.SaveAsync();
                var traversal = new TraversalWorkspaceService(files, new AtomicJsonFileWriter(files, coordinator));
                model.ReadQuotes = id => traversal.EntryAsync(root, id);
                model.ChangeQuotes = async (id, change) => await traversal.ChangeAsync(root, id, change);
                var view = new MapDrawingDocumentView { DataContext = model }; host.Children.Add(view);
                string Disk() => File.ReadAllText(Path.Combine(root, TraversalFile.RelativePath));
                JsonObject Entry() => TraversalFile.Parse(File.ReadAllBytes(Path.Combine(root, TraversalFile.RelativePath)))["maps"]!["900"]!.AsObject();
                void Check(bool ok, string label) { if (!ok) throw new InvalidOperationException(label); checks.Add(label); }
                async Task Until(Func<Task<bool>> condition, string label)
                {
                    for (var i = 0; i < 200; i++) { if (await condition()) return; await Task.Delay(100); }
                    throw new TimeoutException(label);
                }
                WebView2? web = null;
                async Task<string> Js(string script) => await web!.CoreWebView2.ExecuteScriptAsync(script);
                async Task Shot(string name) { await Task.Delay(600); using var file = File.Create(Path.Combine(output, name + ".png")).AsRandomAccessStream(); await web!.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file); }
                await Until(async () => { web = Descendants(view).OfType<WebView2>().FirstOrDefault(); return web?.CoreWebView2 is not null && await Js("!!window.ZiapMapDrawingEditor?.state.model&&!ZiapMapDrawingEditor.state.loading&&!ZiapMapDrawingEditor.state.paletteLoading") == "true"; }, "La pagina Disegno non si carica.");

                // Un rettangolo di quote noto e la sua area, con una casella di margine.
                var before = Entry(); var original = Disk();
                var raised = before["surfaces"]!.AsArray().OfType<JsonObject>().First(s => s["id"]!.GetValue<string>() == "plateau-east");
                int Of(string key) => (int)Math.Floor(double.Parse(raised[key]!.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture));
                var area = new { x = Of("x"), y = Of("y"), width = Of("w") + 1, height = Of("h") + 1 };
                await Js("document.querySelector('[data-tool=select]').click()");
                await Js($"(()=>{{const s=ZiapMapDrawingEditor.state;s.area={JsonSerializer.Serialize(area)};ZiapMapDrawingEditor.setTool('select');document.getElementById('save-stamp').click();document.getElementById('library-name').value='Ripiano';document.getElementById('library-form').requestSubmit();}})()");
                await Until(async () => await Js("!!document.querySelector('#library-items .library-use')") == "true", "Lo stampo non entra in biblioteca.");
                Check((await Js("document.querySelector('#library-items .library-use').textContent")).Contains("con quote"), "lo stampo salvato porta le quote");
                Check(Disk() == original, "salvare lo stampo non tocca le quote della mappa");
                await Shot("library");

                async Task PasteAt(int x, int y)
                {
                    await Js("document.querySelector('#library-items .library-use').click()");
                    await Until(async () => await Js("ZiapMapDrawingEditor.state.tool==='paste'&&!ZiapMapDrawingEditor.state.pending") == "true", "Lo stampo non si prende.");
                    await Js($"(()=>{{const s=ZiapMapDrawingEditor.state,stage=document.getElementById('stage'),r=stage.getBoundingClientRect();s.camera.zoom=.5;s.camera.x=0;s.camera.y=0;stage.dispatchEvent(new PointerEvent('pointerdown',{{button:0,bubbles:true,pointerId:1,clientX:r.left+({x}*48+10)*.5,clientY:r.top+({y}*48+10)*.5}}));}})()");
                }
                await PasteAt(2, 2);
                await Until(() => Task.FromResult(Disk() != original && model.QuoteWork.IsCompleted), "La posa non scrive le quote.");
                var after = Entry();
                var added = after["surfaces"]!.AsArray().Count - before["surfaces"]!.AsArray().Count;
                Check(added >= 1 && after["surfaces"]!.AsArray().OfType<JsonObject>().Any(s => s["x"]!.ToJsonString() == "2" && s["y"]!.ToJsonString() == "2"), "la posa aggiunge le quote nel punto scelto: " + added);
                Check(model.CanUndo, "la posa è un passo di Annulla");
                await Until(async () => (await Js("document.getElementById('notice').textContent")).Contains("Quote salvate"), "Nessun avviso sulle quote.");
                Check(true, "avviso: " + await Js("document.getElementById('notice').textContent"));
                await Shot("pasted");
                var pasted = Disk();
                await Js("document.getElementById('undo').click()");
                await Until(() => Task.FromResult(Disk() == original), "Annulla non toglie le quote.");
                Check(true, "Annulla toglie tile e quote");
                await Until(async () => await Js("!ZiapMapDrawingEditor.state.pending&&!document.getElementById('redo').disabled") == "true", "Ripeti non è pronto.");
                await Js("document.getElementById('redo').click()");
                await Until(() => Task.FromResult(Disk() == pasted), "Ripeti non rimette le quote.");
                Check(true, "Ripeti le rimette");

                // ---- Scheda «Eventi»: posa, quota, spostamento, interruttore, Annulla e Ripeti.
                var mapPath = Path.Combine(root, "data", "Map900.json");
                var mapBefore = File.ReadAllText(mapPath); var quotesBefore = Disk();
                JsonObject[] Hooks() => JsonNode.Parse(File.ReadAllText(mapPath))!["events"]!.AsArray().OfType<JsonObject>().Where(MapPrefabService.IsHookshot).ToArray();
                async Task Idle() => await Until(async () => await Js("!ZiapMapDrawingEditor.state.pending&&!ZiapMapDrawingEditor.state.loading&&document.getElementById('loading').hidden") == "true", "La pagina resta occupata.");
                async Task Pointer(string type, int x, int y) => await Js($"(()=>{{const s=ZiapMapDrawingEditor.state,stage=document.getElementById('stage'),r=stage.getBoundingClientRect();s.camera.zoom=.5;s.camera.x=0;s.camera.y=0;stage.dispatchEvent(new PointerEvent('{type}',{{button:0,bubbles:true,pointerId:1,clientX:r.left+({x}*48+10)*.5,clientY:r.top+({y}*48+10)*.5}}));}})()");
                await Js("document.querySelector('[data-material-view=events]').click()");
                await Until(async () => await Js("document.querySelectorAll('#prefab-list button').length>0") == "true", "La scheda Eventi non elenca gli Hookshot.");
                var existing = Hooks().Length;
                Check(await Js("document.querySelectorAll('#prefab-list button').length") == existing.ToString(), "la scheda elenca gli Hookshot della mappa: " + existing);
                await Idle(); await Js("document.getElementById('prefab-hookshot').click()");
                await Pointer("pointerdown", 9, 3);
                await Until(() => Task.FromResult(Hooks().Length == existing + 1), "L'Hookshot non si crea.");
                await Idle();
                await Until(async () => await Js("!document.getElementById('prefab-form').hidden") == "true", "Il nuovo Hookshot non è scelto.");
                var id = Hooks().Last()["id"]!.GetValue<int>();
                Check(Disk() == quotesBefore, "a terra non servono quote");
                await Js("(()=>{const z=document.getElementById('prefab-z');z.value='96';z.dispatchEvent(new Event('change'));})()");
                await Until(() => Task.FromResult(Entry()["events"]?[id.ToString()]?["z"]?.ToJsonString() == "96"), "La quota non si salva.");
                Check(true, "la quota finisce in traversal.json");
                await Idle(); await Pointer("pointerdown", 9, 3); await Pointer("pointermove", 11, 4); await Pointer("pointerup", 11, 4);
                await Until(() => Task.FromResult(Hooks().Any(e => e["id"]!.GetValue<int>() == id && e["x"]!.GetValue<int>() == 11 && e["y"]!.GetValue<int>() == 4)), "Trascinare non sposta.");
                Check(Entry()["events"]![id.ToString()]!["z"]!.ToJsonString() == "96", "spostato trascinando, la quota resta");
                await Idle(); await Js("(()=>{const s=document.getElementById('prefab-switch');s.value=s.options[1].value;s.dispatchEvent(new Event('change'));})()");
                await Until(() => Task.FromResult(Hooks().Single(e => e["id"]!.GetValue<int>() == id)["pages"]![0]!["conditions"]!["switch1Valid"]!.GetValue<bool>()), "L'interruttore non si salva.");
                Check(true, "compare solo con l'interruttore scelto");
                Check(Hooks().Single(e => e["id"]!.GetValue<int>() == id)["pages"]![0]!["stepAnime"]!.GetValue<bool>(), "il nuovo Hookshot nasce animato");
                await Idle();
                // La scheda del prefabbricato mostra la grafica e la anima.
                const string Picture = "document.querySelector('#prefab-hookshot canvas').toDataURL()";
                var frames = new HashSet<string>();
                // La finestra della prova è nascosta e non riceve fotogrammi: il tempo si fa scorrere da qui.
                for (var i = 0; i < 6; i++) { frames.Add(await Js(Picture)); await Js("for(let n=0;n<18;n++)ZiapMapDrawingEditor.prefabs.tick()"); }
                Check(frames.Count > 1 && frames.All(f => f.Length > 600), "la scheda mostra la grafica animata: " + frames.Count + " fotogrammi");
                await Shot("events");
                var mapAfter = File.ReadAllText(mapPath); var quotesAfter = Disk();
                for (var step = 0; step < 4; step++)
                {
                    await Until(async () => await Js("!ZiapMapDrawingEditor.state.pending&&!document.getElementById('undo').disabled") == "true", "Annulla non è pronto.");
                    var was = File.ReadAllText(mapPath) + Disk();
                    await Js("document.getElementById('undo').click()");
                    await Until(() => Task.FromResult(File.ReadAllText(mapPath) + Disk() != was && model.QuoteWork.IsCompleted), "Annulla non cambia nulla: " + step);
                    await Task.Delay(500);
                }
                Check(File.ReadAllText(mapPath) == mapBefore && Disk() == quotesBefore, "quattro Annulla riportano mappa e quote byte per byte");
                for (var step = 0; step < 4; step++)
                {
                    await Until(async () => await Js("!ZiapMapDrawingEditor.state.pending&&!document.getElementById('redo').disabled") == "true", "Ripeti non è pronto.");
                    var was = File.ReadAllText(mapPath) + Disk();
                    await Js("document.getElementById('redo').click()");
                    await Until(() => Task.FromResult(File.ReadAllText(mapPath) + Disk() != was && model.QuoteWork.IsCompleted), "Ripeti non cambia nulla: " + step);
                    await Task.Delay(500);
                }
                Check(File.ReadAllText(mapPath) == mapAfter && Disk() == quotesAfter, "Ripeti rimette tutto");
                await File.WriteAllTextAsync(Path.Combine(output, "hook.txt"), id.ToString());

                var session = await new MapPlaytestService().PrepareAsync(root, JsonNode.Parse("{\"mapId\":900,\"x\":6,\"y\":19,\"direction\":2,\"actorId\":1,\"switches\":{},\"variables\":{}}")!.AsObject(),
                    await model.PlaytestSceneAsync(900), Path.Combine(AppContext.BaseDirectory, "Assets"), Path.Combine(output, "session"));
                await File.WriteAllTextAsync(Path.Combine(output, "session.txt"), session);
                await File.WriteAllTextAsync(Path.Combine(output, "stamp-report.json"), JsonSerializer.Serialize(new { passed = true, checks }));
            }
            catch (Exception e) { await File.WriteAllTextAsync(Path.Combine(output, "stamp-failure.txt"), string.Join("\n", checks) + "\n" + e); }
            Application.Current.Exit();
        };
        return window;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i); yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }
}
#endif
