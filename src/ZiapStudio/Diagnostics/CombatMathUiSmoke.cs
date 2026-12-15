#if ZIAP_UI_SMOKE_TEST
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Combat;
using ZiapStudio.Services.Localization;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.ViewModels;
using ZiapStudio.Views;

namespace ZiapStudio.Diagnostics;

/// <summary>Real ClassWorkspaceView, VM and store, on an explicitly isolated project only.</summary>
internal static class CombatMathUiSmoke
{
    private sealed class Maker : IRpgMakerProcessProvider { public bool IsRpgMakerRunning() => false; }
    public static Window CreateWindow()
    {
        var root = Path.GetFullPath(Environment.GetEnvironmentVariable("ZIAP_COMBAT_MATH_PROJECT") ?? throw new InvalidOperationException("Isolated project required"));
        if (!root.Contains("\\.codex-temp\\", StringComparison.OrdinalIgnoreCase)) throw new IOException("Isolated project required");
        var output = Path.GetDirectoryName(root)!;
        var window = new Window { Title = "ZIAP Studio · Formule matematiche · copia isolata" };
        window.AppWindow.Resize(new SizeInt32(1400, 1000));
        var grid = new Grid(); window.Content = grid;
        grid.Loaded += async (_, _) =>
        {
            ClassWorkspaceViewModel? model = null;
            try
            {
                var files = new FileSystemService();
                var coordinator = new ProjectWriteCoordinator(files, processMonitor: new RpgMakerProcessMonitor(new Maker()));
                coordinator.OpenProject(root);
                var snapshots = new DocumentSnapshotService(files);
                var validation = new DocumentValidationService();
                var serializer = new JsonTextPatchSerializer(files);
                var store = new CombatDocumentStore(files, coordinator,
                    new DocumentSaveService(validation, new ExternalModificationDetector(files, snapshots), new AtomicJsonFileWriter(files, coordinator), snapshots, serializer),
                    validation, serializer, snapshots);
                var project = new ZiapProject { Id = "math-native", Name = "Math native", Path = root, ProjectType = KnownProjectTypes.RpgMakerMz };
                await store.OpenProjectAsync(project);
                var service = new CombatWorkspaceService(files, new CompositeLocalizationTextResolver(
                    new LocalizationService([new FusionLocalizationProvider(files)])));
                var descriptor = new DocumentDescriptor { Id = new DocumentId("math:classes"), DisplayName = "Classi", Kind = DocumentKind.RpgMakerDatabase, ResourceId = new Uri(CombatWorkspaceService.ResourceUri) };
                Task<FusionClassWorkspaceDocument> Load() => service.LoadAsync(project, descriptor, default,
                    (relative, token) => store.WorkingTextAsync(relative, token), store.BaselineStatuses);
                model = new(await Load(), Load, store);
                var view = new ClassWorkspaceView { DataContext = model }; grid.Children.Add(view);
                WebView2? web = null;
                async Task Until(string expression)
                {
                    for (var i = 0; i < 400; i++)
                    {
                        web ??= Descendants(view).OfType<WebView2>().FirstOrDefault();
                        if (web?.CoreWebView2 is { } core && await core.ExecuteScriptAsync(expression) == "true") return;
                        await Task.Delay(50);
                    }
                    throw new InvalidOperationException("Timeout: " + expression);
                }
                await Until("!!ui.workspace && !!window.ZiapMath");
                var core = web!.CoreWebView2;
                async Task Run(string script) => await core.ExecuteScriptAsync(script);
                async Task Check(string expression) { if (await core.ExecuteScriptAsync(expression) != "true") throw new InvalidOperationException(expression); }
                // Force the WebView network offline, then load the production page and bundled fonts again.
                await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
                await core.CallDevToolsProtocolMethodAsync("Network.emulateNetworkConditions", "{\"offline\":true,\"latency\":0,\"downloadThroughput\":0,\"uploadThroughput\":0}");
                core.Reload(); await Task.Delay(150);
                await Until("!!ui.workspace && !!window.ZiapMath");
                await Run(await File.ReadAllTextAsync(Path.Combine(output, "class-math.checks.js")));
                await Until("!!window.mathTestReport");
                await File.WriteAllTextAsync(Path.Combine(output, "renderer-report.json"), await core.ExecuteScriptAsync("mathTestReport"));
                await Check("mathTestReport.passed");
                await File.WriteAllTextAsync(Path.Combine(output, "workspace.json"), JsonSerializer.Serialize(model.Workspace, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                async Task Capture(string id, string name)
                {
                    await Run($"openFormula({JsonSerializer.Serialize(id)})");
                    await Run("document.fonts.ready.then(()=>window.fontsReady=true)");
                    await Until("window.fontsReady===true");
                    await Task.Delay(250);
                    await using var stream = File.Create(Path.Combine(output, name + ".png"));
                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream.AsRandomAccessStream());
                }
                foreach (var (id, name) in new[] { ("b2", "B2"), ("whisper", "W2"), ("conversion.cv1", "CV1"), ("sacrifice.abyss", "Prezzo-dell-Abisso") })
                    await Capture(id, name);
                // Genuine draft -> Apply -> Undo -> Redo -> Save through the page's production message bridge.
                const string key = "Skills:31:tag:FHD_B2_INITIAL";
                await Run("open(ui.workspace.classes.flatMap(c=>c.abilities).find(a=>a.id===31));ui.openFormulas.add('a31:*');ui.openFormulas.add('a31:b2');render()");
                await Run($"setDraft('{key}','600','500')");
                await Until("!!ui.plan?.canApply");
                await Check($"document.querySelector('[data-fdraft=\"{key}\"]').textContent.includes('600')");
                await Run("applyDraft()"); await Until("ui.editor.dirty && ui.draft.size===0");
                await Until("ui.workspace.classes.flatMap(c=>c.abilities).find(a=>a.id===31).formulas.find(f=>f.modelId==='b2').coefficients.some(c=>c.field?.edit?.value==='600')");
                await Run("document.getElementById('undo').click()"); await Until("!ui.editor.dirty && ui.editor.canRedo");
                await Run("document.getElementById('redo').click()"); await Until("ui.editor.dirty");
                await Run("document.getElementById('save').click()"); await Until("!ui.editor.dirty");
                await Until("ui.workspace.classes.flatMap(c=>c.abilities).find(a=>a.id===31).formulas.find(f=>f.modelId==='b2').coefficients.some(c=>c.field?.edit?.original==='600' && c.field.edit.baseline==='500')");
                // Restore only the isolated project's edited value, through the same authoring path.
                await Run($"setDraft('{key}','500','600')"); await Until("!!ui.plan?.canApply");
                await Run("applyDraft()"); await Until("ui.editor.dirty && ui.draft.size===0");
                await Run("document.getElementById('save').click()"); await Until("!ui.editor.dirty");
                // Local resource evidence and light/narrow layout in the actual WebView, with no network allowed.
                await Run("openFormula('b2')");
                window.AppWindow.Show();
                await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-color-scheme\",\"value\":\"light\"}]}");
                window.AppWindow.Resize(new SizeInt32(780, 850)); await Task.Delay(400);
                await Capture("b2", "B2-light-narrow");
                await Check("[...document.querySelectorAll('.math-scroll')].every(e=>e.scrollWidth<=e.clientWidth || getComputedStyle(e).overflowX==='auto')");
                await Check("performance.getEntriesByType('resource').every(e=>new URL(e.name).origin===location.origin)");
                await File.WriteAllTextAsync(Path.Combine(output, "resources.json"), await core.ExecuteScriptAsync("performance.getEntriesByType('resource').map(e=>e.name)"));
                await File.WriteAllTextAsync(Path.Combine(output, "native-report.json"), JsonSerializer.Serialize(new { passed = true, actualWebView = true, networkEmulatedOffline = true, offlineLocalResources = true, draftApplyUndoRedoSave = true, lightNarrow = true, snapshots = 5 }));
                // Leave the actual view available for visual inspection by Computer Use.
                window.AppWindow.Resize(new SizeInt32(1400, 1000));
                await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-color-scheme\",\"value\":\"dark\"}]}");
                await Run("openFormula('b2')");
            }
            catch (Exception e) { await File.WriteAllTextAsync(Path.Combine(output, "failure.txt"), e.ToString()); }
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
