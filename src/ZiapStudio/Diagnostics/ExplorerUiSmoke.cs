#if ZIAP_UI_SMOKE_TEST
using System.Collections.ObjectModel;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Providers;
using ZiapStudio.ViewModels;
using ZiapStudio.Views;

namespace ZiapStudio.Diagnostics;

/// <summary>Il pannello explorer vero su una copia di prova: una foto per sezione e il «mostra nel progetto».</summary>
internal static class ExplorerUiSmoke
{
    public static Window CreateWindow()
    {
        var root = Path.GetFullPath(Environment.GetEnvironmentVariable("ZIAP_TRAVERSAL_PROJECT") ?? throw new InvalidOperationException("Indicare il progetto isolato."));
        if (!root.Contains("scratchpad", StringComparison.OrdinalIgnoreCase)) throw new IOException("La prova legge solo un progetto isolato.");
        var output = Path.GetFullPath(Environment.GetEnvironmentVariable("ZIAP_TRAVERSAL_UI_OUTPUT") ?? Path.GetDirectoryName(root)!);
        Directory.CreateDirectory(output);
        var window = new Window { Title = "Explorer · sezioni" }; window.AppWindow.Resize(new SizeInt32(420, 1000));
        var host = new Grid { RequestedTheme = ElementTheme.Dark, Padding = new Thickness(12), Width = 280, Height = 900,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 32, 32, 32)) };
        window.Content = host;
        host.Loaded += async (_, _) =>
        {
            var log = new List<string>();
            try
            {
                var project = new ZiapProject { Id = "explorer", Name = "Explorer", Path = root, ProjectType = KnownProjectTypes.RpgMakerMz };
                var roots = new ObservableCollection<ProjectExplorerItemViewModel>();
                var view = new ProjectExplorerView { Roots = roots }; host.Children.Add(view);
                // Gli stessi strumenti che compone l'app.
                var files = new FileSystemService(); var plugins = new RpgMakerPluginRegistryService(files);
                var tools = new ProjectIntegrationService(
                [
                    new FusionAudioIntegrationProvider(plugins), new FusionBossIntegrationProvider(plugins), new FusionPuzzleIntegrationProvider(plugins),
                    new FusionWorldIntegrationProvider(files), new FusionStoryIntegrationProvider(files), new FusionSkillIntegrationProvider(files),
                    new LightingIntegrationProvider(plugins), new CollisionIntegrationProvider(files), new MapDrawingIntegrationProvider(files),
                    new MapLinksIntegrationProvider(files), new TraversalIntegrationProvider(files), new PrismaticConverterIntegrationProvider(files),
                    new CharacterAppearanceIntegrationProvider(files), new DropTablesIntegrationProvider(files),
                ]);
                foreach (var node in ExplorerSections.Arrange(await new ProjectProviderService(files, tools).BuildExplorerAsync(project)))
                    roots.Add(ProjectExplorerItemViewModel.FromRoot(node));
                async Task Shot(string name)
                {
                    await Task.Delay(700);
                    var bitmap = new RenderTargetBitmap(); await bitmap.RenderAsync(host);
                    var pixels = (await bitmap.GetPixelsAsync()).ToArray();
                    using var file = File.Create(Path.Combine(output, name + ".png")).AsRandomAccessStream();
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file);
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
                    await encoder.FlushAsync();
                }
                static IReadOnlyList<ProjectExplorerItemViewModel>? Chain(IEnumerable<ProjectExplorerItemViewModel> items, Func<ProjectExplorerItemViewModel, bool> match)
                {
                    foreach (var item in items)
                    {
                        if (match(item)) return [item];
                        if (Chain(item.Children, match) is { } rest) return [item, .. rest];
                    }
                    return null;
                }
                await Shot("explorer-strumenti");
                foreach (var (label, match) in new (string, Func<ProjectExplorerItemViewModel, bool>)[]
                {
                    ("mappe", i => i.Name.StartsWith("001")), ("dati", i => i.Name == "Attori"), ("file", i => i.Name == "Plugin"),
                    ("ritorno", i => i.Name == "Disegno"),
                })
                {
                    var found = await view.RevealAsync(Chain(roots, match) ?? []);
                    log.Add(label + ": " + (found ? "mostrato" : "NON mostrato"));
                    await Shot("explorer-" + label);
                }
                foreach (var (name, query) in new[] { ("cerca", "travers"), ("cerca-vuota", "zzzz") })
                {
                    view.Query = query;
                    log.Add(name + ": " + view.Hits.Count + " risultati");
                    await Shot("explorer-" + name);
                }
                view.Query = "";
                await Shot("explorer-dopo-ricerca");
                File.WriteAllLines(Path.Combine(output, "explorer.txt"), log);
            }
            catch (Exception error) { log.Add(error.ToString()); File.WriteAllLines(Path.Combine(output, "explorer.txt"), log); }
            finally { window.Close(); }
        };
        return window;
    }
}
#endif
