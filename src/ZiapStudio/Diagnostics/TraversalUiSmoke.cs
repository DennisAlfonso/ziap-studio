#if ZIAP_UI_SMOKE_TEST
using System.Globalization;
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
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Traversal;
using ZiapStudio.ViewModels;
using ZiapStudio.Views;

namespace ZiapStudio.Diagnostics;

/// <summary>Prova nativa della pagina Quote su una copia temporanea del gioco (ZIAP_TRAVERSAL_PROJECT).</summary>
internal static class TraversalUiSmoke
{
    public static Window CreateWindow()
    {
        var host = new Grid();
        var window = new Window { Title = "ZIAP Studio · Traversal UI smoke", Content = host };
        window.AppWindow.Resize(new SizeInt32(1600, 1000));
        window.AppWindow.Move(new PointInt32(-20000, -20000));
        host.Loaded += async (_, _) =>
        {
            var output = Environment.GetEnvironmentVariable("ZIAP_TRAVERSAL_UI_OUTPUT") ?? Path.Combine(AppContext.BaseDirectory, "traversal-ui-smoke");
            Directory.CreateDirectory(output);
            File.Delete(Path.Combine(output, "failure.txt")); File.Delete(Path.Combine(output, "report.json"));
            var checks = new List<string>();
            try
            {
                var root = Environment.GetEnvironmentVariable("ZIAP_TRAVERSAL_PROJECT") ?? throw new InvalidOperationException("Set ZIAP_TRAVERSAL_PROJECT.");
                if (!Path.GetFullPath(root).Contains("scratchpad", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("La prova scrive: serve una copia in una cartella temporanea.");
                var project = new ZiapProject { Id = "traversal-ui", Name = "Traversal UI test", ProjectType = KnownProjectTypes.RpgMakerMz, Path = root };
                var files = new FileSystemService();
                var coordinator = new ProjectWriteCoordinator(files); coordinator.OpenProject(root);
                var service = new TraversalWorkspaceService(files, new AtomicJsonFileWriter(files, coordinator));
                var descriptor = (await new TraversalIntegrationProvider(files).GetDocumentsAsync(project)).Single();
                var model = new TraversalDocumentViewModel(await service.LoadAsync(project, descriptor), service) { ViewState = new JsonObject { ["mapId"] = 900 } };
                host.Children.Add(new TraversalDocumentView { DataContext = model });
                WebView2? web = null;
                static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
                {
                    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                    { var child = VisualTreeHelper.GetChild(parent, i); yield return child; foreach (var next in Descendants(child)) yield return next; }
                }
                async Task<string> Js(string script) => await web!.CoreWebView2.ExecuteScriptAsync(script);
                async Task Until(Func<Task<bool>> condition, string what)
                {
                    for (var i = 0; i < 200; i++) { if (await condition()) return; await Task.Delay(100); }
                    throw new TimeoutException(what);
                }
                void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); checks.Add(what); }
                async Task Shot(string name)
                {
                    await Task.Delay(300);
                    using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                    await web!.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
                    using var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
                    await reader.LoadAsync((uint)stream.Size);
                    var image = new byte[(int)stream.Size]; reader.ReadBytes(image);
                    await File.WriteAllBytesAsync(Path.Combine(output, name + ".png"), image);
                }
                Task Click(string selector) => Js($"document.querySelector({JsonSerializer.Serialize(selector)}).click()");
                await Until(async () =>
                {
                    web = Descendants(host).OfType<WebView2>().FirstOrDefault();
                    return web?.CoreWebView2 is not null && await Js("document.querySelectorAll('#items button').length>0") == "true";
                }, "La pagina Quote non si è aperta.");
                var count = int.Parse(await Js("document.querySelectorAll('#items button').length"), CultureInfo.InvariantCulture);
                Check(count == 23, "mappa 900: 9 superfici, 10 pareti, 4 eventi (" + count + ")");
                var message = await Js("document.getElementById('notice').hidden?'':document.getElementById('notice').textContent");
                Check(message == "\"\"", "nessun errore nel disegno dei tile: " + message);
                Check(await Js("document.getElementById('save').disabled") == "true" && !model.IsDirty, "appena aperta non ha modifiche");
                await Shot("map900");
                await Js("[...document.querySelectorAll('#items button')].find(b=>b.textContent.includes('plateau-east ·')).click()");
                await Shot("selected");

                // Disegno con il mouse vero del browser: rettangolo di 3x2 caselle sul suolo a ovest.
                await Click("[data-tool=surface]");
                async Task<(double X, double Y)> At(double tileX, double tileY)
                {
                    var raw = await Js($"(()=>{{const c=document.getElementById('canvas').getBoundingClientRect();return [c.left,c.top,c.width,c.height]}})()");
                    var r = JsonSerializer.Deserialize<double[]>(raw)!;
                    var scale = Math.Min((r[2] - 40) / (40 * 48), (r[3] - 40) / (23 * 48));
                    return (r[0] + (r[2] - 40 * 48 * scale) / 2 + tileX * 48 * scale, r[1] + (r[3] - 23 * 48 * scale) / 2 + tileY * 48 * scale);
                }
                async Task Mouse(string type, double x, double y, int buttons) => await web!.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    JsonSerializer.Serialize(new { type, x, y, button = "left", buttons, clickCount = 1 }));
                var from = await At(1.2, 1.2); var to = await At(3.8, 2.8);
                await Mouse("mousePressed", from.X, from.Y, 1); await Mouse("mouseMoved", to.X, to.Y, 1); await Mouse("mouseReleased", to.X, to.Y, 0);
                await Until(() => Task.FromResult(model.IsDirty), "Il rettangolo disegnato non è arrivato al documento.");
                var drawn = model.Entry(900)!["surfaces"]!.AsArray().Last()!;
                Check(drawn.ToJsonString() == "{\"id\":\"piano-1\",\"z\":96,\"x\":1,\"y\":1,\"w\":3,\"h\":2}", "superficie disegnata: " + drawn.ToJsonString());
                await Js("[...document.querySelectorAll('#selection-actions button')].find(b=>b.textContent==='Parete sotto').click()");
                await Until(() => Task.FromResult(model.Entry(900)!["walls"]!.AsArray().Count == 11), "Parete sotto non creata.");
                Check(true, "Parete sotto crea l'ostacolo pieno");
                await Shot("drawn");
                Check(!File.ReadAllText(Path.Combine(root, TraversalFile.RelativePath)).Contains("piano-1"), "prima di Salva il file è intatto");
                await Click("#save");
                await Until(() => Task.FromResult(!model.IsDirty), "Salvataggio non riuscito.");
                var saved = TraversalFile.Parse(File.ReadAllBytes(Path.Combine(root, TraversalFile.RelativePath)));
                Check(saved["maps"]!["900"]!["surfaces"]!.AsArray().Count == 10, "Salva scrive il file");
                await Click("#undo"); await Until(() => Task.FromResult(model.Entry(900)!["walls"]!.AsArray().Count == 10), "Annulla parete.");
                await Click("#undo"); await Until(() => Task.FromResult(model.Entry(900)!["surfaces"]!.AsArray().Count == 9), "Annulla superficie.");
                Check(model.IsDirty && model.CanRedo, "Annulla torna indietro di un passo alla volta");
                await Click("#save"); await Until(() => Task.FromResult(!model.IsDirty), "Secondo salvataggio non riuscito.");

                await Until(async () => await Js("!!document.getElementById('map-playtest')") == "true", "Manca Prova da qui.");
                await Click("#map-playtest");
                await Until(async () => await Js("document.querySelectorAll('#mpt-actor option').length>0") == "true", "Prova da qui non carica il catalogo.");
                Check(true, "Prova da qui si apre con il catalogo del progetto");
                await Shot("playtest-dialog");
                var session = await new ZiapStudio.Services.Maps.MapPlaytestService().PrepareAsync(root, JsonNode.Parse("{\"mapId\":900,\"x\":6,\"y\":19,\"direction\":2,\"actorId\":1,\"switches\":{},\"variables\":{}}")!.AsObject(),
                    await model.PlaytestSceneAsync(900), Path.Combine(AppContext.BaseDirectory, "Assets"), Path.Combine(output, "session"));
                await File.WriteAllTextAsync(Path.Combine(output, "session.txt"), session);
                Check(File.Exists(session), "Prova da qui prepara la sessione sulla mappa 900");
                await File.WriteAllTextAsync(Path.Combine(output, "report.json"), JsonSerializer.Serialize(new { passed = true, checks }));
            }
            catch (Exception e) { await File.WriteAllTextAsync(Path.Combine(output, "failure.txt"), e + "\nSuperate: " + string.Join(" | ", checks)); }
            window.Close(); Application.Current.Exit();
        };
        return window;
    }
}
#endif
