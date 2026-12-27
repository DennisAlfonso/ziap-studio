using Microsoft.UI.Xaml;
using ZiapStudio.Platform.Windows;
using ZiapStudio.Services;
using ZiapStudio.Services.Assets;
using ZiapStudio.Services.Authentication;
using ZiapStudio.Services.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Preflight;
using ZiapStudio.Services.Fusion.Audio;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.Fusion.Puzzles;
using ZiapStudio.Services.Fusion.World;
using ZiapStudio.Services.Fusion.Skills;
using ZiapStudio.Services.Fusion.Story;
using ZiapStudio.Services.Localization;
using ZiapStudio.Services.Fusion.Preflight.Audio;
using ZiapStudio.Services.Fusion.Preflight.Bosses;
using ZiapStudio.Services.Fusion.Preflight.World;
using ZiapStudio.Services.Fusion.Preflight.Weapons;
using ZiapStudio.Services.Fusion.Weapons;
using ZiapStudio.Services.Initialization;
using ZiapStudio.Services.Integration.Console;
using ZiapStudio.Services.Integration.Remote;
using ZiapStudio.Services.Providers;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Lighting;
using ZiapStudio.Services.Git;
using ZiapStudio.Services.Updates;
using ZiapStudio.ViewModels;
using System.Reflection;
using System.Runtime.InteropServices;
using ZiapStudio.Services.Diagnostics;

namespace ZiapStudio;

public partial class App : Application
{
    private Window? _window;
    private FileStream? _installationLease;

