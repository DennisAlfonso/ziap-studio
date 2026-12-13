#if ZIAP_UI_SMOKE_TEST
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using ZiapStudio.Controls;
using ZiapStudio.Core.Git;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Diagnostics;
using ZiapStudio.Services.Fusion.Preflight;
using ZiapStudio.Services.Fusion.Preflight.World;
using ZiapStudio.Services.Fusion.World;
using ZiapStudio.Services.Git;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Diagnostics;

/// <summary>Compilato solo con ZiapUiSmokeTest=true. Dati fittizi, nessuna rete o scrittura a un repository.</summary>
internal static class GitPanelUiSmoke
{
    public static Window CreateWindow()
    {
        var root = new Grid();
        var window = new Window { Title = "ZIAP Studio · Git UI smoke", Content = root };
        window.AppWindow.Move(new PointInt32(-20000,-20000));
        var report = Path.Combine(AppContext.BaseDirectory, "git-ui-smoke.log");
        root.Loaded += async (_, _) =>
        {
            if (Environment.GetCommandLineArgs().Contains("--ui-smoke-crash", StringComparer.Ordinal))
            {
                root.DispatcherQueue.TryEnqueue(() => throw new InvalidOperationException("Diagnostic smoke: intentional WinUI exception"));
                return;
            }
            try
            {
                File.WriteAllText(report, "UI smoke started\n");
                await VerifySparseWorldPreflightAsync();
                await VerifyIoniconsAsync(root);
                File.AppendAllText(report, "PASS World preflight on UI thread: 3344 flags including 3295 null slots, project files unchanged\n");
                await VerifyGitDocumentAsync(window, root, report);
                File.AppendAllText(report, "PASS all scenarios\n");
                window.Close();
                Application.Current.Exit();
            }
            catch (Exception exception)
            {
                StudioDiagnostics.WriteException(exception, "GitPanelUiSmoke");
                File.AppendAllText(report, "FAIL " + exception + "\n");
                window.Close();
                Application.Current.Exit();
            }
        };
        return window;
    }
    private static async Task CaptureAsync(FrameworkElement element,string path)
    {
        var bitmap=new RenderTargetBitmap();await bitmap.RenderAsync(element);
        var buffer=await bitmap.GetPixelsAsync();var pixels=new byte[buffer.Length];using(var reader=DataReader.FromBuffer(buffer))reader.ReadBytes(pixels);
        using var stream=new InMemoryRandomAccessStream();var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bitmap.PixelWidth,(uint)bitmap.PixelHeight,96,96,pixels);await encoder.FlushAsync();
        stream.Seek(0);var bytes=new byte[stream.Size];using(var reader=new DataReader(stream.GetInputStreamAt(0))){await reader.LoadAsync((uint)bytes.Length);reader.ReadBytes(bytes);}await File.WriteAllBytesAsync(path,bytes);
    }
    private static async Task VerifyIoniconsAsync(Grid host)
    {
        var names=new[]{"server-outline","folder-open-outline","folder-outline","map-outline","scan-outline","bulb-outline","settings-outline","person-circle-outline","arrow-up-circle-outline","chevron-down-outline","menu-outline","language-outline","shield-checkmark-outline","body-outline","save-outline","documents-outline","layers-outline","image-outline","information-circle-outline","document-outline","extension-puzzle-outline","play-outline","stop-outline","open-outline"};
        var gallery=new Grid{Background=new SolidColorBrush(Microsoft.UI.Colors.Black),Padding=new Thickness(20)};
        for(var i=0;i<6;i++)gallery.ColumnDefinitions.Add(new ColumnDefinition());
        for(var i=0;i<5;i++)gallery.RowDefinitions.Add(new RowDefinition());
        var icons=new List<ImageIcon>();
        for(var i=0;i<names.Length;i++){
            var item=new StackPanel{Spacing=8,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            var icon=new ImageIcon{Width=28,Height=28,Foreground=new SolidColorBrush(Microsoft.UI.Colors.White)};Ionicons.SetName(icon,names[i]);icons.Add(icon);
            item.Children.Add(icon);item.Children.Add(new TextBlock{Text=names[i],FontSize=10,Foreground=new SolidColorBrush(Microsoft.UI.Colors.White)});Grid.SetColumn(item,i%6);Grid.SetRow(item,i/6);gallery.Children.Add(item);
        }
        var bar=new CommandBar{DefaultLabelPosition=CommandBarDefaultLabelPosition.Collapsed,IsDynamicOverflowEnabled=true,RequestedTheme=ElementTheme.Dark};
        foreach(var name in new[]{"arrow-undo-outline","arrow-redo-outline","save-outline"}){
            var icon=new ImageIcon{Width=20,Height=20};Ionicons.SetName(icon,name);icons.Add(icon);bar.PrimaryCommands.Add(new AppBarButton{Icon=icon,Label=name});
        }
        Grid.SetRow(bar,4);Grid.SetColumnSpan(bar,6);gallery.Children.Add(bar);
        host.Children.Add(gallery);await Task.Delay(150);
        for(var attempt=0;attempt<80&&icons.Any(i=>i.Source is null);attempt++)await Task.Delay(50);
        if(icons.Any(i=>i.Source is null))throw new InvalidOperationException("Missing SVG: "+string.Join(",",icons.Where(i=>i.Source is null).Select(Ionicons.GetName)));
        var original=icons[0].Source;icons[0].Foreground=new SolidColorBrush(Microsoft.UI.Colors.DeepSkyBlue);
        for(var attempt=0;attempt<50&&ReferenceEquals(original,icons[0].Source);attempt++)await Task.Delay(30);
        if(ReferenceEquals(original,icons[0].Source))throw new InvalidOperationException("SVG tint did not follow Foreground.");
        await CaptureAsync(gallery,Path.Combine(AppContext.BaseDirectory,"ionicons-native-gallery.png"));host.Children.Remove(gallery);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static async Task VerifySparseWorldPreflightAsync()
    {
        var fixture = Path.Combine(Path.GetTempPath(), "ziap-ui-world-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(fixture, "data"));
        try
        {
            var flags = "16," + string.Join(',', Enumerable.Repeat("null", 3295)) + "," + string.Join(',', Enumerable.Repeat("15", 48));
            var path = Path.Combine(fixture, "data", "Tilesets.json");
            var json = "[null,{\"id\":53,\"name\":\"Sparse\",\"tilesetNames\":[],\"flags\":[" + flags + "]}]";
            await File.WriteAllTextAsync(path, json);
            await File.WriteAllTextAsync(Path.Combine(fixture, "data", "Map001.json"), "{\"width\":1,\"height\":1,\"tilesetId\":53,\"data\":[0,null,0,0,0,null]}");
            var fileSystem = new FileSystemService();
            var provider = new FusionWorldPreflightProvider(new FusionWorldWorkspaceService(fileSystem), new FusionWorldIntegrationProvider(fileSystem));
            var project = new ZiapProject { Id = "ui-world-fixture", Name = "Fixture", Path = fixture, ProjectType = KnownProjectTypes.RpgMakerMz, IsZiapInitialized = true };
            var result = await new PreflightScanner([provider]).ScanAsync(project, []);
            if (result.ActiveIssues.Any(issue => issue.RuleId is "preflight.provider-failed" or "world.workspace.invalid"))
                throw new InvalidOperationException("World preflight did not process sparse flags.");
            if (await File.ReadAllTextAsync(path) != json) throw new InvalidOperationException("Preflight modified project data.");
        }
        finally
        {
            Directory.Delete(fixture, true);
        }
    }

    private sealed class ClosedRpg : IRpgMakerProcessProvider
    {
        public bool IsRpgMakerRunning() => false;
    }

    private sealed class NoBroker : IGitAccessBroker
    {
        public Task<GitAccessGrant> RequestAccessAsync(string repository, GitAccessLevel level, CancellationToken token = default) =>
            throw new NotSupportedException("Lo smoke test non usa la rete.");
    }

    private static async Task VerifyGitDocumentAsync(Window window, Grid root, string report)
    {
        var fixture = Path.Combine(Path.GetTempPath(), "ziap-ui-git-" + Guid.NewGuid().ToString("N"));
        try
        {
            CreateRepository(fixture);
            var recycle = Path.Combine(fixture, "ziap-smoke-recycle.txt");
            File.WriteAllText(recycle, "smoke");
            Platform.ProjectFileShell.MoveToRecycleBin(recycle);
            if (File.Exists(recycle)) throw new InvalidOperationException("Recycle bin failed.");
            File.AppendAllText(report, "PASS new file moved to the Windows recycle bin\n");

            foreach (var size in new[] { new SizeInt32(1300, 900), new SizeInt32(900, 640) })
            foreach (var theme in new[] { ElementTheme.Dark, ElementTheme.Light })
            {
                window.AppWindow.Resize(size);
                root.RequestedTheme = theme;
                root.Background = new SolidColorBrush(theme == ElementTheme.Dark
                    ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 243, 243, 243));
                var model = new GitPanelModel(new LibGit2GitRepositoryService(), new LibGit2GitSyncService(new NoBroker()),
                    new ClosedRpg(), () => new GitIdentity("Manu03", "test@example.invalid"), fixture);
                var view = new Views.GitDocumentView { DataContext = model };
                root.Children.Add(view);
                await model.RefreshAsync();
                await Task.Delay(500);
                if (model.HasError || model.Graph.Count < 4 || model.Changes.Count != 3 || model.StagedChanges.Count != 1)
                    throw new InvalidOperationException($"Fixture not shown: {model.ErrorMessage} {model.Graph.Count}/{model.Changes.Count}/{model.StagedChanges.Count}");
                var icons = Descendants(view).OfType<ImageIcon>().Where(i => Ionicons.GetName(i) is not null && i.ActualWidth > 0).ToArray();
                for (var attempt = 0; attempt < 60 && icons.Any(i => i.Source is null); attempt++) await Task.Delay(50);
                if (icons.Any(i => i.Source is null))
                    throw new InvalidOperationException("Missing SVG: " + string.Join(",", icons.Where(i => i.Source is null).Select(Ionicons.GetName).Distinct()));
                view.UpdateLayout();
                await CaptureAsync(root, Path.Combine(AppContext.BaseDirectory, $"git-tab-{theme}-{size.Width}.png"));

                var menu = view.BuildRowMenu(model.Changes.First(), model);
                menu.ShowAt(view);
                await Task.Delay(250);
                var items = menu.Items.OfType<MenuFlyoutItem>().ToArray();
                File.AppendAllText(report, "menu: " + string.Join(" | ", items.Select(i => i.Text + (i.IsEnabled ? "" : " (off)"))) + "\n");
                menu.Hide();
                await Task.Delay(150);

                var versions = await model.ReadVersionsAsync(model.Changes.First(c => c.Letter == "M"));
                var diff = Dialogs.GitDiffDialog.Changes("data/Items.json", "Prima", "Sul tuo computer", versions, root.XamlRoot);
                diff.XamlRoot = root.XamlRoot;
                diff.RequestedTheme = theme;
                var shown = diff.ShowAsync();
                await Task.Delay(500);
                await CaptureAsync(diff, Path.Combine(AppContext.BaseDirectory, $"git-diff-{theme}-{size.Width}.png"));
                diff.Hide();
                await shown;

                root.Children.Remove(view);
                File.AppendAllText(report, $"PASS {size.Width}x{size.Height} {theme}: tab, icons, context menu, diff\n");
            }
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(fixture, true);
        }
    }

    private static void CreateRepository(string path)
    {
        Directory.CreateDirectory(Path.Combine(path, "data"));
        LibGit2Sharp.Repository.Init(path);
        using var repository = new LibGit2Sharp.Repository(path);
        repository.Refs.UpdateTarget("HEAD", "refs/heads/main");
        var clock = DateTimeOffset.Now.AddDays(-1);
        LibGit2Sharp.Commit Commit(string file, string content, string message, string author)
        {
            File.WriteAllText(Path.Combine(path, file), content);
            LibGit2Sharp.Commands.Stage(repository, file);
            clock = clock.AddHours(1);
            var signature = new LibGit2Sharp.Signature(author, "dev@example.invalid", clock);
            return LibGit2Sharp.RepositoryExtensions.Commit(repository, message, signature, signature);
        }

        var items = "[\n" + string.Join(",\n", Enumerable.Range(1, 30).Select(i => $"{{\"id\":{i},\"price\":{i * 10}}}")) + "\n]\n";
        Commit("data/Items.json", items, "Primo import del progetto", "Manu03");
        var split = Commit("data/Map001.json", "{}\n", "Creazione di tre mappe", "Manu03");
        var side = LibGit2Sharp.RepositoryExtensions.CreateBranch(repository, "side", split);
        LibGit2Sharp.Commands.Checkout(repository, side);
        Commit("data/Map002.json", "{}\n", "Modifica al ciclo giorno e notte della mappa 46", "YuukiToyaro");
        LibGit2Sharp.Commands.Checkout(repository, repository.Branches["main"]);
        Commit("data/Map003.json", "{}\n", "Aggiunge il sistema di bilanciamento del gioco", "DennisAlfonso");
        var signature = new LibGit2Sharp.Signature("Manu03", "dev@example.invalid", clock.AddMinutes(30));
        LibGit2Sharp.RepositoryExtensions.Merge(repository, repository.Branches["side"], signature);
        repository.Branches.Remove("side");
        repository.Network.Remotes.Add("origin", "https://github.com/example/fusion-hexella-dive.git");
        repository.Refs.Add("refs/remotes/origin/main", repository.Head.Tip.Id);
        repository.Config.Set("branch.main.remote", "origin");
        repository.Config.Set("branch.main.merge", "refs/heads/main");
        Commit("data/Map001.json", "{\"a\":1}\n", "Adotta i profili dei tileset", "DennisAlfonso");

        File.WriteAllText(Path.Combine(path, "data/Map002.json"), "{\"staged\":true}\n");
        LibGit2Sharp.Commands.Stage(repository, "data/Map002.json");
        File.WriteAllText(Path.Combine(path, "data/Items.json"), items.Replace("\"price\":150", "\"price\":999"));
        File.Delete(Path.Combine(path, "data/Map003.json"));
        File.WriteAllText(Path.Combine(path, "data/Map004.json"), "{}\n");
    }
}
#endif
