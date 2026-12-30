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
                // Una bozza di Disegno sulla 900, con un secondo tileset: Quote deve mostrarla.
                var sets = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "data", "Tilesets.json")))!.AsArray();
                var native = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "data", "Map900.json")))!.AsObject();
                var other = sets.OfType<JsonObject>().First(t => t["id"]!.GetValue<int>() != native["tilesetId"]!.GetValue<int>() && t["tilesetNames"]![5]!.GetValue<string>().Length > 0)["id"]!.GetValue<int>();
                var drawing = ZiapStudio.Services.Maps.FusionMapRuntimeService.Compile(native, sets, 48,
                    [new(16, 8, 2, other, 1), new(17, 8, 2, other, 2), new(18, 8, 3, native["tilesetId"]!.GetValue<int>(), 1)]);
                Directory.CreateDirectory(Path.Combine(root, ".ziap"));
                File.WriteAllText(Path.Combine(root, ZiapStudio.Services.Maps.MapDrawingSession.RelativePath),
                    new JsonObject { ["schema"] = ZiapStudio.Services.Maps.MapDrawingSession.Schema, ["maps"] = new JsonObject { ["900"] = drawing } }.ToJsonString());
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
                Check(count == 27, "mappa 900: 9 superfici, 10 pareti, 1 piattaforma mobile, 5 eventi, 1 caduta, 1 punto sicuro (" + count + ")");
                var message = await Js("document.getElementById('notice').hidden?'':document.getElementById('notice').textContent");
                Check(message == "\"\"", "nessun errore nel disegno dei tile: " + message);
                Check(await Js("document.getElementById('save').disabled") == "true" && !model.IsDirty, "appena aperta non ha modifiche");
                Check(await Js("document.getElementById('viewport').dataset.drawn") == "\"3\"", "Quote mostra i tile della bozza di Disegno");
                await Shot("map900");
                await Until(async () => await Js("!document.getElementById('map-context').disabled") == "true", "«Continua in…» non è pronto.");
                await Click("#map-context");
                Check((await Js("[...document.querySelectorAll('#map-context-tools button')].map(b=>b.textContent+(b.disabled?' no':'')).join()")).Contains("Disegno"), "«Continua in…» propone Disegno");
                await Shot("context");
                await Click("#map-context-close");
                model.MapContext.Receive(ZiapStudio.Services.Maps.MapContextCoordinator.AtPoint(null, 901, 4, 5, 1.5));
                await Until(async () => (await Js("document.getElementById('identity').textContent")).Contains("901") && model.MapContext.Incoming is null, "Il contesto ricevuto non apre la mappa.");
                Check((await Js("document.getElementById('zoom').textContent")) == "\"150%\"", "arriva sulla stessa mappa e allo stesso zoom di Disegno");
                await Js("[...document.querySelectorAll('#maps button')].find(b=>b.textContent.startsWith('900')).click()");
                await Until(async () => (await Js("document.getElementById('identity').textContent")).Contains("900"), "Ritorno sulla 900.");
                await Click("#fit");
                await Js("[...document.querySelectorAll('#items button')].find(b=>b.textContent.includes('plateau-east ·')).click()");
                await Shot("selected");

                // Disegno con il mouse vero del browser: rettangolo di 3x2 caselle sul suolo a ovest.
                await Click("[data-tool=surface]"); await Click("#fit"); await Task.Delay(300);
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
                Check(model.Entry(900)!["walls"]!.AsArray().Count == 11, "la piattaforma in alto nasce con la parete sotto");
                await Js("(()=>{const b=[...document.querySelectorAll('.height .presets button')].find(b=>b.textContent==='48');b.click()})()");
                await Until(() => Task.FromResult(model.Entry(900)!["walls"]!.AsArray().Last()!["maxZ"]!.ToJsonString() == "48"), "La parete non segue l'altezza.");
                Check((await Js("document.querySelector('.height small').textContent")).Contains("doppio salto"), "l'altezza dice come si sale, e la parete la segue");
                await Shot("drawn");
                Check(!File.ReadAllText(Path.Combine(root, TraversalFile.RelativePath)).Contains("piano-1"), "prima di Salva il file è intatto");
                await Click("#save");
                await Until(() => Task.FromResult(!model.IsDirty), "Salvataggio non riuscito.");
                var saved = TraversalFile.Parse(File.ReadAllBytes(Path.Combine(root, TraversalFile.RelativePath)));
                Check(saved["maps"]!["900"]!["surfaces"]!.AsArray().Count == 10, "Salva scrive il file");
                Check(File.ReadAllText(Path.Combine(root, TraversalFile.RelativePath)).Contains("{\"id\":\"ground-west\",\"z\":0,\"x\":0,\"y\":0,\"w\":22,\"h\":23}"), "le righe non toccate restano come erano");
                await Click("#undo"); await Until(() => Task.FromResult(model.Entry(900)!["walls"]!.AsArray().Last()!["maxZ"]!.ToJsonString() == "96"), "Annulla altezza.");
                await Click("#undo"); await Until(() => Task.FromResult(model.Entry(900)!["walls"]!.AsArray().Count == 10 && model.Entry(900)!["surfaces"]!.AsArray().Count == 9), "Annulla piattaforma.");
                Check(model.IsDirty && model.CanRedo, "Annulla torna indietro di un passo alla volta");
                await Click("#save"); await Until(() => Task.FromResult(!model.IsDirty), "Secondo salvataggio non riuscito.");

                // L'arrivo di una caduta si disegna sulla mappa di destinazione.
                await Js("[...document.querySelectorAll('#items button')].find(b=>b.textContent.includes('baratro')).click()");
                await Shot("fall");
                Check((await Js("[...document.querySelectorAll('#fields label')].some(l=>l.textContent.includes('Sfondo mentre si cade'))")) == "true", "la caduta ha lo sfondo da scegliere");
                await Click("#show-reach"); await Task.Delay(300);
                Check(!(await Js("document.getElementById('warnings').textContent")).Contains("Non ci si arriva"), "sulla 900 si arriva dappertutto");
                await Js("[...document.querySelectorAll('#items button')].find(b=>b.textContent.includes('ground-west')).click()");
                await Shot("reach");
                await Click("#show-reach");
                await Js("[...document.querySelectorAll('#items button')].find(b=>b.textContent.includes('baratro')).click()");
                await Js("[...document.querySelectorAll('#selection-actions button')].find(b=>b.textContent.startsWith('Scegli')).click()");
                await Until(async () => (await Js("document.getElementById('identity').textContent")).Contains("901"), "Non apre la mappa di destinazione.");
                async Task<(double X, double Y)> Lower(double tileX, double tileY)
                {
                    var r = JsonSerializer.Deserialize<double[]>(await Js("(()=>{const c=document.getElementById('canvas').getBoundingClientRect();return [c.left,c.top,c.width,c.height]})()"))!;
                    var scale = Math.Min((r[2] - 40) / (30 * 48), (r[3] - 40) / (23 * 48));
                    return (r[0] + (r[2] - 30 * 48 * scale) / 2 + tileX * 48 * scale, r[1] + (r[3] - 23 * 48 * scale) / 2 + tileY * 48 * scale);
                }
                await Click("#fit"); await Task.Delay(300);
                var a = await Lower(10.2, 4.2); var b = await Lower(15.8, 15.8);
                await Mouse("mousePressed", a.X, a.Y, 1); await Mouse("mouseMoved", b.X, b.Y, 1); await Mouse("mouseReleased", b.X, b.Y, 0);
                await Until(async () => (await Js("document.getElementById('identity').textContent")).Contains("900"), "Non torna alla mappa di partenza.");
                var landing = model.Entry(900)!["falls"]![0]!["to"]!.ToJsonString();
                Check(landing == "{\"mapId\":901,\"x\":10,\"y\":4,\"w\":6,\"h\":12,\"height\":420}", "arrivo scelto sulla 901: " + landing);
                await Click("#undo"); await Until(() => Task.FromResult(!model.IsDirty), "Annulla dell'arrivo.");
                await Js("[...document.querySelectorAll('#maps button')].find(b=>b.textContent.startsWith('901')).click()");
                await Until(async () => (await Js("document.getElementById('identity').textContent")).Contains("901"), "Mappa 901.");
                await Shot("map901");
                await Js("[...document.querySelectorAll('#maps button')].find(b=>b.textContent.startsWith('900')).click()");
                await Until(async () => (await Js("document.getElementById('identity').textContent")).Contains("900"), "Ritorno sulla 900.");

                // Rampa disegnata fra il ripiano a 96 e il terreno: le altezze le prende da sola.
                await Click("[data-tool=ramp]"); await Click("#fit"); await Task.Delay(300);
                var c = await At(17.2, 12.2); var d = await At(18.8, 14.8);
                await Mouse("mousePressed", c.X, c.Y, 1); await Mouse("mouseMoved", d.X, d.Y, 1); await Mouse("mouseReleased", d.X, d.Y, 0);
                await Until(() => Task.FromResult(model.IsDirty), "Rampa non disegnata.");
                var ramp = model.Entry(900)!["surfaces"]!.AsArray().Last()!["ramp"]!.ToJsonString();
                Check(ramp == "{\"axis\":\"y\",\"from\":96,\"to\":0}", "la rampa prende le altezze: " + ramp);
                await Shot("ramp");
                await Click("#undo"); await Until(() => Task.FromResult(!model.IsDirty), "Annulla rampa.");

                // Piattaforme mobili (TR.9): la chiatta del gioco, con tappe, disegno e percorso.
                await Js("[...document.querySelectorAll('#items button')].find(b=>b.textContent.includes('chiatta')).click()");
                Check((await Js("document.getElementById('selection-title').textContent")) == "\"Piattaforma mobile\"", "la chiatta si apre come piattaforma mobile");
                Check((await Js("document.querySelectorAll('.stops input[aria-label$=\"quota\"]').length")) == "4", "con le sue quattro tappe");
                var text = await Js("document.getElementById('warnings').textContent");
                Check(!text.Contains("chiatta"), "nessun avviso sulla chiatta (disegno presente, pareti libere): " + text);
                Check((await Js("document.querySelector('.hint').textContent")).Contains("Giro completo: 23,4 s"), "il giro completo è calcolato: " + await Js("document.querySelector('.hint').textContent"));
                await Shot("platform-raft");
                // Nell'anteprima, come nel gioco: dopo 8,5 s la chiatta è ferma in quota sul vuoto, con fianco e impronta.
                await Js("[...document.querySelectorAll('#selection-actions button')].find(b=>b.textContent.startsWith('▶')).click()");
                await Task.Delay(8200);
                await Shot("platform-raised");
                await Js("[...document.querySelectorAll('#selection-actions button')].find(b=>b.textContent.startsWith('⏸')).click()");
                // Le condizioni si scelgono dal riquadro, con i nomi del progetto, e si tolgono.
                Task Condition(string start, string value) => Js($"(()=>{{const i=[...document.querySelectorAll('#fields label')].find(l=>l.textContent.startsWith('{start}')).querySelector('select');i.value='{value}';i.dispatchEvent(new Event('change'))}})()");
                string When() => model.Entry(900)!["platforms"]![0]!["when"]?.ToJsonString() ?? "";
                var startWhen = When();   // la chiatta può avere già la sua condizione (la leva): alla fine torna com'era
                await Condition("Solo con", "1");
                await Until(() => Task.FromResult(When() == "{\"switch\":1}"), "L'interruttore non arriva al documento: " + When());
                await Until(async () => await Js("document.querySelector('.hint').textContent.includes('condizione')") == "true", "Il riquadro non dice della condizione.");
                await Shot("platform-condition");
                await Condition("Solo se", "2");
                await Until(() => Task.FromResult(When() == "{\"switch\":1,\"variable\":2,\"atLeast\":1}"), "La variabile non arriva al documento: " + When());
                await Condition("Solo con", "");
                await Until(() => Task.FromResult(When() == "{\"variable\":2,\"atLeast\":1}"), "L'interruttore non si toglie: " + When());
                await Condition("Solo se", "");
                await Until(() => Task.FromResult(When() == ""), "La condizione non si toglie: " + When());
                Check(true, "una piattaforma si mette a condizione di interruttore e variabile, e si toglie");
                for (var i = 0; i < 4; i++) await Click("#undo");
                await Until(() => Task.FromResult(When() == startWhen), "Annulla non riporta la condizione di partenza: " + When());
                var raft = File.ReadAllText(Path.Combine(root, TraversalFile.RelativePath)).Split('\n').Single(l => l.Contains("\"chiatta\"")).TrimEnd('\r');
                // Una nuova, disegnata col mouse sul baratro: nasce con due tappe.
                await Click("[data-tool=platform]"); await Js("(()=>{const i=document.getElementById('new-z');i.value=0;i.dispatchEvent(new Event('input'))})()"); await Click("#fit"); await Task.Delay(300);
                var e = await At(22.2, 3.2); var g = await At(23.8, 4.8);
                await Mouse("mousePressed", e.X, e.Y, 1); await Mouse("mouseMoved", g.X, g.Y, 1); await Mouse("mouseReleased", g.X, g.Y, 0);
                await Until(() => Task.FromResult((model.Entry(900)!["platforms"] as JsonArray)?.Count == 2), "La piattaforma disegnata non è arrivata al documento.");
                string Made() => model.Entry(900)!["platforms"]![1]!.ToJsonString();
                Check(Made() == "{\"id\":\"piattaforma-1\",\"w\":2,\"h\":2,\"speed\":1.25,\"lift\":1.25,\"wait\":1.5,\"pingpong\":true,\"path\":[{\"x\":22,\"y\":3,\"z\":0},{\"x\":25,\"y\":3,\"z\":0}]}", "piattaforma disegnata: " + Made());
                // La seconda tappa si trascina.
                await Click("#fit"); await Task.Delay(300);
                var h = await At(26, 4); var k = await At(26, 9);
                await Mouse("mousePressed", h.X, h.Y, 1); await Mouse("mouseMoved", k.X, k.Y, 1); await Mouse("mouseReleased", k.X, k.Y, 0);
                await Until(() => Task.FromResult(model.Entry(900)!["platforms"]![1]!["path"]![1]!.ToJsonString() == "{\"x\":25,\"y\":8,\"z\":0}"), "La tappa non si è spostata: " + Made());
                Check(true, "la tappa 2 si trascina da sola");
                await Js("[...document.querySelectorAll('#selection-actions button')].find(b=>b.textContent==='＋ Tappa').click()");
                await Until(() => Task.FromResult(model.Entry(900)!["platforms"]![1]!["path"]!.AsArray().Count == 3), "Tappa non aggiunta.");
                Task SetCell(string label, int value) => Js($"(()=>{{const i=document.querySelector('.stops input[aria-label=\"{label}\"]');i.value={value};i.dispatchEvent(new Event('change'))}})()");
                // Il riscontro di una modifica precedente può ridisegnare la pagina: si aspetta che la riga ci sia.
                await Until(async () => await Js("!!document.querySelector('.stops input[aria-label=\"Tappa 3 quota\"]')") == "true", "La riga della tappa 3 non compare.");
                await SetCell("Tappa 3 quota", 96);
                await Until(() => Task.FromResult(model.Entry(900)!["platforms"]![1]!["path"]![2]!.ToJsonString() == "{\"x\":27,\"y\":8,\"z\":96}"), "La tappa 3 non sale: " + Made());
                Check(true, "si aggiunge una tappa e la si alza a 96");
                await Js("[...document.querySelectorAll('#selection-actions button')].find(b=>b.textContent.startsWith('▶')).click()");
                await Task.Delay(1900);
                await Shot("platform-preview");
                await Js("[...document.querySelectorAll('#selection-actions button')].find(b=>b.textContent.startsWith('⏸')).click()");
                Check((await Js("[...document.querySelectorAll('#selection-actions button')].some(b=>b.textContent.startsWith('▶'))")) == "true", "l'anteprima si ferma");
                // Un percorso dentro una parete viene segnalato.
                await SetCell("Tappa 2 X", 15); await SetCell("Tappa 2 Y", 8);
                await Until(async () => (await Js("document.getElementById('warnings').textContent")).Contains("passa attraverso la parete"), "Manca l'avviso sulla parete.");
                Check(true, "il percorso attraverso una parete è segnalato");
                await Shot("platform-wall");
                await Click("#undo"); await Click("#undo");
                await Until(() => Task.FromResult(model.Entry(900)!["platforms"]![1]!["path"]![1]!.ToJsonString() == "{\"x\":25,\"y\":8,\"z\":0}"), "Annulla dello spostamento.");
                await Click("#save"); await Until(() => Task.FromResult(!model.IsDirty), "Salvataggio della piattaforma non riuscito.");
                var written = File.ReadAllText(Path.Combine(root, TraversalFile.RelativePath));
                Check(written.Contains("\"piattaforma-1\"") && written.Split('\n').Any(l => l.TrimEnd('\r').TrimEnd(',') == raft.TrimEnd(',')), "salvata, e la riga della chiatta è rimasta com'era");
                await Js("[...document.querySelectorAll('#items button')].find(b=>b.textContent.includes('piattaforma-1')).click()");
                await Js("document.body.dispatchEvent(new KeyboardEvent('keydown',{key:'Delete',bubbles:true}))");
                await Until(() => Task.FromResult((model.Entry(900)!["platforms"] as JsonArray)?.Count == 1), "Canc non elimina la piattaforma.");
                Check(true, "Canc elimina la piattaforma scelta");
                await Click("#save"); await Until(() => Task.FromResult(!model.IsDirty), "Salvataggio dopo l'eliminazione.");
                File.Copy(Path.Combine(root, TraversalFile.RelativePath), Path.Combine(output, "traversal.json"), true);

                // TR.10: una mappa senza quote è terreno piano a quota 0, con movimento e salto; aprirla non scrive nulla.
                var quotesFile = Path.Combine(root, TraversalFile.RelativePath);
                var flatFile = Path.Combine(root, "data", "Map025.json");
                var quotesBefore = File.ReadAllBytes(quotesFile); var flatBefore = File.ReadAllBytes(flatFile);
                await Js("[...document.querySelectorAll('#maps button')].find(b=>b.textContent.startsWith('025')).click()");
                await Until(async () => (await Js("document.getElementById('identity').textContent")).Contains("Mappa 25 "), "Mappa 25.");
                var startText = await Js("document.getElementById('start-text').textContent");
                Check(await Js("document.getElementById('start').hidden") == "false" && startText.Contains("Terreno piano a quota 0. Movimento e salto gi"), "mappa senza quote: " + startText);
                Check(await Js("[...document.querySelectorAll('#warnings button')].some(b=>b.textContent.includes('Accendi'))") == "false", "nessun avviso di nota né «Accendi»");
                await Click("#fit"); await Click("#show-reach"); await Task.Delay(200); await Click("#show-reach");
                await Shot("flat-map");
                Check(!model.IsDirty && File.ReadAllBytes(quotesFile).AsSpan().SequenceEqual(quotesBefore) && File.ReadAllBytes(flatFile).AsSpan().SequenceEqual(flatBefore), "aprire ed esplorare non scrive nulla");
                // «Comincia» crea il suolo solo su richiesta; poi un piano a 24 accanto a dove parte Yato.
                await Click("#enable");
                await Until(() => Task.FromResult(model.IsDirty && model.Entry(25) is not null), "«Comincia» non arriva al documento.");
                Check(model.Entry(25)!["tileCollision"]!.ToJsonString() == "true" && model.Entry(25)!["surfaces"]!.AsArray().Single()!.ToJsonString() == "{\"id\":\"suolo\",\"z\":0,\"x\":0,\"y\":0,\"w\":48,\"h\":30}",
                    "suolo a quota 0 con le collisioni dei tile: " + model.Entry(25)!.ToJsonString());
                await Js("(()=>{const i=document.getElementById('new-z');i.value=24;i.dispatchEvent(new Event('input'))})()");
                await Click("[data-tool=surface]"); await Click("#fit"); await Task.Delay(300);
                async Task<(double X, double Y)> Flat(double tileX, double tileY)
                {
                    var r = JsonSerializer.Deserialize<double[]>(await Js("(()=>{const c=document.getElementById('canvas').getBoundingClientRect();return [c.left,c.top,c.width,c.height]})()"))!;
                    var scale = Math.Min((r[2] - 40) / (48 * 48), (r[3] - 40) / (30 * 48));
                    return (r[0] + (r[2] - 48 * 48 * scale) / 2 + tileX * 48 * scale, r[1] + (r[3] - 30 * 48 * scale) / 2 + tileY * 48 * scale);
                }
                var p1 = await Flat(8.2, 22.2); var p2 = await Flat(9.8, 25.8);
                await Mouse("mousePressed", p1.X, p1.Y, 1); await Mouse("mouseMoved", p2.X, p2.Y, 1); await Mouse("mouseReleased", p2.X, p2.Y, 0);
                await Until(() => Task.FromResult(model.Entry(25)!["surfaces"]!.AsArray().Count == 2), "Il piano alto non è arrivato al documento.");
                var raised = model.Entry(25)!["surfaces"]!.AsArray()[1]!.ToJsonString();
                Check(raised == "{\"id\":\"piano-1\",\"z\":24,\"x\":8,\"y\":22,\"w\":2,\"h\":4}", "piano a 24: " + raised);
                await Click("#save"); await Until(() => Task.FromResult(!model.IsDirty), "Salvataggio della mappa 25 non riuscito.");
                var reopened = new TraversalDocumentViewModel(await service.LoadAsync(project, descriptor), service);
                Check(reopened.Entry(25)!.ToJsonString() == model.Entry(25)!.ToJsonString(), "riaperta, la mappa 25 ha il suolo e il piano alto");
                Check(File.ReadAllBytes(flatFile).AsSpan().SequenceEqual(flatBefore), "la mappa di RPG Maker resta intatta");
                File.Copy(quotesFile, Path.Combine(output, "raised-25.json"), true);
                await Shot("flat-raised");
                // ＋ Buca: una L disegnata angolo per angolo, chiusa sul primo, poi un rettangolo trascinato.
                async Task Tap(double tileX, double tileY)
                {
                    var q = await Flat(tileX, tileY);
                    await Mouse("mousePressed", q.X, q.Y, 1); await Mouse("mouseReleased", q.X, q.Y, 0);
                }
                string Holes() => model.Entry(25)!["holes"]?.ToJsonString() ?? "";
                await Click("[data-tool=hole]"); await Click("#fit"); await Task.Delay(300);
                foreach (var (x, y) in new[] { (12, 8), (20, 8), (20, 11), (15, 11), (15, 16), (12, 16) }) await Tap(x, y);
                await Shot("hole-draft");
                Check(Holes() == "", "finché la forma è aperta il documento non cambia");
                await Tap(12, 8);
                await Until(() => Task.FromResult(Holes() == "[{\"id\":\"buca-1\",\"points\":[[12,8],[20,8],[20,11],[15,11],[15,16],[12,16]]}]"), "La buca a L non è arrivata: " + Holes());
                await Shot("hole-shape");
                // Un triangolo con un angolo al centro di una casella, senza Maiusc.
                await Click("[data-tool=hole]"); await Click("#fit"); await Task.Delay(300);
                foreach (var (x, y) in new[] { (36.0, 16.0), (40.0, 16.0), (37.6, 18.4) }) await Tap(x, y);
                await Tap(36, 16);
                await Until(() => Task.FromResult(Holes().Contains("\"points\":[[36,16],[40,16],[37.5,18.5]]")), "Il triangolo non si aggancia al centro: " + Holes());
                await Click("#undo");
                await Until(() => Task.FromResult(!Holes().Contains("37.5")), "Annulla del triangolo: " + Holes());
                await Js("[...document.querySelectorAll('#items button')].find(b=>b.textContent.includes('buca-1')).click()");
                // Si trascina un angolo, poi annulla.
                var corner = await Flat(20, 8); var moved = await Flat(23, 7);
                await Mouse("mousePressed", corner.X, corner.Y, 1); await Mouse("mouseMoved", moved.X, moved.Y, 1); await Mouse("mouseReleased", moved.X, moved.Y, 0);
                await Until(() => Task.FromResult(Holes().Contains("[[12,8],[23,7],")), "L'angolo non si è spostato: " + Holes());
                await Click("#undo");
                await Until(() => Task.FromResult(Holes().Contains("[[12,8],[20,8],")), "Annulla dell'angolo: " + Holes());
                await Click("[data-tool=hole]"); await Click("#fit"); await Task.Delay(300);
                var h1 = await Flat(30.2, 8.2); var h2 = await Flat(33.8, 9.8);
                await Mouse("mousePressed", h1.X, h1.Y, 1); await Mouse("mouseMoved", h2.X, h2.Y, 1); await Mouse("mouseReleased", h2.X, h2.Y, 0);
                await Until(() => Task.FromResult(Holes().Contains("{\"id\":\"buca-2\",\"points\":[[30,8],[34,8],[34,10],[30,10]]}")), "La buca trascinata: " + Holes());
                await Click("#save"); await Until(() => Task.FromResult(!model.IsDirty), "Salvataggio delle buche non riuscito.");
                Check(File.ReadAllText(quotesFile).Contains("\"buca-1\""), "le buche sono salvate");
                await Js("document.body.dispatchEvent(new KeyboardEvent('keydown',{key:'Delete',bubbles:true}))");
                await Until(() => Task.FromResult(!Holes().Contains("buca-2")), "Canc non elimina la buca.");
                Check(true, "buche: forma libera, angoli trascinabili, rettangolo trascinato, Canc");
                // Tolte le quote torna terreno piano, e il file torna com'era.
                await Click("#disable"); await Click("#disable");
                await Until(() => Task.FromResult(model.Entry(25) is null), "«Togli tutte le quote» non arriva al documento.");
                await Click("#save"); await Until(() => Task.FromResult(!model.IsDirty), "Salvataggio senza quote non riuscito.");
                Check(File.ReadAllBytes(quotesFile).AsSpan().SequenceEqual(quotesBefore), "tolte le quote, traversal.json torna identico");
                await Js("[...document.querySelectorAll('#maps button')].find(b=>b.textContent.startsWith('900')).click()");
                await Until(async () => (await Js("document.getElementById('identity').textContent")).Contains("900"), "Ritorno sulla 900.");

                // Il motore attuale non usa note: «Accendi» non scrive nulla.
                var mapFile = Path.Combine(root, "data", "Map901.json");
                var original = File.ReadAllText(mapFile);
                var current = new TraversalDocumentViewModel(await service.LoadAsync(project, descriptor), service);
                await current.EnableMapAsync(901);
                Check(current.MapList.Single(m => m.Id == 901).Enabled && File.ReadAllText(mapFile) == original && !original.Contains("<fusionTraversal"), "senza nota la 901 è attiva e il file della mappa non cambia");
                // Con un motore precedente la nota serve ancora: la si aggiunge da qui, e solo quella.
                var engine = Path.Combine(root, "js", "plugins", "zenkaiDevPlugins", "ZDP_FusionTraversal.js");
                var engineBytes = File.ReadAllBytes(engine);
                File.WriteAllText(engine, "const VERSION = \"0.14.2\";\n");
                var older = new TraversalDocumentViewModel(await service.LoadAsync(project, descriptor), service);
                Check(!older.MapList.Single(m => m.Id == 901).Enabled, "motore precedente: senza nota la 901 risulta spenta");
                await older.EnableMapAsync(901);
                Check(older.MapList.Single(m => m.Id == 901).Enabled && File.ReadAllText(mapFile).Contains("<fusionTraversal:on>"), "motore precedente: «Accendi» scrive la nota");
                File.WriteAllText(mapFile, original); File.WriteAllBytes(engine, engineBytes);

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
