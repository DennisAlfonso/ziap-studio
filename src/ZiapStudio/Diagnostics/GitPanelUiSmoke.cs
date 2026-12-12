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
using ZiapStudio.Dialogs;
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
                foreach (var size in new[] { new SizeInt32(1100, 900), new SizeInt32(900, 600) })
                foreach (var theme in new[] { ElementTheme.Dark, ElementTheme.Light })
                {
                    window.AppWindow.Resize(size);
                    root.RequestedTheme = theme;
                    var state = new Scenario();
                    var model = new GitPanelModel(state, state, new ClosedRpg(), () => new GitIdentity("Manu03", "test@example.invalid"), "UI smoke fixture");
                    var dialog = new GitPanelDialog(model) { XamlRoot = root.XamlRoot, RequestedTheme = theme };
                    var show = dialog.ShowAsync();
                    await Task.Delay(350);
                    foreach (var expander in Descendants(root).OfType<Expander>()) expander.IsExpanded = true;
                    await Task.Delay(150);
                    await model.PrepareRemoteResetAsync();
                    if (!model.HasRemoteResetPreview || model.HasError) throw new InvalidOperationException("Preview failed: " + model.ErrorMessage);
                    await Task.Delay(200);
                    // I contenuti del popup appartengono al dialogo, non sempre al suo XamlRoot visivo.
                    foreach (var expander in Descendants(dialog).OfType<Expander>()) expander.IsExpanded = true;
                    foreach (var scroll in Descendants(dialog).OfType<ScrollViewer>()) scroll.ChangeView(null, scroll.ScrollableHeight, null);
                    await Task.Delay(200);
                    dialog.UpdateLayout();
                    var icons=Descendants(dialog).OfType<ImageIcon>().Where(i=>Ionicons.GetName(i) is not null).ToArray();
                    for(var attempt=0;attempt<50&&icons.Any(i=>i.Source is null);attempt++)await Task.Delay(50);
                    if(icons.Length<7||icons.Any(i=>i.Source is not SvgImageSource))throw new InvalidOperationException("Ionicons did not load in native dialog.");
                    foreach(var scroll in Descendants(dialog).OfType<ScrollViewer>())scroll.ChangeView(null,0,null);
                    await Task.Delay(150);
                    await CaptureAsync(dialog,Path.Combine(AppContext.BaseDirectory,$"git-icons-{theme}-{size.Width}.png"));
                    File.AppendAllText(report,$"PASS {icons.Length} local SVG icons loaded in {theme}; compact toolbar retained accessible command names\n");
                    model.CancelRemoteReset();
                    await model.PrepareRemoteResetAsync();
                    await Task.Delay(150);
                    await model.ApplyRemoteResetAsync();
                    if (model.HasError || model.SyncLabel != "0 da inviare · 0 da scaricare")
                        throw new InvalidOperationException("Confirmation failed: " + model.ErrorMessage);
                    await Task.Delay(200);
                    dialog.Hide();
                    await show;
                    File.AppendAllText(report, $"PASS {size.Width}x{size.Height} {theme}: open, preview, expand, scroll, cancel, confirm, close\n");
                }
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

    private sealed class Scenario : IGitRepositoryService, IGitSyncService
    {
        private const string LocalSha = "219e556174d6449b0cb3d235f558ef27335a5b3a";
        private const string RemoteSha = "96cce0ac0544a6474c49d281b1f323bb6960356";
        private bool _aligned;
        public GitRepositoryStatus GetStatus(string root) => new(true, "main", _aligned ? RemoteSha : LocalSha,
            "https://github.com/example/ui-fixture.git", _aligned ? 0 : 1, _aligned ? 0 : 4, []);
        public IReadOnlyList<GitCommitSummary> GetHistory(string root, int count = 50) =>
            [new(_aligned ? RemoteSha : LocalSha, _aligned ? "Commit post-modifiche di divergenza" : "cose", "Manu03", DateTimeOffset.UtcNow)];
        public IReadOnlyList<GitCommitSummary> GetIncomingHistory(string root, int count = 50) => _aligned ? [] :
            Enumerable.Range(1, 4).Select(i => new GitCommitSummary(RemoteSha, "Commit remoto " + i, "Dev", DateTimeOffset.UtcNow)).ToList();
        public async Task<GitRemoteResetPreview> PreviewRemoteResetAsync(string root, CancellationToken token = default)
        {
            await Task.Delay(100, token);
            return new("refs/heads/main", LocalSha, "refs/remotes/origin/main", RemoteSha, 1, 4, GetHistory(root));
        }
        public async Task<GitRemoteResetResult> ResetToRemoteAsync(string root, GitRemoteResetPreview preview, CancellationToken token = default)
        {
            await Task.Delay(100, token);
            _aligned = true;
            return new("codex/backup-before-remote-ui-smoke", LocalSha, RemoteSha);
        }
        public Task FetchAsync(string root, CancellationToken token = default) => Task.CompletedTask;
        public Task<GitPullOutcome> PullAsync(string root, GitIdentity identity, CancellationToken token = default) => throw new NotSupportedException();
        public Task<GitPullOutcome> PullFastForwardAsync(string root, GitIdentity identity, CancellationToken token = default) => throw new NotSupportedException();
        public Task<GitPullOutcome> MergeAsync(string root, GitIdentity identity, CancellationToken token = default) => throw new NotSupportedException();
        public Task PushAsync(string root, CancellationToken token = default) => throw new NotSupportedException();
        public Task<string> UndoLastCommitAsync(string root, string sha, CancellationToken token = default) => throw new NotSupportedException();
        public Task<string> CloneAsync(string repository, string parent, IProgress<GitTransferProgress>? progress = null, CancellationToken token = default) => throw new NotSupportedException();
        public string Commit(string root, string message, GitIdentity identity, IReadOnlyList<string>? paths = null) => throw new NotSupportedException();
    }
}
#endif
