using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.Services.Updates;
using Windows.Graphics;
using ZiapStudio.Platform.Windows;
using ZiapStudio.Services;
using ZiapStudio.Services.Git;
using ZiapStudio.Services.Assets;
using ZiapStudio.Services.Authentication;
using ZiapStudio.Services.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Preflight;
using ZiapStudio.Services.Fusion.Audio;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.Fusion.Skills;
using ZiapStudio.Services.Fusion.Story;
using ZiapStudio.Services.Initialization;
using ZiapStudio.Services.Integration.Console;
using ZiapStudio.Services.Integration.Remote;
using ZiapStudio.Services.Providers;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.ViewModels;

namespace ZiapStudio;

public sealed partial class MainWindow : Window
{
    private const int MinimumWindowWidth = 1100;
    private const int MinimumWindowHeight = 700;
    private readonly MainPage _mainPage;
    private readonly StudioLayoutSettingsService _layoutSettingsService;
    private readonly ProjectChangeMonitor _projectChangeMonitor;
    private RectInt32 _lastRestoredBounds;
    private bool _allowClose;
    private bool _closeConfirmationInProgress;
    private readonly StudioUpdateStartup? _updateStartup;

    public MainWindow(
        ProjectService projectService,
        ProjectInitializationService projectInitializationService,
        ProjectIdGenerator projectIdGenerator,
        ProjectProviderService projectProviderService,
        DocumentService documentService,
        AssetPreviewService assetPreviewService,
        DocumentEditSessionFactory editSessionFactory,
        DocumentSaveService documentSaveService,
        FusionBossAuthoringService fusionBossAuthoringService,
        IRecentProjectService recentProjectService,
        WindowsShellService shellService,
        ConsoleIntegrationService consoleIntegrationService,
        RemoteLocalizationService remoteLocalizationService,
        PublishedLocalizationSyncService publishedLocalizationSyncService,
        StoryLocalizationAuthoringService storyLocalizationAuthoringService,
        StoryCompositionService storyCompositionService,
        ZiapAuthenticationService authenticationService,
        PreflightScanner preflightScanner,
        PreflightSuppressionStore preflightSuppressionStore,
        FusionAudioCatalogService fusionAudioCatalogService,
        FusionAudioPlaybackResolver fusionAudioPlaybackResolver,
        AudioPreviewService audioPreviewService,
        StudioLayoutSettingsService layoutSettingsService,
        StudioLayoutSettings layoutSettings,
        ProjectWriteCoordinator projectWriteCoordinator,
        ProjectChangeMonitor projectChangeMonitor,
        FusionSkillWorkspaceService fusionSkillWorkspaceService,
        FusionBossBarPresetService bossBarPresets,
        ZiapStudio.Services.Fusion.Combat.CombatDocumentStore combatStore,
        GitPanelFactory gitPanelFactory,
        StudioUpdatesViewModel updates,
        StudioUpdateStartup? updateStartup = null)
    {
        InitializeComponent();

        _layoutSettingsService = layoutSettingsService;
        _projectChangeMonitor = projectChangeMonitor;
        _updateStartup = updateStartup;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");
        ApplyWindowLayout(layoutSettings);

        var viewModel = new MainPageViewModel(
            projectService,
            projectInitializationService,
            projectIdGenerator,
            projectProviderService,
            documentService,
            assetPreviewService,
            editSessionFactory,
            documentSaveService,
            fusionBossAuthoringService,
            recentProjectService,
            new WindowsFolderPickerService(AppWindow.Id),
            shellService,
            consoleIntegrationService,
            remoteLocalizationService,
            publishedLocalizationSyncService,
            storyLocalizationAuthoringService,
            storyCompositionService,
            authenticationService,
            preflightScanner,
            preflightSuppressionStore,
            fusionAudioCatalogService,
            fusionAudioPlaybackResolver,
            audioPreviewService,
            projectWriteCoordinator,
            projectChangeMonitor,
            fusionSkillWorkspaceService,
            bossBarPresets,
            combatStore);
        _mainPage = new MainPage(viewModel, layoutSettings, gitPanelFactory, updates);
        updates.InstallRequested = InstallUpdateAsync;
        if (_updateStartup is not null)
        {
            _mainPage.IsEnabled = false;
            _mainPage.SessionReady += ConfirmUpdatedStartup;
        }
        else _mainPage.SessionReady += ShowUpdateResult;
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated) _mainPage.WindowActivated();
        };
        RootFrame.Content = _mainPage;
        AppWindow.Changed += AppWindow_Changed;
        AppWindow.Closing += AppWindow_Closing;
    }

    private void ApplyWindowLayout(StudioLayoutSettings settings)
    {
        var displayArea = settings is { WindowX: int savedX, WindowY: int savedY }
            ? DisplayArea.GetFromPoint(
                new PointInt32(savedX, savedY),
                DisplayAreaFallback.Primary)
            : DisplayArea.GetFromWindowId(
                AppWindow.Id,
                DisplayAreaFallback.Primary);
        var workArea = displayArea.WorkArea;
        var width = Math.Min(
            Math.Max(MinimumWindowWidth, settings.WindowWidth),
            workArea.Width);
        var height = Math.Min(
            Math.Max(MinimumWindowHeight, settings.WindowHeight),
            workArea.Height);
        var x = settings.WindowX ?? workArea.X + ((workArea.Width - width) / 2);
        var y = settings.WindowY ?? workArea.Y + ((workArea.Height - height) / 2);
        x = Math.Clamp(x, workArea.X, workArea.X + workArea.Width - width);
        y = Math.Clamp(y, workArea.Y, workArea.Y + workArea.Height - height);
        _lastRestoredBounds = new RectInt32(x, y, width, height);
        AppWindow.MoveAndResize(_lastRestoredBounds);

        if (settings.IsMaximized && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (sender.Presenter is not OverlappedPresenter
            {
                State: OverlappedPresenterState.Restored,
            })
        {
            return;
        }

        var workArea = DisplayArea.GetFromWindowId(
            sender.Id,
            DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min(
            Math.Max(MinimumWindowWidth, sender.Size.Width),
            workArea.Width);
        var height = Math.Min(
            Math.Max(MinimumWindowHeight, sender.Size.Height),
            workArea.Height);
        if (width != sender.Size.Width || height != sender.Size.Height)
        {
            sender.Resize(new SizeInt32(width, height));
        }

        _lastRestoredBounds = new RectInt32(
            sender.Position.X,
            sender.Position.Y,
            width,
            height);
    }

    private async void AppWindow_Closing(
        Microsoft.UI.Windowing.AppWindow sender,
        Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_allowClose)
        {
            return;
        }

        args.Cancel = true;
        if (_mainPage.ViewModel.HasShutdownBlockingOperations || _mainPage.Updates.IsInstalling)
        {
            return;
        }

        if (_closeConfirmationInProgress)
        {
            return;
        }

        _closeConfirmationInProgress = true;
        try
        {
            if (!await _mainPage.ConfirmCloseDirtyDocumentsAsync())
            {
                return;
            }

            await FinishCloseAsync();
        }
        finally
        {
            _closeConfirmationInProgress = false;
        }
    }

    private async Task<bool> InstallUpdateAsync(StudioReleaseOption release, string packagePath, CancellationToken cancellationToken)
    {
        if (_closeConfirmationInProgress || _mainPage.ViewModel.HasShutdownBlockingOperations) return false;
        _closeConfirmationInProgress = true;
        PreparedStudioUpdate? prepared = null;
        try
        {
            var executable = Environment.ProcessPath ?? throw new StudioUpdateException("Percorso di Studio non disponibile.");
            var dialog = new ContentDialog
            {
                XamlRoot = _mainPage.XamlRoot,
                Title = "Installare e riavviare ZIAP Studio?",
                Content = $"Versione {release.Manifest.Version} · build {release.Manifest.Build}\n\nCartella: {Path.GetDirectoryName(executable)}\n\nStudio controllerà le modifiche non salvate prima di chiudersi. Se l'aggiornamento non riesce, proverà a ripristinare la versione precedente.",
                PrimaryButtonText = "Installa e riavvia", CloseButtonText = "Più tardi", DefaultButton = ContentDialogButton.Close,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
            cancellationToken.ThrowIfCancellationRequested();
            prepared = await StudioUpdateHost.PrepareAsync(executable, packagePath,
                "win-" + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
                release.Manifest, release.SignedManifest ?? throw new StudioUpdateException("Release senza firma."), cancellationToken);
            if (_mainPage.ViewModel.HasShutdownBlockingOperations) throw new StudioUpdateException("Attendi il completamento delle operazioni in corso e riprova.");
            _mainPage.IsEnabled = false;
            _mainPage.ViewModel.ReturnExternalEditors();
            if (!await _mainPage.ConfirmCloseDirtyDocumentsAsync()) return false;
            cancellationToken.ThrowIfCancellationRequested();
            await SaveLayoutAsync();
            cancellationToken.ThrowIfCancellationRequested();
            prepared.CommitShutdown();
            try { await FinishCloseAsync(saveLayout: false); }
            catch { prepared.AbortShutdown(); throw; }
            return true;
        }
        finally
        {
            prepared?.Dispose();
            if (!_allowClose) _mainPage.IsEnabled = true;
            _closeConfirmationInProgress = false;
        }
    }

    private async Task FinishCloseAsync(bool saveLayout = true)
    {
        if (saveLayout) await SaveLayoutAsync();
        _mainPage.StopUpdates();
        _mainPage.ViewModel.CloseExternalSurfaces();
        _projectChangeMonitor.Dispose();
        _allowClose = true;
        Close();
    }

    private async void ConfirmUpdatedStartup(object? sender, EventArgs e)
    {
        try { await _updateStartup!.ConfirmAsync(); _mainPage.IsEnabled = true; }
        catch (Exception exception)
        {
            ZiapStudio.Services.Diagnostics.StudioDiagnostics.WriteException(exception, "Update.StartupConfirmation");
            // No editing is enabled before the helper confirms the transaction. It can safely restore this child.
            _allowClose = true;
            Close();
        }
    }

    private async void ShowUpdateResult(object? sender, EventArgs e)
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(args, "--ziap-update-result");
        if (index < 0 || index + 1 >= args.Length) return;
        try
        {
            var job = StudioUpdateTransaction.ReadJob(args[index + 1]);
            if (!string.Equals(job.InstallDirectory, AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return;
            var journal = StudioUpdateTransaction.ReadJournal(job);
            var errorPath = Path.Combine(StudioUpdateTransaction.JobDirectory(job), "error.txt");
            var message = journal?.Error ?? (File.Exists(errorPath) ? await File.ReadAllTextAsync(errorPath) : "Aggiornamento interrotto.");
            await new ContentDialog { XamlRoot = _mainPage.XamlRoot, Title = "Aggiornamento non completato",
                Content = "È stata riavviata la versione precedente di Studio.\n\n" + message, CloseButtonText = "Continua" }.ShowAsync();
        }
        catch (Exception exception) { ZiapStudio.Services.Diagnostics.StudioDiagnostics.WriteException(exception, "Update.ShowResult"); }
    }

    private async Task SaveLayoutAsync()
    {
        var isMaximized = AppWindow.Presenter is OverlappedPresenter
        {
            State: OverlappedPresenterState.Maximized,
        };
        var pageLayout = _mainPage.CaptureLayoutSettings();
        var settings = pageLayout with
        {
            WindowX = _lastRestoredBounds.X,
            WindowY = _lastRestoredBounds.Y,
            WindowWidth = _lastRestoredBounds.Width,
            WindowHeight = _lastRestoredBounds.Height,
            IsMaximized = isMaximized,
        };

        try
        {
            await _layoutSettingsService.SaveAsync(settings);
        }
        catch (SettingsException)
        {
            // Il layout non deve mai impedire la chiusura dell'applicazione.
        }
    }
}