    public App()
    {
        var assembly = typeof(App).Assembly;
        var version = (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown").Split('+')[0];
        var build = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "StudioBuild")?.Value;
        StudioDiagnostics.Initialize(version, int.TryParse(build, out var number) ? number : 0);
        if (assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a.Key == "DiagnosticCapture" && a.Value == "true"))
        {
            AppDomain.CurrentDomain.FirstChanceException += (_, e) => StudioDiagnostics.RecordFirstChance(e.Exception);
            StudioDiagnostics.Record("FirstChanceCapture.Enabled · bounded InvalidOperationException reports");
        }
        UnhandledException += (_, e) => StudioDiagnostics.WriteException(e.Exception, $"WinUI.UnhandledException · {e.Message}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            StudioDiagnostics.WriteException(e.ExceptionObject as Exception ?? new Exception("Eccezione non gestita senza oggetto Exception."),
                $"AppDomain.UnhandledException · terminating={e.IsTerminating}");
        TaskScheduler.UnobservedTaskException += (_, e) => StudioDiagnostics.WriteException(e.Exception, "TaskScheduler.UnobservedTaskException");
        StudioDiagnostics.Record("App.InitializeComponent");
        InitializeComponent();
        StudioDiagnostics.Record("App.Initialized");
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        StudioDiagnostics.Record("App.OnLaunched");
#if ZIAP_UI_SMOKE_TEST
        if (Environment.GetCommandLineArgs().Contains("--combat-math-smoke", StringComparer.Ordinal))
        {
            _window = Diagnostics.CombatMathUiSmoke.CreateWindow(); _window.Activate(); return;
        }
        if(Environment.GetCommandLineArgs().Contains("--lighting-context-smoke",StringComparer.Ordinal))
        {
            _window=Diagnostics.LightingContextUiSmoke.CreateWindow();_window.Activate();return;
        }
        if(Environment.GetCommandLineArgs().Contains("--tileset-smoke",StringComparer.Ordinal))
        {
            _window=Diagnostics.TilesetUiSmoke.CreateWindow();_window.Activate();return;
        }
        if (Environment.GetCommandLineArgs().Contains("--explorer-smoke", StringComparer.Ordinal))
        {
            _window = Diagnostics.ExplorerUiSmoke.CreateWindow();
            _window.Activate();
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--map-stamp-smoke", StringComparer.Ordinal))
        {
            _window = Diagnostics.MapStampUiSmoke.CreateWindow();
            _window.Activate();
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--map-drawing-smoke", StringComparer.Ordinal))
        {
            _window = Diagnostics.MapDrawingUiSmoke.CreateWindow();
            _window.Activate();
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--psychic-smoke", StringComparer.Ordinal))
        {
            _window = Diagnostics.PsychicUiSmoke.CreateWindow();
            _window.Activate();
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--traversal-smoke", StringComparer.Ordinal))
        {
            _window = Diagnostics.TraversalUiSmoke.CreateWindow();
            _window.Activate();
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--collision-smoke", StringComparer.Ordinal))
        {
            _window = Diagnostics.CollisionUiSmoke.CreateWindow();
            _window.Activate();
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--git-panel-smoke", StringComparer.Ordinal))
        {
            _window = Diagnostics.GitPanelUiSmoke.CreateWindow();
            _window.Activate();
            return;
        }
#endif
        var startupAssembly = typeof(App).Assembly;
        var startupVersion = (startupAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];
        var startupBuildText = startupAssembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "StudioBuild")?.Value;
        StudioUpdateStartup? updateStartup;
        try
        {
            _installationLease = StudioUpdateFiles.OpenApplicationLease(AppContext.BaseDirectory);
            updateStartup = StudioUpdateStartup.Read(Environment.GetCommandLineArgs(), AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
                startupVersion, int.TryParse(startupBuildText, out var startupBuild) ? startupBuild : 1);
            if (updateStartup is null && StudioUpdateStartup.StartRecoveryIfNeeded(AppContext.BaseDirectory)) { Exit(); return; }
            if (updateStartup is null) StudioUpdateCleanup.Collect(AppContext.BaseDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or StudioUpdateException)
        {
            StudioDiagnostics.WriteException(exception, "Update.StartupGuard");
            NativeUpdateMessage(exception.Message);
            Exit(); return;
        }
        var fileSystem = new FileSystemService();
        var settingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Zenkaiverse",
            "ZIAP Studio");
        var settingsPath = Path.Combine(settingsDirectory, "settings.json");
        var bossBarPresets = new FusionBossBarPresetService(Path.Combine(settingsDirectory, "boss-bars.json"));
        await bossBarPresets.LoadAsync();
        var layoutSettingsService = new StudioLayoutSettingsService(
            fileSystem,
            Path.Combine(settingsDirectory, "layout.json"));
        var layoutSettings = await layoutSettingsService.LoadAsync();
        var projectIdGenerator = new ProjectIdGenerator();
        var projectWriteCoordinator = new ProjectWriteCoordinator(fileSystem);
        var projectChangeMonitor = new ProjectChangeMonitor(
            fileSystem,
            projectWriteCoordinator.SelfWrites);
        var atomicJsonWriter = new AtomicJsonFileWriter(fileSystem, projectWriteCoordinator);
        var prismaticService = new ZiapStudio.Services.Fusion.Prismatic.PrismaticConverterService(fileSystem, atomicJsonWriter);
        var dropTablesService = new ZiapStudio.Services.Fusion.Drops.DropTablesService(fileSystem, atomicJsonWriter);
        var pluginRegistry = new RpgMakerPluginRegistryService(fileSystem);
        var fusionAudioIntegrationProvider = new FusionAudioIntegrationProvider(pluginRegistry);
        var fusionBossIntegrationProvider = new FusionBossIntegrationProvider(pluginRegistry);
        var fusionPuzzleIntegrationProvider = new FusionPuzzleIntegrationProvider(pluginRegistry);
        var fusionWorldIntegrationProvider = new FusionWorldIntegrationProvider(fileSystem);
        var fusionStoryIntegrationProvider = new FusionStoryIntegrationProvider(fileSystem);
        var fusionSkillIntegrationProvider = new FusionSkillIntegrationProvider(fileSystem);
        var projectIntegrationService = new ProjectIntegrationService(
        [
            fusionAudioIntegrationProvider,
            fusionBossIntegrationProvider,
            fusionPuzzleIntegrationProvider,
            fusionWorldIntegrationProvider,
            fusionStoryIntegrationProvider,
            fusionSkillIntegrationProvider,
            new LightingIntegrationProvider(pluginRegistry),
            new CollisionIntegrationProvider(fileSystem),
            new MapDrawingIntegrationProvider(fileSystem),
            new MapLinksIntegrationProvider(fileSystem),
            new TraversalIntegrationProvider(fileSystem),
            new PrismaticConverterIntegrationProvider(fileSystem),
            new CharacterAppearanceIntegrationProvider(fileSystem),
            new DropTablesIntegrationProvider(fileSystem),
        ]);
        var fusionAudioCatalogService = new FusionAudioCatalogService(
            fileSystem,
            pluginRegistry,
            atomicJsonWriter);
        var fusionAudioPlaybackResolver = new FusionAudioPlaybackResolver(
            fusionAudioCatalogService);
        var fusionBossWorkspaceService = new FusionBossWorkspaceService(
            fileSystem,
            pluginRegistry);
        var fusionPuzzleWorkspaceService = new FusionPuzzleWorkspaceService(
            fileSystem,
            pluginRegistry);
        var fusionWorldWorkspaceService = new FusionWorldWorkspaceService(fileSystem);
        var localizationService = new LocalizationService(
        [
            new FusionLocalizationProvider(fileSystem),
        ]);
        var fusionStoryWorkspaceService = new FusionStoryWorkspaceService(
            fileSystem,
            new RpgMakerStoryCommandParser(
                new CompositeLocalizationTextResolver(localizationService)));
        var fusionSkillWorkspaceService = new FusionSkillWorkspaceService(
            fileSystem,
            new CompositeLocalizationTextResolver(localizationService));
        var combatSnapshots = new DocumentSnapshotService(fileSystem);
        var combatValidation = new DocumentValidationService();
        var combatSerializer = new JsonTextPatchSerializer(fileSystem);
        var combatStore = new ZiapStudio.Services.Fusion.Combat.CombatDocumentStore(
            fileSystem,
            projectWriteCoordinator,
            new DocumentSaveService(combatValidation, new ExternalModificationDetector(fileSystem, combatSnapshots), atomicJsonWriter, combatSnapshots, combatSerializer),
            combatValidation,
            combatSerializer,
            combatSnapshots);
        var databaseDocumentProvider = new RpgMakerDatabaseDocumentProvider(fileSystem);
        var documentResolver = new DocumentResolver(
        [
            // Prima del provider generico: Database -> Classi apre il workspace Classi nei progetti Fusion.
            new FusionClassDocumentProvider(
                new ZiapStudio.Services.Fusion.Combat.CombatWorkspaceService(
                    fileSystem, new CompositeLocalizationTextResolver(localizationService)),
                databaseDocumentProvider,
                combatStore),
            // Prima del provider generico: Database -> Nemici apre il workspace Nemici.
            new FusionEnemyDocumentProvider(
                new ZiapStudio.Services.Fusion.Enemies.FusionEnemyWorkspaceService(
                    fileSystem,
                    pluginRegistry,
                    new CompositeLocalizationTextResolver(localizationService))),
            new TilesetDocumentProvider(new ZiapStudio.Services.Tilesets.TilesetWorkspaceService(fileSystem)),
            databaseDocumentProvider,
            new FusionAudioDocumentProvider(fusionAudioCatalogService),
            new FusionBossDocumentProvider(fusionBossWorkspaceService),
            new FusionPuzzleDocumentProvider(fusionPuzzleWorkspaceService),
            new FusionWorldDocumentProvider(fusionWorldWorkspaceService),
            new FusionStoryDocumentProvider(fusionStoryWorkspaceService),
            new FusionSkillDocumentProvider(fusionSkillWorkspaceService),
            new LightingDocumentProvider(new LightingWorkspaceService(fileSystem, pluginRegistry, atomicJsonWriter, projectWriteCoordinator)),
            new CollisionDocumentProvider(new ZiapStudio.Services.Collisions.CollisionWorkspaceService(fileSystem, pluginRegistry)),
            new MapDrawingDocumentProvider(new ZiapStudio.Services.Maps.MapDrawingWorkspaceService(fileSystem,atomicJsonWriter,projectWriteCoordinator)),
            new MapLinksDocumentProvider(new ZiapStudio.Services.Maps.MapLinksService(fileSystem, projectWriteCoordinator)),
            new TraversalDocumentProvider(new ZiapStudio.Services.Traversal.TraversalWorkspaceService(fileSystem)),
            new PrismaticConverterDocumentProvider(prismaticService),
            new CharacterAppearanceDocumentProvider(new ZiapStudio.Services.Fusion.Appearance.CharacterAppearanceService(fileSystem)),
            new DropTablesDocumentProvider(dropTablesService),
        ]);
        var assetPreviewService = new AssetPreviewService(
            new AssetResolver(new RpgMakerAssetProvider(fileSystem)),
            new RpgMakerAssetPreviewProvider(fileSystem));
        var snapshotService = new DocumentSnapshotService(fileSystem);
        var externalModificationDetector = new ExternalModificationDetector(
            fileSystem,
            snapshotService);
        var documentSaveService = new DocumentSaveService(
            new DocumentValidationService(),
            externalModificationDetector,
            atomicJsonWriter,
            snapshotService,
            new JsonTextPatchSerializer(fileSystem));
        var fusionBossAuthoringService = new FusionBossAuthoringService(
            externalModificationDetector,
            atomicJsonWriter,
            snapshotService,
            fileSystem);
        var shellService = new WindowsShellService();
        var consoleIntegrationService = new ConsoleIntegrationService(
            new ConsoleDeepLinkBuilder(GetConsoleBaseUri()),
            shellService);
        var firebaseTokenService = new FirebaseTokenService(
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
            GetFirebaseWebApiKey());
        var authenticationService = new ZiapAuthenticationService(
            new ZiapBrowserAuthorizationService(
                new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
                shellService,
                GetOAuthAuthorizeUri(),
                GetOAuthTokenUri(),
                GetOAuthFirebaseCustomTokenUri()),
            firebaseTokenService,
            new ZiapAppSessionService(
                new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
                GetResolveLoginFlowStateUri(),
                GetConfirmLoginLegalStateUri(),
                GetFinalizeLoginSessionUri()),
            new WindowsCredentialStore(
                "Zenkaiverse.ZiapStudio.FirebaseAuthentication.v1"));
        var gitAccessBroker = new HttpGitAccessBroker(
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
            GetConfiguredUri(
                "ZIAP_GIT_ACCESS_URL",
                "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/ziapStudioGitAccess"),
            authenticationService);
        var updateHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        var buildClient = new HttpStudioBuildClient(updateHttp,
            GetConfiguredUri("ZIAP_STUDIO_BUILD_CATALOG_URL", "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/getZiapStudioBuildCatalog"),
            GetConfiguredUri("ZIAP_STUDIO_BUILD_DOWNLOAD_URL", "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/createZiapStudioBuildDownload"), authenticationService);
        var downloadHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromHours(2) };
        var assembly = typeof(App).Assembly;
        var studioVersion = (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString(3) ?? "0.0.0").Split('+')[0];
        var buildMetadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "StudioBuild")?.Value;
        var updates = new StudioUpdatesViewModel(
            new StudioUpdateSettingsStore(Path.Combine(settingsDirectory, "updates.json"), Path.Combine(settingsDirectory, "downloads")),
            buildClient, new StudioBuildDownloader(downloadHttp, buildClient), () => authenticationService.IsAuthenticated,
            studioVersion, int.TryParse(buildMetadata, out var studioBuild) ? studioBuild : 1,
            "win-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(), Environment.OSVersion.Version.Build);
        var gitPanelFactory = new GitPanelFactory(
            new LibGit2GitRepositoryService(),
            new LibGit2GitSyncService(gitAccessBroker),
            gitAccessBroker,
            new SystemRpgMakerProcessProvider(),
            () => authenticationService.CurrentAccount,
            GetGitDefaultRepository());
        var remoteClient = new HttpRemoteLocalizationClient(
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
            GetRemoteLocalizationManifestUri(),
            GetRemoteLocalizationFileUri(),
            authenticationService,
            GetDevelopmentRemoteApiToken());
        var remoteLocalizationService = new RemoteLocalizationService(
            fileSystem,
            remoteClient);
        var localizationMirrorWriter = new PublishedLocalizationFileWriter(
            fileSystem,
            atomicJsonWriter);
        var publishedLocalizationSyncService = new PublishedLocalizationSyncService(
            fileSystem,
            remoteClient,
            new LocalizationJsonDiffService(),
            localizationMirrorWriter);
        var storyLocalizationAuthoringClient = new HttpRemoteLocalizationAuthoringClient(
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
            GetLocalizationAuthoringUri("ZIAP_LOCALIZATION_AUTHORING_GET_URL", "getLocalizationAuthoringFile"),
            GetLocalizationAuthoringUri("ZIAP_LOCALIZATION_AUTHORING_CLAIM_URL", "claimLocalizationLock"),
            GetLocalizationAuthoringUri("ZIAP_LOCALIZATION_AUTHORING_RENEW_URL", "renewLocalizationLock"),
            GetLocalizationAuthoringUri("ZIAP_LOCALIZATION_AUTHORING_RELEASE_URL", "releaseLocalizationLock"),
            GetLocalizationAuthoringUri("ZIAP_LOCALIZATION_AUTHORING_PATCH_URL", "patchLocalizationStaging"),
            GetLocalizationAuthoringUri("ZIAP_LOCALIZATION_AUTHORING_APPEND_URL", "appendLocalizationStagingEntry"),
            authenticationService);
        var storyLocalizationAuthoringService = new StoryLocalizationAuthoringService(
            storyLocalizationAuthoringClient,
            snapshotService,
            externalModificationDetector,
            localizationMirrorWriter,
            localizationService);
        var storyCompositionService = new StoryCompositionService(
            storyLocalizationAuthoringClient,
            snapshotService,
            localizationMirrorWriter,
            localizationService,
            new StoryCompositionPlanner(snapshotService),
            new StoryCommandListWriter(fileSystem, atomicJsonWriter, projectWriteCoordinator),
            new StoryCompositionRecoveryStore(
                fileSystem,
                Path.Combine(settingsDirectory, "story-composition-recovery.json")));
        var preflightScanner = new PreflightScanner(
        [
            new WeaponPreflightProvider(
                fileSystem,
                new WeaponNotetagCatalogProvider(fileSystem)),
            new FusionAudioPreflightProvider(fusionAudioCatalogService, pluginRegistry),
            new FusionBossPreflightProvider(
                fusionBossWorkspaceService,
                fusionBossIntegrationProvider),
            new FusionWorldPreflightProvider(
                fusionWorldWorkspaceService,
                fusionWorldIntegrationProvider),
            new ZiapStudio.Services.Fusion.Prismatic.PrismaticConverterPreflightProvider(fileSystem, prismaticService),
            new ZiapStudio.Services.Fusion.Drops.DropTablesPreflightProvider(fileSystem, dropTablesService),
        ]);
        var preflightSuppressionStore = new PreflightSuppressionStore(
            fileSystem,
            atomicJsonWriter);

        StudioDiagnostics.Record("App.MainWindow.Construct");
        _window = new MainWindow(
            new ProjectService(fileSystem),
            new ProjectInitializationService(fileSystem, projectIdGenerator, projectWriteCoordinator),
            projectIdGenerator,
            new ProjectProviderService(fileSystem, projectIntegrationService),
            new DocumentService(documentResolver),
            assetPreviewService,
            new DocumentEditSessionFactory(),
            documentSaveService,
            fusionBossAuthoringService,
            new RecentProjectService(fileSystem, settingsPath),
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
            new AudioPreviewService(),
            layoutSettingsService,
            layoutSettings,
            projectWriteCoordinator,
            projectChangeMonitor,
            fusionSkillWorkspaceService,
            bossBarPresets,
            combatStore,
            gitPanelFactory,
            updates,
            updateStartup);
        StudioDiagnostics.Record("App.MainWindow.Created");
        _window.Activate();
        StudioDiagnostics.Record("App.MainWindow.Activated");
    }

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int UpdateMessageBox(nint window, string text, string caption, uint type);
    private static void NativeUpdateMessage(string message) => UpdateMessageBox(0, message, "ZIAP Studio", 0x40);

    private static string GetGitDefaultRepository()
    {
        var configured = Environment.GetEnvironmentVariable("ZIAP_GIT_DEFAULT_REPOSITORY");
        return string.IsNullOrWhiteSpace(configured)
            ? "DennisAlfonso/fusion-hexella-dive"
            : configured.Trim();
    }

    private static Uri GetConsoleBaseUri()
    {
        var configuredBaseUrl = Environment.GetEnvironmentVariable("ZIAP_CONSOLE_BASE_URL");
        if (string.IsNullOrWhiteSpace(configuredBaseUrl))
        {
            configuredBaseUrl = "https://ziap.zenkaiverse.net";
        }

        return new Uri(configuredBaseUrl, UriKind.Absolute);
    }

    private static Uri GetRemoteLocalizationManifestUri()
    {
        var configuredUrl = Environment.GetEnvironmentVariable(
            "ZIAP_REMOTE_LOCALIZATION_MANIFEST_URL");
        if (string.IsNullOrWhiteSpace(configuredUrl))
        {
            configuredUrl =
                "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/" +
                "getLocalizationPublishedManifest";
        }

        return new Uri(configuredUrl, UriKind.Absolute);
    }

    private static Uri GetRemoteLocalizationFileUri() => GetConfiguredUri(
        "ZIAP_REMOTE_LOCALIZATION_FILE_URL",
        "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/" +
        "getLocalizationPublishedFile");

    private static Uri GetLocalizationAuthoringUri(string variableName, string functionName) =>
        GetConfiguredUri(
            variableName,
            $"https://europe-west1-myzenkai-c58ee.cloudfunctions.net/{functionName}");

    private static Uri GetOAuthAuthorizeUri() => GetConfiguredUri(
        "ZIAP_OAUTH_AUTHORIZE_URL",
        "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/oauthAuthorize");

    private static Uri GetOAuthTokenUri() => GetConfiguredUri(
        "ZIAP_OAUTH_TOKEN_URL",
        "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/oauthToken");

    private static Uri GetOAuthFirebaseCustomTokenUri() => GetConfiguredUri(
        "ZIAP_OAUTH_FIREBASE_CUSTOM_TOKEN_URL",
        "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/oauthFirebaseCustomToken");

    private static Uri GetResolveLoginFlowStateUri() => GetConfiguredUri(
        "ZIAP_LOGIN_FLOW_RESOLVE_URL",
        "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/resolveLoginFlowState");

    private static Uri GetConfirmLoginLegalStateUri() => GetConfiguredUri(
        "ZIAP_LOGIN_FLOW_CONFIRM_LEGAL_URL",
        "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/confirmLoginLegalState");

    private static Uri GetFinalizeLoginSessionUri() => GetConfiguredUri(
        "ZIAP_LOGIN_FLOW_FINALIZE_URL",
        "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/finalizeLoginSession");

    private static string GetFirebaseWebApiKey()
    {
        var configured = Environment.GetEnvironmentVariable("ZIAP_FIREBASE_WEB_API_KEY");
        return string.IsNullOrWhiteSpace(configured)
            ? "AIzaSyAySkC0yy8I_szZ5ReTWHa_WkFlBK4Yuew"
            : configured.Trim();
    }

    private static string? GetDevelopmentRemoteApiToken()
    {
#if DEBUG
        return Environment.GetEnvironmentVariable("ZIAP_REMOTE_API_TOKEN");
#else
        return null;
#endif
    }

    private static Uri GetConfiguredUri(string variableName, string defaultValue)
    {
        var configured = Environment.GetEnvironmentVariable(variableName);
        return new Uri(
            string.IsNullOrWhiteSpace(configured) ? defaultValue : configured,
            UriKind.Absolute);
    }
}
