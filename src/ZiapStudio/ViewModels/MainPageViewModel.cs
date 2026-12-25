using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Audio;
using ZiapStudio.Core.Fusion.World;
using ZiapStudio.Core.Fusion.Story;
using ZiapStudio.Core.Localization;
using ZiapStudio.Core.Models;
using ZiapStudio.Core.Preflight;
using ZiapStudio.Platform.Windows;
using ZiapStudio.Services;
using ZiapStudio.Services.Assets;
using ZiapStudio.Services.Authentication;
using ZiapStudio.Services.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Initialization;
using ZiapStudio.Services.Fusion.Preflight;
using ZiapStudio.Services.Fusion.Audio;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.Fusion.Skills;
using ZiapStudio.Services.Fusion.Story;
using ZiapStudio.Services.Integration.Console;
using ZiapStudio.Services.Integration.Remote;
using ZiapStudio.Services.Providers;
using ZiapStudio.Services.ProjectSafety;
using ZiapStudio.Services.Diagnostics;

namespace ZiapStudio.ViewModels;

public sealed class MainPageViewModel : INotifyPropertyChanged
{
    private readonly ProjectService _projectService;
    private readonly ProjectInitializationService _projectInitializationService;
    private readonly ProjectIdGenerator _projectIdGenerator;
    private readonly ProjectProviderService _projectProviderService;
    private readonly DocumentService _documentService;
    private readonly AssetPreviewService _assetPreviewService;
    private readonly DocumentEditSessionFactory _editSessionFactory;
    private readonly DocumentSaveService _documentSaveService;
    private readonly FusionSkillWorkspaceService? _fusionSkillWorkspaceService;
    private readonly ZiapStudio.Services.Fusion.Combat.CombatDocumentStore _combatStore;
    private readonly FusionBossAuthoringService _fusionBossAuthoringService;
    private readonly FusionBossBarPresetService _bossBarPresets;
    private readonly IRecentProjectService _recentProjectService;
    private readonly WindowsFolderPickerService _folderPickerService;
    private readonly WindowsShellService _shellService;
    private readonly ConsoleIntegrationService _consoleIntegrationService;
    private readonly RemoteLocalizationService _remoteLocalizationService;
    private readonly PublishedLocalizationSyncService _publishedLocalizationSyncService;
    private readonly StoryLocalizationAuthoringService _storyLocalizationAuthoringService;
    private readonly StoryCompositionService _storyCompositionService;
    private readonly ZiapAuthenticationService _authenticationService;
    private readonly RemoteLocalizationDocumentViewModel _remoteLocalizationDocument = new();
    private readonly PreflightScanner _preflightScanner;
    private readonly PreflightSuppressionStore _preflightSuppressionStore;
    private readonly FusionAudioCatalogService _fusionAudioCatalogService;
    private readonly FusionAudioPlaybackResolver _fusionAudioPlaybackResolver;
    private readonly AudioPreviewService _audioPreviewService;
    private readonly ProjectWriteCoordinator? _projectWriteCoordinator;
    private readonly ProjectChangeMonitor? _projectChangeMonitor;
    private readonly PreflightDocumentViewModel _preflightDocument = new();
    private ZiapProject? _currentProject;
    private string? _errorMessage;
    private string _statusMessage = "Scegli una cartella per iniziare.";
    private bool _isBusy;
    private bool _isInitialized;
    private readonly ZiapStudio.Services.Maps.MapContextCoordinator _mapContexts = new();
    private System.Text.Json.Nodes.JsonObject? _pendingMapContext;
    private DocumentTabViewModel? _selectedDocument;
    private bool _isRemoteLocalizationChecking;
    private string _remoteLocalizationMessage = "Apri un progetto ZIAP per verificare la localizzazione.";
    private int _remoteLocalizationRequestVersion;
    private bool _isAuthenticationBusy;
    private bool _isPreflightScanning;
    private PreflightScanResult _preflightResult = PreflightScanResult.Empty;
    private bool _externalProjectChangesDetected;
    private string? _dismissedProjectSafetyNotice;

    public MainPageViewModel(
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
        WindowsFolderPickerService folderPickerService,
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
        ProjectWriteCoordinator? projectWriteCoordinator = null,
        ProjectChangeMonitor? projectChangeMonitor = null,
        FusionSkillWorkspaceService? fusionSkillWorkspaceService = null,
        FusionBossBarPresetService? bossBarPresets = null,
        ZiapStudio.Services.Fusion.Combat.CombatDocumentStore? combatStore = null)
    {
        _combatStore = combatStore ?? throw new ArgumentNullException(nameof(combatStore));
        _fusionSkillWorkspaceService = fusionSkillWorkspaceService;
        _bossBarPresets = bossBarPresets ?? new FusionBossBarPresetService();
        _projectService = projectService;
        _projectInitializationService = projectInitializationService;
        _projectIdGenerator = projectIdGenerator;
        _projectProviderService = projectProviderService;
        _documentService = documentService;
        _assetPreviewService = assetPreviewService;
        _editSessionFactory = editSessionFactory;
        _documentSaveService = documentSaveService;
        _fusionBossAuthoringService = fusionBossAuthoringService;
        _recentProjectService = recentProjectService;
        _folderPickerService = folderPickerService;
        _shellService = shellService;
        _consoleIntegrationService = consoleIntegrationService;
        _remoteLocalizationService = remoteLocalizationService;
        _publishedLocalizationSyncService = publishedLocalizationSyncService;
        _storyLocalizationAuthoringService = storyLocalizationAuthoringService;
        _storyCompositionService = storyCompositionService;
        _authenticationService = authenticationService;
        _preflightScanner = preflightScanner;
        _preflightSuppressionStore = preflightSuppressionStore;
        _fusionAudioCatalogService = fusionAudioCatalogService;
        _fusionAudioPlaybackResolver = fusionAudioPlaybackResolver;
        _audioPreviewService = audioPreviewService;
        _projectWriteCoordinator = projectWriteCoordinator;
        _projectChangeMonitor = projectChangeMonitor;
        if (_projectWriteCoordinator is not null)
        {
            _projectWriteCoordinator.SafetyStateChanged += (_, _) => NotifyProjectSafetyChanged();
        }
        if (_projectChangeMonitor is not null)
        {
            _projectChangeMonitor.Changed += ProjectChangeMonitor_Changed;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ZiapProject> RecentProjects { get; } = [];

    public ObservableCollection<ProjectExplorerItemViewModel> ProjectExplorerNodes { get; } = [];

    public ObservableCollection<DocumentTabViewModel> OpenDocuments { get; } = [];

    public ObservableCollection<RemoteLocalizationFileViewModel> RemoteLocalizationFiles { get; } = [];

    public ObservableCollection<RemoteLocalizationFileViewModel> RemoteLocalizationRecentProblems { get; } = [];

    public RemoteLocalizationDocumentViewModel RemoteLocalizationDocument =>
        _remoteLocalizationDocument;

    public PreflightDocumentViewModel PreflightDocument => _preflightDocument;

    public ProjectIdGenerator ProjectIdGenerator => _projectIdGenerator;

    public ZiapProject? CurrentProject
    {
        get => _currentProject;
        private set
        {
            if (SetProperty(ref _currentProject, value))
            {
                NotifyProjectPropertiesChanged();
            }
        }
    }

    public bool HasProject => CurrentProject is not null;

    public bool HasNoProject => CurrentProject is null;

    public bool NeedsInitialization => CurrentProject is { IsZiapInitialized: false };

    public bool CanInitialize => NeedsInitialization && CanInteract;

    public string ProjectStateLabel => CurrentProject?.IsZiapInitialized == true
        ? "ZIAP PROJECT"
        : "DETECTED";

    public string ProjectName => CurrentProject?.Name ?? string.Empty;

    public string ProjectExplorerTitle => CurrentProject?.Name ?? "Project Explorer";

    public string PackageName => ValueOrDash(CurrentProject?.PackageName);

    public string ProjectVersion => ValueOrDash(CurrentProject?.Version);

    public string ProjectType => CurrentProject?.ProjectTypeDisplayName ?? "—";

    public string Publisher => ValueOrDash(CurrentProject?.Publisher);

    public string ProjectPath => CurrentProject?.Path ?? string.Empty;

    public bool HasRemoteLocalizationCard => CurrentProject?.IsZiapInitialized == true;

    public bool HasPreflightCard => CurrentProject?.IsZiapInitialized == true;

    public bool HasRemoteLocalizationFiles => RemoteLocalizationFiles.Count > 0;

    public bool IsAuthenticated => _authenticationService.IsAuthenticated;

    public bool IsNotAuthenticated => !IsAuthenticated;

    public string AccountDisplayName =>
        _authenticationService.CurrentAccount?.DisplayName ?? "Non connesso";

    public string AccountDetail =>
        _authenticationService.CurrentAccount?.Detail ?? "myZenkai Account";

    public bool IsAuthenticationBusy
    {
        get => _isAuthenticationBusy;
        private set
        {
            if (SetProperty(ref _isAuthenticationBusy, value))
            {
                OnPropertyChanged(nameof(CanSignIn));
                OnPropertyChanged(nameof(CanSignOut));
            }
        }
    }

    public bool CanCloneFromGit => IsAuthenticated && CanInteract;

    public bool CanSignIn => IsNotAuthenticated && !IsAuthenticationBusy;

    public bool CanSignOut => IsAuthenticated && !IsAuthenticationBusy;

    public bool IsRemoteLocalizationChecking
    {
        get => _isRemoteLocalizationChecking;
        private set
        {
            if (SetProperty(ref _isRemoteLocalizationChecking, value))
            {
                OnPropertyChanged(nameof(CanRefreshRemoteLocalization));
            }
        }
    }

    public bool CanRefreshRemoteLocalization =>
        CurrentProject?.IsZiapInitialized == true && !IsRemoteLocalizationChecking;

    public bool IsPreflightScanning
    {
        get => _isPreflightScanning;
        private set
        {
            if (SetProperty(ref _isPreflightScanning, value))
            {
                OnPropertyChanged(nameof(CanAnalyzePreflight));
            }
        }
    }

    public bool CanAnalyzePreflight =>
        CurrentProject?.IsZiapInitialized == true && !IsPreflightScanning;

    public string RemoteLocalizationMessage
    {
        get => _remoteLocalizationMessage;
        private set => SetProperty(ref _remoteLocalizationMessage, value);
    }

    public DocumentTabViewModel? SelectedDocument
    {
        get => _selectedDocument;
        set
        {
            if (!ReferenceEquals(_selectedDocument, value)) TransferMapContext(_selectedDocument, value);
            if (SetProperty(ref _selectedDocument, value))
            {
                OnPropertyChanged(nameof(IsProjectOverviewSelected));
                OnPropertyChanged(nameof(IsRemoteLocalizationDocumentSelected));
                OnPropertyChanged(nameof(IsPreflightDocumentSelected));
                OnPropertyChanged(nameof(IsGitDocumentSelected));
                OnPropertyChanged(nameof(IsDocumentToolbarVisible));
                OnPropertyChanged(nameof(ActiveGitDocument));
                OnPropertyChanged(nameof(IsFusionAudioDocumentSelected));
                OnPropertyChanged(nameof(IsFusionPuzzleDocumentSelected));
                OnPropertyChanged(nameof(IsFusionBossDocumentSelected));
                OnPropertyChanged(nameof(IsFusionWorldDocumentSelected));
                OnPropertyChanged(nameof(IsLightingDocumentSelected));
                OnPropertyChanged(nameof(IsCollisionDocumentSelected));
                OnPropertyChanged(nameof(IsMapDrawingDocumentSelected));
                OnPropertyChanged(nameof(IsMapLinksDocumentSelected));
                OnPropertyChanged(nameof(IsTraversalDocumentSelected));
                OnPropertyChanged(nameof(ActiveTraversalDocument));
                OnPropertyChanged(nameof(ActiveMapLinksDocument));
                OnPropertyChanged(nameof(IsTilesetDocumentSelected));
                OnPropertyChanged(nameof(ActiveTilesetDocument));
                OnPropertyChanged(nameof(ActiveMapDrawingDocument));
                OnPropertyChanged(nameof(ActiveCollisionDocument));
                OnPropertyChanged(nameof(IsPrismaticDocumentSelected));
                OnPropertyChanged(nameof(IsAppearanceDocumentSelected));
                OnPropertyChanged(nameof(ActiveAppearanceDocument));
                OnPropertyChanged(nameof(IsClassDocumentSelected));
                OnPropertyChanged(nameof(ActiveClassDocument));
                OnPropertyChanged(nameof(IsDropTablesDocumentSelected));
                OnPropertyChanged(nameof(ActiveDropTablesDocument));
                OnPropertyChanged(nameof(ActivePrismaticDocument));
                OnPropertyChanged(nameof(ActiveLightingDocument));
                OnPropertyChanged(nameof(IsFusionStoryDocumentSelected));
                OnPropertyChanged(nameof(IsFusionSkillDocumentSelected));
                OnPropertyChanged(nameof(IsFusionEnemyDocumentSelected));
                OnPropertyChanged(nameof(ActiveFusionEnemyDocument));
                OnPropertyChanged(nameof(IsDatabaseDocumentSelected));
                OnPropertyChanged(nameof(IsEditingDocumentSelected));
                OnPropertyChanged(nameof(ActiveDatabaseDocument));
                OnPropertyChanged(nameof(ActiveFusionAudioDocument));
                OnPropertyChanged(nameof(ActiveFusionPuzzleDocument));
                OnPropertyChanged(nameof(ActiveFusionBossDocument));
                OnPropertyChanged(nameof(ActiveFusionWorldDocument));
                OnPropertyChanged(nameof(ActiveFusionStoryDocument));
                OnPropertyChanged(nameof(ActiveFusionSkillDocument));
                NotifyEditingPropertiesChanged();
            }
        }
    }

    private static MapContextEndpoint? MapEndpoint(DocumentTabViewModel? tab) =>
        tab?.MapDrawing?.MapContext ?? tab?.Traversal?.MapContext ?? tab?.Lighting?.MapContext ?? tab?.Collisions?.MapContext ?? tab?.FusionStory?.MapContext;

    private void ConfigureMapContext(DocumentTabViewModel tab)
    {
        if (MapEndpoint(tab) is not { } endpoint || CurrentProject is not { } project) return;
        var root = project.Path;
        endpoint.AvailableTools = ZiapStudio.Services.Maps.MapContextCoordinator.Resources.Where(p => FindExplorerItem(ProjectExplorerNodes, new Uri(p.Value)) is not null).Select(p => p.Key).ToArray();
        endpoint.GetMapContext = id => _mapContexts.ForMap(root, id);
        endpoint.CanAccept = id => File.Exists(Path.Combine(root, $"data/Map{id:000}.json")) && (
            tab.MapDrawing?.Document.Maps.Any(m => m.Id == id && m.Exists) == true ||
            tab.Traversal?.Document.Maps.Any(m => m.Id == id) == true ||
            tab.Lighting?.Document.Maps.Any(m => m.Id == id) == true ||
            tab.Collisions?.Document.Maps.Any(m => m.Id == id && m.Exists) == true ||
            tab.FusionStory?.Document.Workspace.Maps.Any(m => m.Id == id) == true);
        endpoint.Navigate = (tool, context) => SwitchMapToolAsync(root, tool, context);
    }
    private void TransferMapContext(DocumentTabViewModel? previous, DocumentTabViewModel? next)
    {
        if (CurrentProject is not { } project) return;
        if (_pendingMapContext is null && MapEndpoint(previous)?.Current is { } source) _mapContexts.Publish(project.Path, source);
        var context = _pendingMapContext ?? _mapContexts.Latest(project.Path);
        if (context is null || MapEndpoint(next) is not { } target) return;
        if (target.CanAccept?.Invoke(context["mapId"]!.GetValue<int>()) == false)
        { ErrorMessage = "La mappa condivisa non è disponibile in questo strumento."; return; }
        target.Receive(context);
    }
    private async Task SwitchMapToolAsync(string root, string tool, System.Text.Json.Nodes.JsonObject context)
    {
        if (CurrentProject?.Path != root) throw new InvalidOperationException("Il progetto è cambiato.");
        if (!ZiapStudio.Services.Maps.MapContextCoordinator.Resources.TryGetValue(tool, out var resource)) throw new InvalidOperationException("Strumento non disponibile.");
        var item = FindExplorerItem(ProjectExplorerNodes, new Uri(resource)) ?? throw new InvalidOperationException("Questo strumento non è disponibile nel progetto.");
        var transfer = _mapContexts.Publish(root, context);
        _pendingMapContext = transfer;
        try
        {
            await OpenDocumentAsync(item);
            var target = MapEndpoint(SelectedDocument);
            if (target?.Tool != tool) throw new InvalidOperationException("Lo strumento non è stato aperto.");
            if (target.CanAccept?.Invoke(transfer["mapId"]!.GetValue<int>()) == false) throw new InvalidOperationException("La mappa non è disponibile nello strumento di destinazione.");
            if (!System.Text.Json.Nodes.JsonNode.DeepEquals(target.Incoming, transfer)) target.Receive(transfer);
            if (SelectedDocument?.MapDrawing is { IsDetached: true } drawing) ZiapStudio.Views.MapDrawingWindowCoordinator.Show(drawing);
            if (SelectedDocument?.Lighting is { IsDetached: true } lighting) ZiapStudio.Views.LightingWindowCoordinator.Show(lighting);
        }
        finally { _pendingMapContext = null; }
    }

    public bool IsProjectOverviewSelected => SelectedDocument?.IsProjectOverview == true;

    public bool IsRemoteLocalizationDocumentSelected =>
        SelectedDocument?.IsRemoteLocalization == true;

    public bool IsPreflightDocumentSelected => SelectedDocument?.IsPreflight == true;

    public bool IsGitDocumentSelected => SelectedDocument?.IsGit == true;

    /// <summary>La scheda Git ha i propri comandi: la barra Salva/Annulla resterebbe vuota.</summary>
    public bool IsDocumentToolbarVisible => !IsGitDocumentSelected;

    public ZiapStudio.Services.Git.GitPanelModel? ActiveGitDocument => SelectedDocument?.Git;

    public bool IsFusionAudioDocumentSelected => SelectedDocument?.IsFusionAudio == true;

    public bool IsFusionPuzzleDocumentSelected => SelectedDocument?.IsFusionPuzzle == true;

    public bool IsFusionBossDocumentSelected => SelectedDocument?.IsFusionBoss == true;

    public bool IsFusionWorldDocumentSelected => SelectedDocument?.IsFusionWorld == true;

    public bool IsLightingDocumentSelected => SelectedDocument?.IsLighting == true;
    public bool IsCollisionDocumentSelected => SelectedDocument?.IsCollisions == true;
    public bool IsTraversalDocumentSelected => SelectedDocument?.IsTraversal == true;
    public TraversalDocumentViewModel? ActiveTraversalDocument => SelectedDocument?.Traversal;
    public bool IsMapLinksDocumentSelected => SelectedDocument?.IsMapLinks == true;
    public MapLinksDocumentViewModel? ActiveMapLinksDocument => SelectedDocument?.MapLinks;
    public bool IsMapDrawingDocumentSelected=>SelectedDocument?.IsMapDrawing==true;
    public bool IsTilesetDocumentSelected=>SelectedDocument?.IsTilesets==true;
    public TilesetDocumentViewModel? ActiveTilesetDocument=>SelectedDocument?.Tilesets;
    public MapDrawingDocumentViewModel? ActiveMapDrawingDocument=>SelectedDocument?.MapDrawing;
    public CollisionDocumentViewModel? ActiveCollisionDocument => SelectedDocument?.Collisions;
    public bool IsPrismaticDocumentSelected => SelectedDocument?.IsPrismatic == true;
    public bool IsAppearanceDocumentSelected => SelectedDocument?.IsAppearance == true;
    public CharacterAppearanceViewModel? ActiveAppearanceDocument => SelectedDocument?.Appearance;

    public bool IsClassDocumentSelected => SelectedDocument?.IsClasses == true;
    public ClassWorkspaceViewModel? ActiveClassDocument => SelectedDocument?.Classes;
    public bool IsDropTablesDocumentSelected => SelectedDocument?.IsDropTables == true;
    public DropTablesViewModel? ActiveDropTablesDocument => SelectedDocument?.DropTables;
    public PrismaticConverterViewModel? ActivePrismaticDocument => SelectedDocument?.Prismatic;
    public LightingDocumentViewModel? ActiveLightingDocument => SelectedDocument?.Lighting;

    public bool IsFusionStoryDocumentSelected => SelectedDocument?.IsFusionStory == true;

    public bool IsFusionSkillDocumentSelected => SelectedDocument?.IsFusionSkill == true;

    public bool IsFusionEnemyDocumentSelected => SelectedDocument?.IsFusionEnemy == true;

    public FusionEnemyDocumentViewModel? ActiveFusionEnemyDocument => SelectedDocument?.FusionEnemy;

    public bool IsDatabaseDocumentSelected => ActiveDatabaseDocument is not null;

    public bool IsEditingDocumentSelected =>
        IsDatabaseDocumentSelected ||
        IsFusionAudioDocumentSelected ||
        IsFusionPuzzleDocumentSelected ||
        IsFusionBossDocumentSelected ||
        IsFusionWorldDocumentSelected || IsTraversalDocumentSelected || IsMapLinksDocumentSelected || IsLightingDocumentSelected || IsCollisionDocumentSelected || IsMapDrawingDocumentSelected || IsTilesetDocumentSelected || IsPrismaticDocumentSelected || IsDropTablesDocumentSelected || IsAppearanceDocumentSelected || IsClassDocumentSelected ||
        IsFusionStoryDocumentSelected ||
        IsFusionSkillDocumentSelected ||
        IsFusionEnemyDocumentSelected;

    public RpgMakerDatabaseDocumentViewModel? ActiveDatabaseDocument => SelectedDocument?.Database;

    public FusionAudioDocumentViewModel? ActiveFusionAudioDocument =>
        SelectedDocument?.FusionAudio;

    public FusionPuzzleDocumentViewModel? ActiveFusionPuzzleDocument =>
        SelectedDocument?.FusionPuzzle;

    public FusionBossDocumentViewModel? ActiveFusionBossDocument =>
        SelectedDocument?.FusionBoss;

    public FusionWorldDocumentViewModel? ActiveFusionWorldDocument =>
        SelectedDocument?.FusionWorld;

    public FusionStoryDocumentViewModel? ActiveFusionStoryDocument =>
        SelectedDocument?.FusionStory;

    public FusionSkillDocumentViewModel? ActiveFusionSkillDocument =>
        SelectedDocument?.FusionSkill;

    public bool CanSaveDocument => CanInteract && SelectedDocument?.IsDirty == true &&
        !((SelectedDocument.EditSession is not null || SelectedDocument.Classes is not null || SelectedDocument.Lighting is not null || SelectedDocument.FusionEnemy is not null || SelectedDocument.Prismatic is not null || SelectedDocument.DropTables is not null || SelectedDocument.Appearance is not null) &&
          _projectWriteCoordinator?.SafetyState is ProjectSafetyState.ProtectedCoexistence or ProjectSafetyState.RevalidationRequired);

    /// <summary>Le quote che Disegno porta con gli stampi: passano dalla scheda Quote se è aperta, altrimenti dal file.</summary>
    private void ConnectQuotes(MapDrawingDocumentViewModel drawing, string projectPath)
    {
        var files = new FileSystemService();
        var service = new ZiapStudio.Services.Traversal.TraversalWorkspaceService(files, new AtomicJsonFileWriter(files, _projectWriteCoordinator));
        TraversalDocumentViewModel? Open() => OpenDocuments.Select(d => d.Traversal).FirstOrDefault(t => t?.Document.ProjectPath == projectPath);
        drawing.ReadQuotes = async id => Open() is { } tab ? tab.CurrentEntry(id) : await service.EntryAsync(projectPath, id);
        drawing.ChangeQuotes = async (id, change) => { if (Open() is { } tab) await tab.ChangeFromDrawingAsync(id, change); else await service.ChangeAsync(projectPath, id, change); };
    }

    public bool CanSaveAll => CanInteract && OpenDocuments.Any(document => document.IsDirty) &&
        !OpenDocuments.Any(document => (document.EditSession?.IsDirty == true || document.Classes?.IsDirty == true || document.Lighting?.IsDirty == true || document.FusionEnemy?.IsDirty == true || document.Prismatic?.IsDirty == true || document.DropTables?.IsDirty == true || document.Appearance?.IsDirty == true) &&
            _projectWriteCoordinator?.SafetyState is ProjectSafetyState.ProtectedCoexistence or ProjectSafetyState.RevalidationRequired);

    public string ProjectSafetyLabel => _projectWriteCoordinator?.SafetyState switch
    {
        ProjectSafetyState.ProtectedCoexistence => "RPG Maker MZ detected · Protected coexistence mode",
        ProjectSafetyState.RevalidationRequired => "External changes detected · Revalidation required",
        _ when _externalProjectChangesDetected => "External changes detected · Reload or discard local changes before saving",
        _ => "Project safe",
    };

    public string ProjectSafetyDescription => _projectWriteCoordinator?.SafetyState switch
    {
        ProjectSafetyState.ProtectedCoexistence =>
            "Le sorgenti gestite da RPG Maker sono in sola lettura. Analisi e strumenti non distruttivi restano disponibili.",
        ProjectSafetyState.RevalidationRequired =>
            "RPG Maker è stato chiuso: Studio sta rivalidando le snapshot prima di consentire scritture RPG Maker.",
        _ when _externalProjectChangesDetected =>
            "Una sorgente del progetto è stata aggiornata esternamente. Studio non sovrascriverà le modifiche locali.",
        _ => "Le mutazioni del progetto usano snapshot SHA-256 e commit atomici.",
    };

    /// <summary>
    /// A healthy project does not need a permanent banner. Attention states are
    /// dismissible without weakening the coordinator's service-layer guard.
    /// </summary>
    public bool HasProjectSafetyNotification
    {
        get
        {
            var notice = GetProjectSafetyNoticeKey();
            return notice is not null && !string.Equals(
                notice,
                _dismissedProjectSafetyNotice,
                StringComparison.Ordinal);
        }
    }

    public void DismissProjectSafetyNotification()
    {
        _dismissedProjectSafetyNotice = GetProjectSafetyNoticeKey();
        OnPropertyChanged(nameof(HasProjectSafetyNotification));
    }

    public bool CanUndo => CanInteract && SelectedDocument?.CanUndo == true;

    public bool CanRedo => CanInteract && SelectedDocument?.CanRedo == true;

    public IReadOnlyList<DocumentTabViewModel> DirtyDocuments =>
        OpenDocuments.Where(document => document.IsDirty).ToArray();

    /// <summary>
    /// Sessioni condivise dello store con modifiche non salvate che nessuna scheda aperta possiede (una vista chiusa
    /// non perde la modifica, quindi la chiusura del progetto o dell'app deve poterla chiedere o scartare).
    /// </summary>
    public IReadOnlyList<DocumentEditSession> OrphanCombatChanges =>
        _combatStore.Sessions.Where(session => session.IsDirty &&
            !OpenDocuments.Any(document => ReferenceEquals(document.EditSession, session) || document.Classes?.IsDirty == true)).ToArray();

    public async Task<bool> SaveOrphanCombatChangesAsync()
    {
        foreach (var session in OrphanCombatChanges)
        {
            if (!session.IsDirty) continue;
            var result = await _combatStore.SaveAsync(session);
            if (!result.IsSuccess && result.Status != Services.Fusion.Combat.CombatSaveStatus.NoChanges)
            {
                StatusMessage = result.Message;
                return false;
            }
        }
        return OrphanCombatChanges.Count == 0;
    }

    public void DiscardOrphanCombatChanges()
    {
        foreach (var session in OrphanCombatChanges) while (session.IsDirty && session.Undo()) { }
    }

    public bool HasShutdownBlockingOperations => IsBusy || IsAuthenticationBusy || IsRemoteLocalizationChecking || IsPreflightScanning ||
        OpenDocuments.Any(document => document.Git?.IsBusy == true || document.FusionStory?.IsAuthoringBusy == true || document.FusionStory?.Composer.IsBusy == true);

    public void CommitPendingDocumentEdits()
    {
        foreach (var document in OpenDocuments.ToArray())
        {
            document.FusionBoss?.CommitPendingEdits();
            document.FusionEnemy?.CommitPendingEdits();
        }
    }

    public void ReturnExternalEditors()
    {
        foreach (var document in OpenDocuments)
        {
            document.MapDrawing?.ReturnExternalSurfaces();
            document.Lighting?.ReturnExternalSurfaces();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanInteract));
                OnPropertyChanged(nameof(CanCloneFromGit));
                OnPropertyChanged(nameof(CanInitialize));
                NotifyEditingPropertiesChanged();
            }
        }
    }

    public bool CanInteract => !IsBusy;

    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;

        try
        {
            await _authenticationService.InitializeAsync();
        }
        catch (AuthenticationException exception)
        {
            ErrorMessage = exception.Message;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ErrorMessage = "Impossibile leggere la sessione protetta da Windows Credential Manager.";
        }
        finally
        {
            NotifyAuthenticationPropertiesChanged();
        }

        try
        {
            ReplaceRecentProjects(await _recentProjectService.GetRecentProjectsAsync());
        }
        catch (SettingsException exception)
        {
            ErrorMessage = exception.Message;
        }
    }

    public async Task SignInAsync()
    {
        if (!CanSignIn)
        {
            return;
        }

        ClearError();
        IsAuthenticationBusy = true;
        try
        {
            await _authenticationService.SignInAsync();
            StatusMessage = $"Connesso a myZenkai come {AccountDisplayName}.";
        }
        catch (AuthenticationException exception)
        {
            ErrorMessage = exception.Message;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ErrorMessage = "Windows Credential Manager non ha potuto salvare la sessione myZenkai.";
        }
        finally
        {
            IsAuthenticationBusy = false;
            NotifyAuthenticationPropertiesChanged();
        }

        if (IsAuthenticated && CurrentProject?.IsZiapInitialized == true)
        {
            await RefreshRemoteLocalizationAsync();
        }
    }

    public async Task SignOutAsync()
    {
        if (!CanSignOut)
        {
            return;
        }

        ClearError();
        IsAuthenticationBusy = true;
        try
        {
            await ReleaseStoryAuthoringLocksAsync();
            await _authenticationService.SignOutAsync();
            StatusMessage = "Sessione myZenkai disconnessa da ZIAP Studio.";
            ResetRemoteLocalizationStatus(CurrentProject?.IsZiapInitialized == true
                ? "Accedi con myZenkai per verificare le versioni pubblicate."
                : "Apri un progetto ZIAP per verificare la localizzazione.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ErrorMessage = "Windows Credential Manager non ha potuto rimuovere la sessione myZenkai.";
        }
        finally
        {
            IsAuthenticationBusy = false;
            NotifyAuthenticationPropertiesChanged();
        }
    }

    public async Task OpenProjectAsync()
    {
        ClearError();

        try
        {
            var path = await _folderPickerService.PickProjectFolderAsync();
            if (path is not null)
            {
                await LoadProjectAsync(path);
            }
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Impossibile mostrare il selettore di cartelle: {exception.Message}";
        }
    }

    public Task<string?> PickFolderAsync(string commitButtonText) =>
        _folderPickerService.PickProjectFolderAsync(commitButtonText);

    public Task OpenProjectAtPathAsync(string path)
    {
        ClearError();
        return LoadProjectAsync(path);
    }

    public Task OpenRecentProjectAsync(ZiapProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        ClearError();
        return LoadProjectAsync(project.Path);
    }

    public ProjectInitializationOptions CreateInitializationDefaults()
    {
        var project = CurrentProject
            ?? throw new InvalidOperationException("Nessun progetto selezionato.");

        return new ProjectInitializationOptions
        {
            Name = project.Name,
            Id = _projectIdGenerator.Generate(project.Name),
            Type = project.ProjectType,
            Version = project.Version,
            Publisher = project.Publisher ?? "Zenkaiverse",
        };
    }

    public async Task InitializeProjectAsync(ProjectInitializationOptions options)
    {
        if (CurrentProject is null || CurrentProject.IsZiapInitialized)
        {
            return;
        }

        ClearError();
        IsBusy = true;
        var projectPath = CurrentProject.Path;
        var initialized = false;

        try
        {
            await _projectInitializationService.InitializeAsync(projectPath, options);
            var initializedProject = await _projectService.LoadAsync(projectPath);
            CurrentProject = initializedProject;
            RegisterProjectSafety(initializedProject);
            await OpenCombatStoreAsync(initializedProject);
            ResetDocumentWorkspace(initializedProject);
            await RefreshProjectExplorerAsync(initializedProject);
            StatusMessage = $"{initializedProject.ProjectTypeDisplayName} • {initializedProject.Path}";
            initialized = true;

            try
            {
                ReplaceRecentProjects(await _recentProjectService.AddAsync(initializedProject));
            }
            catch (SettingsException exception)
            {
                ErrorMessage = exception.Message;
            }
        }
        catch (Exception exception) when (exception is ProjectInitializationException or ProjectLoadException)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }

        if (initialized)
        {
            await RefreshRemoteLocalizationAsync();
        }
    }

    public void OpenCurrentProjectFolder()
    {
        if (CurrentProject is null)
        {
            return;
        }

        ClearError();

        try
        {
            _shellService.OpenFolder(CurrentProject.Path);
        }
        catch (Exception exception) when (exception is DirectoryNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ErrorMessage = "Impossibile aprire la cartella del progetto in Esplora file.";
        }
    }

    public void ClearError() => ErrorMessage = null;

    public void ReportUiError(string message) => ErrorMessage = message;

    public void OpenLocalizationInConsole(LocalizationReferenceOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        if (CurrentProject is null)
        {
            return;
        }

        ClearError();
        try
        {
            _consoleIntegrationService.Open(new ConsoleNavigationTarget(
                ProjectId: CurrentProject.Id,
                Area: ConsoleNavigationArea.Localization,
                Language: origin.Locale,
                File: origin.SourceFile,
                Focus: origin.Path));
            StatusMessage =
                $"Aperta ZIAP Console su {origin.SourceFile} · {origin.Path}.";
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or
                NotSupportedException or System.ComponentModel.Win32Exception)
        {
            ErrorMessage = "Impossibile aprire la risorsa in ZIAP Console.";
        }
    }

    public async Task RefreshRemoteLocalizationAsync()
    {
        var project = CurrentProject;
        if (project?.IsZiapInitialized != true)
        {
            ResetRemoteLocalizationStatus(
                "Inizializza il progetto ZIAP per verificare le versioni pubblicate.");
            return;
        }

        var requestVersion = Interlocked.Increment(ref _remoteLocalizationRequestVersion);
        IsRemoteLocalizationChecking = true;
        RemoteLocalizationMessage = "Confronto con le versioni pubblicate…";

        try
        {
            var workspaceStatus = await _remoteLocalizationService.GetStatusAsync(project);
            if (!IsCurrentRemoteRequest(project, requestVersion))
            {
                return;
            }

            RemoteLocalizationFiles.Clear();
            foreach (var file in workspaceStatus.Files)
            {
                RemoteLocalizationFiles.Add(new RemoteLocalizationFileViewModel(file));
            }

            UpdateRemoteLocalizationViews(DateTimeOffset.Now);
            OnPropertyChanged(nameof(HasRemoteLocalizationFiles));
            RemoteLocalizationMessage = BuildRemoteLocalizationSummary(workspaceStatus.Files);
        }
        catch (RemoteLocalizationException exception)
        {
            if (IsCurrentRemoteRequest(project, requestVersion))
            {
                RemoteLocalizationFiles.Clear();
                _remoteLocalizationDocument.Reset();
                RemoteLocalizationRecentProblems.Clear();
                OnPropertyChanged(nameof(HasRemoteLocalizationRecentProblems));
                OnPropertyChanged(nameof(HasRemoteLocalizationFiles));
                RemoteLocalizationMessage = exception.Message;
            }
        }
        finally
        {
            if (IsCurrentRemoteRequest(project, requestVersion))
            {
                IsRemoteLocalizationChecking = false;
            }

            NotifyAuthenticationPropertiesChanged();
        }
    }

    public async Task<PublishedLocalizationComparison?> ComparePublishedLocalizationAsync(
        RemoteLocalizationFileViewModel file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var project = CurrentProject;
        if (project?.IsZiapInitialized != true || !file.CanSynchronize)
        {
            return null;
        }

        ClearError();
        IsRemoteLocalizationChecking = true;
        try
        {
            var comparison = await _publishedLocalizationSyncService.CompareAsync(
                project,
                file.Status);
            if (CurrentProject?.Id.Equals(project.Id, StringComparison.OrdinalIgnoreCase) != true)
            {
                return null;
            }
            StatusMessage =
                $"Confrontata in memoria la versione {comparison.VersionId} di {file.DisplayName}.";
            return comparison;
        }
        catch (Exception exception) when (exception is
            RemoteLocalizationException or IOException or UnauthorizedAccessException)
        {
            ErrorMessage = exception.Message;
            return null;
        }
        finally
        {
            IsRemoteLocalizationChecking = false;
        }
    }

    public async Task<bool> SynchronizePublishedLocalizationAsync(
        RemoteLocalizationFileViewModel file,
        PublishedLocalizationComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(comparison);
        var project = CurrentProject;
        if (project?.IsZiapInitialized != true || !file.CanSynchronize)
        {
            return false;
        }

        ClearError();
        IsRemoteLocalizationChecking = true;
        try
        {
            var result = await _publishedLocalizationSyncService.SynchronizeAsync(
                project,
                file.Status,
                comparison);
            StatusMessage = result.Created
                ? $"Scaricata {file.DisplayName}, versione {result.VersionId}."
                : $"Aggiornata {file.DisplayName} alla versione {result.VersionId}.";
            return true;
        }
        catch (Exception exception) when (exception is
            RemoteLocalizationException or ExternalDocumentModificationException or
            IOException or UnauthorizedAccessException)
        {
            ErrorMessage = exception.Message;
            return false;
        }
        finally
        {
            IsRemoteLocalizationChecking = false;
        }
    }

    public void OpenRemoteLocalizationInConsole(RemoteLocalizationFileViewModel file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (CurrentProject is null)
        {
            return;
        }

        ClearError();
        try
        {
            _consoleIntegrationService.Open(new ConsoleNavigationTarget(
                ProjectId: CurrentProject.Id,
                Area: ConsoleNavigationArea.Localization,
                Language: file.Locale,
                File: file.File));
            StatusMessage = $"Aperta ZIAP Console su {file.Locale}/{file.File}.";
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or
                NotSupportedException or System.ComponentModel.Win32Exception)
        {
            ErrorMessage = "Impossibile aprire la risorsa in ZIAP Console.";
        }
    }

    public void OpenRemoteLocalizationDocument()
    {
        if (CurrentProject?.IsZiapInitialized != true)
        {
            return;
        }

        var openDocument = OpenDocuments.FirstOrDefault(document =>
            document.IsRemoteLocalization);
        if (openDocument is null)
        {
            openDocument = DocumentTabViewModel.CreateRemoteLocalization(
                CurrentProject.Id,
                _remoteLocalizationDocument);
            OpenDocuments.Add(openDocument);
        }

        SelectedDocument = openDocument;
    }

    public void OpenPreflightDocument()
    {
        if (CurrentProject?.IsZiapInitialized != true)
        {
            return;
        }

        var openDocument = OpenDocuments.FirstOrDefault(document => document.IsPreflight);
        if (openDocument is null)
        {
            openDocument = DocumentTabViewModel.CreatePreflight(
                CurrentProject.Id,
                _preflightDocument);
            OpenDocuments.Add(openDocument);
        }

        SelectedDocument = openDocument;
    }

    public void OpenGitDocument(Func<string, ZiapStudio.Services.Git.GitPanelModel> create)
    {
        if (CurrentProject is null)
        {
            return;
        }

        var openDocument = OpenDocuments.FirstOrDefault(document => document.IsGit);
        if (openDocument is null)
        {
            openDocument = DocumentTabViewModel.CreateGit(CurrentProject.Id, create(CurrentProject.Path));
            OpenDocuments.Add(openDocument);
        }

        SelectedDocument = openDocument;
    }

    /// <summary>Nodi dell'albero del progetto dalla radice al file indicato; vuoto se non è elencato.</summary>
    public IReadOnlyList<ProjectExplorerItemViewModel> FindExplorerPath(string fullPath)
    {
        static bool Find(IEnumerable<ProjectExplorerItemViewModel> items, string target,
            List<ProjectExplorerItemViewModel> chain, bool documentsOnly)
        {
            foreach (var item in items)
            {
                chain.Add(item);
                if ((!documentsOnly || item.Document is not null) && item.Path is { Length: > 0 } path &&
                    string.Equals(Path.GetFullPath(path), target, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (Find(item.Children, target, chain, documentsOnly))
                {
                    return true;
                }

                chain.RemoveAt(chain.Count - 1);
            }

            return false;
        }

        var found = new List<ProjectExplorerItemViewModel>();
        var wanted = Path.GetFullPath(fullPath);
        // Prima il nodo apribile (database, mappa); altrimenti il semplice file.
        if (!Find(ProjectExplorerNodes, wanted, found, documentsOnly: true))
        {
            Find(ProjectExplorerNodes, wanted, found, documentsOnly: false);
        }

        return found;
    }

    public void AddFusionAudioEvent()
    {
        ActiveFusionAudioDocument?.AddEvent();
        NotifyEditingPropertiesChanged();
    }

    public void RemoveFusionAudioEvent()
    {
        if (ActiveFusionAudioDocument?.RemoveSelectedEvent() == true)
        {
            NotifyEditingPropertiesChanged();
        }
    }

    public void AddFusionAudioVariant()
    {
        ActiveFusionAudioDocument?.SelectedEntry?.AddVariant();
        NotifyEditingPropertiesChanged();
    }

    public void RemoveFusionAudioVariant(FusionAudioVariantViewModel variant)
    {
        ActiveFusionAudioDocument?.SelectedEntry?.RemoveVariant(variant);
        NotifyEditingPropertiesChanged();
    }

    public async Task ValidateFusionAudioAsync()
    {
        if (CurrentProject is not { } project || ActiveFusionAudioDocument is not { } document)
        {
            return;
        }

        try
        {
            if (document.IdentityError is { } identityError)
            {
                ErrorMessage = identityError;
                return;
            }
            var analysis = await _fusionAudioCatalogService.AnalyzeAsync(
                project,
                document.BuildCatalog());
            document.UpdateAnalysis(analysis.Assets, analysis.Diagnostics);
            StatusMessage = document.HasErrors
                ? "Fusion Audio contiene errori da correggere."
                : "Catalogo Fusion Audio valido.";
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ErrorMessage = $"Validazione Fusion Audio non riuscita: {exception.Message}";
        }
    }

    public async Task PlaySelectedFusionAudioAsync()
    {
        if (CurrentProject is not { } project ||
            ActiveFusionAudioDocument is not { } document ||
            document.SelectedEntry is not { } entry)
        {
            return;
        }

        ClearError();
        try
        {
            var resolution = await _fusionAudioPlaybackResolver.ResolveAsync(
                project,
                document.BuildCatalog(),
                entry.EventId,
                entry.ToModel());
            if (resolution.Status == FusionAudioPlaybackResolutionStatus.Cooldown)
            {
                StatusMessage = $"Preview evento soppressa · cooldown " +
                    $"{resolution.RemainingCooldownMs} ms";
                return;
            }
            if (resolution.Plan is not { } plan)
            {
                ErrorMessage = resolution.Message ??
                    "L'evento selezionato non può essere risolto.";
                return;
            }

            _audioPreviewService.Play(plan);
            _fusionAudioPlaybackResolver.CommitPlayback(project, plan);
            document.RecordPlayback(plan);
            StatusMessage = $"Preview evento · {plan.RelativePath} · " +
                $"{plan.Volume:P0} · pitch {plan.Pitch:0.#}";
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ErrorMessage = $"Impossibile riprodurre l'asset: {exception.Message}";
        }
    }

    public async Task PlayFusionAudioVariantAsync(FusionAudioVariantViewModel variant)
    {
        ArgumentNullException.ThrowIfNull(variant);
        if (CurrentProject is not { } project ||
            ActiveFusionAudioDocument?.SelectedEntry is not { } entry)
        {
            return;
        }

        ClearError();
        var entryModel = entry.ToModel();
        var model = entryModel with
        {
            Source = entryModel.Source with { Files = [variant.File] },
        };
        try
        {
            var asset = await _fusionAudioCatalogService.ResolvePreviewAsync(
                project,
                entry.EventId,
                model);
            if (asset is not { Exists: true, ResolvedPath: not null })
            {
                ErrorMessage = "L'asset selezionato non esiste o non può essere risolto.";
                return;
            }

            _audioPreviewService.PlayRaw(asset.ResolvedPath);
            StatusMessage = $"Preview asset grezzo · {asset.RelativePath}";
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ErrorMessage = $"Impossibile riprodurre l'asset: {exception.Message}";
        }
    }

    public void PlayFusionAudioFile(FusionAudioFileOptionViewModel option)
    {
        ArgumentNullException.ThrowIfNull(option);
        ClearError();
        try
        {
            _audioPreviewService.PlayRaw(option.ResolvedPath);
            StatusMessage = $"Preview asset grezzo · audio/se/{option.CatalogPath}";
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ErrorMessage = $"Impossibile riprodurre l'asset: {exception.Message}";
        }
    }

    public void StopFusionAudioPreview()
    {
        _audioPreviewService.Stop();
        StatusMessage = "Preview audio arrestata.";
    }

    public void OpenFusionAudioFolder()
    {
        if (CurrentProject is null) return;
        var path = Path.Combine(CurrentProject.Path, "audio", "se");
        try
        {
            _shellService.OpenFolder(path);
        }
        catch (Exception exception) when (
            exception is DirectoryNotFoundException or System.ComponentModel.Win32Exception)
        {
            ErrorMessage = $"Impossibile aprire la cartella audio: {exception.Message}";
        }
    }

    public async Task AnalyzePreflightAsync()
    {
        var project = CurrentProject;
        if (project?.IsZiapInitialized != true || IsPreflightScanning)
        {
            return;
        }

        IsPreflightScanning = true;
        try
        {
            var suppressions = await _preflightSuppressionStore.LoadAsync(project.Path);
            if (!ReferenceEquals(project, CurrentProject))
            {
                return;
            }

            _preflightResult = await _preflightScanner.ScanAsync(project, suppressions);
            if (!ReferenceEquals(project, CurrentProject))
            {
                return;
            }

            ApplyPreflightResult();
            StatusMessage = "Pre-Flight completato · " +
                $"{FormatCount(_preflightResult.ErrorCount, "errore", "errori")}, " +
                $"{FormatCount(_preflightResult.WarningCount, "avviso", "avvisi")}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            System.Text.Json.JsonException or ExternalDocumentModificationException or InvalidOperationException)
        {
            StudioDiagnostics.WriteException(exception, "Preflight.Analyze");
            ErrorMessage = $"Pre-Flight non completato: {exception.Message}";
        }
        finally
        {
            IsPreflightScanning = false;
        }
    }

    public async Task IgnorePreflightIssueAsync(
        PreflightIssueViewModel item,
        string? reason)
    {
        if (CurrentProject?.IsZiapInitialized != true || !item.CanIgnore)
        {
            return;
        }

        var projectPath = CurrentProject.Path;
        await PersistPreflightSuppressionChangeAsync(() =>
            _preflightSuppressionStore.IgnoreAsync(
            projectPath,
            new PreflightSuppression
            {
                RuleId = item.RuleId,
                Scope = item.Scope,
                RecordId = item.RecordId,
                Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                IgnoredAt = DateTimeOffset.Now,
            }));
    }

    public async Task RestorePreflightIssueAsync(PreflightIssueViewModel item)
    {
        if (CurrentProject?.IsZiapInitialized != true || !item.CanRestore)
        {
            return;
        }

        var projectPath = CurrentProject.Path;
        await PersistPreflightSuppressionChangeAsync(() =>
            _preflightSuppressionStore.RestoreAsync(projectPath, item.Identity));
    }

    public async Task RestoreAllPreflightIssuesAsync()
    {
        if (CurrentProject?.IsZiapInitialized != true)
        {
            return;
        }

        var projectPath = CurrentProject.Path;
        await PersistPreflightSuppressionChangeAsync(() =>
            _preflightSuppressionStore.RestoreAllAsync(projectPath));
    }

    public async Task CleanObsoletePreflightSuppressionsAsync()
    {
        if (CurrentProject?.IsZiapInitialized != true ||
            _preflightResult.ObsoleteSuppressions.Count == 0)
        {
            return;
        }

        var projectPath = CurrentProject.Path;
        var obsolete = _preflightResult.ObsoleteSuppressions;
        await PersistPreflightSuppressionChangeAsync(() =>
            _preflightSuppressionStore.RemoveObsoleteAsync(projectPath, obsolete));
    }

    public async Task OpenPreflightIssueAsync(PreflightIssueViewModel item)
    {
        if (item.NavigationTarget is null)
        {
            return;
        }

        await NavigateToReferenceAsync(item.NavigationTarget.AbsoluteUri);
        if (SelectedDocument?.Database?.AdvancedEditor is { } advancedEditor)
        {
            advancedEditor.IsExpanded = true;
        }
    }

    private async Task PersistPreflightSuppressionChangeAsync(Func<Task> mutation)
    {
        ClearError();
        try
        {
            await mutation();
            await AnalyzePreflightAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            System.Text.Json.JsonException or ExternalDocumentModificationException or InvalidOperationException)
        {
            ErrorMessage = $"Impossibile aggiornare le eccezioni Pre-Flight: {exception.Message}";
        }
    }

    public void OpenRemoteLocalizationAreaInConsole()
    {
        if (CurrentProject is null)
        {
            return;
        }

        ClearError();
        try
        {
            _consoleIntegrationService.Open(new ConsoleNavigationTarget(
                ProjectId: CurrentProject.Id,
                Area: ConsoleNavigationArea.Localization));
            StatusMessage = "Aperta l'area Localization di ZIAP Console.";
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or
                NotSupportedException or System.ComponentModel.Win32Exception)
        {
            ErrorMessage = "Impossibile aprire l'area Localization in ZIAP Console.";
        }
    }

    public async Task OpenTilesetEditorAsync(int tilesetId,string mode)
    {
        var explorer=FindExplorerItem(ProjectExplorerNodes,new Uri("rpgmaker://database/tilesets"));
        if(explorer is null){ErrorMessage="Il menu Tilesets non è disponibile nel progetto.";return;}
        await OpenDocumentAsync(explorer);ActiveTilesetDocument?.RequestSelection(tilesetId,mode);
    }
    public async Task OpenDocumentAsync(ProjectExplorerItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (CurrentProject is null || item.Document is null)
        {
            return;
        }

        var openDocument = OpenDocuments.FirstOrDefault(
            document => document.Descriptor.Id == item.Document.Id);
        if (openDocument is not null)
        {
            SelectedDocument = openDocument;
            return;
        }

        ClearError();
        IsBusy = true;

        try
        {
            var document = await _documentService.OpenAsync(CurrentProject, item.Document);
            DocumentTabViewModel tab;
            if (document is RpgMakerDatabaseDocument databaseDocument)
            {
                var assetPreviews = await _assetPreviewService.CreatePreviewsAsync(
                    CurrentProject,
                    databaseDocument);
                var databaseEditSession = _combatStore.Attach(databaseDocument, _editSessionFactory.Create(databaseDocument, assetPreviews));
                tab = DocumentTabViewModel.Create(databaseDocument, assetPreviews, databaseEditSession);
                tab.Database?.ApplyPreflightIssues(_preflightResult.ActiveIssues);
                if (databaseDocument.Definition.ResourceName == "items") tab.Database?.ConfigureSynthChests(await CreateDropTablesService().ReadBindingIdsAsync(CurrentProject));
            }
            else if (document is FusionAudioDocument fusionAudioDocument)
            {
                var fusionAudio = new FusionAudioDocumentViewModel(fusionAudioDocument);
                fusionAudio.UpdateAnalysis(
                    fusionAudioDocument.Assets,
                    fusionAudioDocument.Diagnostics);
                tab = DocumentTabViewModel.CreateFusionAudio(fusionAudioDocument, fusionAudio);
            }
            else if (document is FusionBossWorkspaceDocument fusionBossDocument)
            {
                var bossEditSession = fusionBossDocument is
                    { EncounterSourceRoot: not null, EncounterSourceSnapshot: not null }
                        ? new FusionBossEditSession(fusionBossDocument)
                        : null;
                tab = DocumentTabViewModel.CreateFusionBoss(
                    fusionBossDocument,
                    new FusionBossDocumentViewModel(fusionBossDocument, bossEditSession, _bossBarPresets),
                    bossEditSession);
                AttachFusionBossSaveHandler(tab);
            }
            else if (document is FusionEnemyWorkspaceDocument fusionEnemyDocument)
            {
                tab = DocumentTabViewModel.CreateFusionEnemy(
                    fusionEnemyDocument,
                    new FusionEnemyDocumentViewModel(
                        fusionEnemyDocument,
                        new FusionBossEditSession(fusionEnemyDocument.EditSources())));
                tab.FusionEnemy!.SaveHandler = () => SaveDocumentAsync(tab);
            }
            else if (document is FusionPuzzleWorkspaceDocument fusionPuzzleDocument)
            {
                tab = DocumentTabViewModel.CreateFusionPuzzle(
                    fusionPuzzleDocument,
                    new FusionPuzzleDocumentViewModel(fusionPuzzleDocument));
            }
            else if (document is DropTablesDocument dropDocument)
            {
                var model = new DropTablesViewModel(dropDocument, CreateDropTablesService()); model.InitializeSelection();
                tab = DocumentTabViewModel.CreateDropTables(dropDocument, model);
                _projectWriteCoordinator?.TrackSnapshot(dropDocument.Snapshot);
            }
            else if (document is FusionClassWorkspaceDocument classDocument)
            {
                var project = CurrentProject!;
                tab = DocumentTabViewModel.CreateClasses(classDocument, new ClassWorkspaceViewModel(classDocument,
                    async () => (FusionClassWorkspaceDocument)await _documentService.OpenAsync(project, item.Document!), _combatStore));
            }
            else if (document is CharacterAppearanceDocument appearanceDocument)
            {
                var files = new FileSystemService();
                var appearance = new CharacterAppearanceViewModel(appearanceDocument, CurrentProject!.Path,
                    new ZiapStudio.Services.Fusion.Appearance.CharacterLayerStore(files,
                        new AtomicJsonFileWriter(files, _projectWriteCoordinator), _projectWriteCoordinator));
                appearance.Written = snapshot => _projectWriteCoordinator?.TrackSnapshot(snapshot);
                await appearance.LoadAsync();
                if (appearance.Snapshot is { } appearanceSnapshot) _projectWriteCoordinator?.TrackSnapshot(appearanceSnapshot);
                tab = DocumentTabViewModel.CreateAppearance(appearanceDocument, appearance);
            }
            else if (document is PrismaticConverterDocument prismaticDocument)
            {
                var fileSystem = new ZiapStudio.Services.FileSystemService();
                var service = new ZiapStudio.Services.Fusion.Prismatic.PrismaticConverterService(fileSystem,
                    new AtomicJsonFileWriter(fileSystem, _projectWriteCoordinator));
                tab = DocumentTabViewModel.CreatePrismatic(prismaticDocument, new PrismaticConverterViewModel(prismaticDocument, service));
                _projectWriteCoordinator?.TrackSnapshot(prismaticDocument.Snapshot);
            }
            else if(document is TilesetWorkspaceDocument tilesetDocument)
            {
                var files=new FileSystemService();
                tab=DocumentTabViewModel.CreateTilesets(tilesetDocument,new TilesetDocumentViewModel(tilesetDocument,
                    new ZiapStudio.Services.Tilesets.TilesetWorkspaceService(files,new AtomicJsonFileWriter(files,_projectWriteCoordinator),_projectWriteCoordinator)));
                tab.Tilesets!.SaveHandler=()=>SaveDocumentAsync(tab);
            }
            else if (document is TraversalWorkspaceDocument traversalDocument)
            {
                var fileSystem = new FileSystemService();
                tab = DocumentTabViewModel.CreateTraversal(traversalDocument, new TraversalDocumentViewModel(traversalDocument,
                    new ZiapStudio.Services.Traversal.TraversalWorkspaceService(fileSystem, new AtomicJsonFileWriter(fileSystem, _projectWriteCoordinator))));
                tab.Traversal!.SaveHandler = () => SaveDocumentAsync(tab);
                tab.Traversal.OpenDrawing = id => OpenDocuments.Select(d => d.MapDrawing?.DrawingEntry(id)).FirstOrDefault(entry => entry is not null);
            }
            else if(document is MapLinksWorkspaceDocument linksDocument)
            {
                var model = new MapLinksDocumentViewModel(linksDocument, new ZiapStudio.Services.Maps.MapLinksService(new FileSystemService(), _projectWriteCoordinator));
                model.Navigate = NavigateToReferenceAsync;
                tab = DocumentTabViewModel.CreateMapLinks(linksDocument, model);
            }
            else if(document is MapDrawingWorkspaceDocument mapDrawingDocument)
            {
                var files=new ZiapStudio.Services.FileSystemService();
                tab=DocumentTabViewModel.CreateMapDrawing(mapDrawingDocument,new MapDrawingDocumentViewModel(mapDrawingDocument,
                    new ZiapStudio.Services.Maps.MapDrawingWorkspaceService(files,new AtomicJsonFileWriter(files,_projectWriteCoordinator),_projectWriteCoordinator)));
                tab.MapDrawing!.SaveHandler=()=>SaveDocumentAsync(tab);
                ConnectQuotes(tab.MapDrawing!, mapDrawingDocument.ProjectPath);
            }
            else if (document is CollisionWorkspaceDocument collisionDocument)
            {
                var fileSystem = new FileSystemService();
                tab = DocumentTabViewModel.CreateCollisions(collisionDocument,
                    new CollisionDocumentViewModel(collisionDocument, new ZiapStudio.Services.Collisions.CollisionWorkspaceService(
                        fileSystem, new ZiapStudio.Services.Integrations.RpgMakerPluginRegistryService(fileSystem),
                        new AtomicJsonFileWriter(fileSystem, _projectWriteCoordinator))));
                tab.Collisions!.SaveHandler = () => SaveDocumentAsync(tab);
            }
            else if (document is LightingWorkspaceDocument lightingDocument)
            {
                var fileSystem = new ZiapStudio.Services.FileSystemService();
                var service = new ZiapStudio.Services.Lighting.LightingWorkspaceService(fileSystem,
                    new ZiapStudio.Services.Integrations.RpgMakerPluginRegistryService(fileSystem),
                    new AtomicJsonFileWriter(fileSystem, _projectWriteCoordinator), _projectWriteCoordinator);
                tab = DocumentTabViewModel.CreateLighting(lightingDocument, new LightingDocumentViewModel(lightingDocument, service));
                tab.Lighting!.SaveHandler = () => SaveDocumentAsync(tab);
            }
            else if (document is FusionWorldWorkspaceDocument fusionWorldDocument)
            {
                tab = DocumentTabViewModel.CreateFusionWorld(
                    fusionWorldDocument,
                    new FusionWorldDocumentViewModel(fusionWorldDocument));
            }
            else if (document is FusionSkillWorkspaceDocument fusionSkillDocument)
            {
                // Stessa sessione delle tabelle database: salva, annulla e protezione RPG Maker condivisi.
                var skillEditSession = _combatStore.Attach(fusionSkillDocument.SkillsDatabase);
                tab = DocumentTabViewModel.CreateFusionSkill(
                    fusionSkillDocument,
                    new FusionSkillDocumentViewModel(
                        fusionSkillDocument,
                        skillEditSession,
                        CurrentProject,
                        _fusionSkillWorkspaceService),
                    skillEditSession);
            }
            else if (document is FusionStoryWorkspaceDocument fusionStoryDocument)
            {
                tab = DocumentTabViewModel.CreateFusionStory(
                    fusionStoryDocument,
                    new FusionStoryDocumentViewModel(
                        fusionStoryDocument,
                        CurrentProject,
                        _storyLocalizationAuthoringService,
                        _storyCompositionService,
                        async () =>
                        {
                            var reloaded = await _documentService.OpenAsync(CurrentProject, fusionStoryDocument.Descriptor);
                            return reloaded as FusionStoryWorkspaceDocument ?? throw new DocumentLoadException(
                                "Impossibile ricaricare Story Workspace dopo la composizione.");
                        }));
            }
            else
            {
                throw new DocumentLoadException(
                    $"Il documento '{item.Document.DisplayName}' non ha una vista disponibile.");
            }
            ConfigureMapContext(tab);
            tab.PropertyChanged += DocumentTab_PropertyChanged;
            if (tab.EditSession is { } editSession)
            {
                _projectWriteCoordinator?.TrackSnapshot(editSession.SourceSnapshot);
            }
            if (tab.FusionBossEditSession is { } openedBossEditSession)
            {
                // Ogni file della sessione viene sorvegliato, non solo quello degli scontri.
                TrackSessionSnapshots(openedBossEditSession);
            }
            if (document is FusionAudioDocument { SourceSnapshot: { } audioSnapshot })
            {
                _projectWriteCoordinator?.TrackSnapshot(audioSnapshot);
            }
            OpenDocuments.Add(tab);
            SelectedDocument = tab;
        }
        catch (DocumentLoadException exception)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ShowProjectOverview()
    {
        var overview = OpenDocuments.FirstOrDefault(document => document.IsProjectOverview);
        if (overview is not null)
        {
            SelectedDocument = overview;
        }
    }

    public bool CloseDocument(
        DocumentTabViewModel document,
        bool discardChanges = false)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!document.IsClosable || document.IsDirty && !discardChanges)
        {
            return false;
        }

        var wasSelected = ReferenceEquals(document, SelectedDocument);
        OpenDocuments.Remove(document);
        document.PropertyChanged -= DocumentTab_PropertyChanged;
        if (document.EditSession is { } closedSession) _combatStore.Release(closedSession);
        document.Dispose();
        if (wasSelected)
        {
            ShowProjectOverview();
        }

        NotifyEditingPropertiesChanged();
        return true;
    }

    public void CloseExternalSurfaces()
    {
        foreach (var document in OpenDocuments)
        {
            document.FusionBoss?.CloseExternalSurfaces();
            document.Lighting?.CloseExternalSurfaces();
            document.MapDrawing?.CloseExternalSurfaces();
        }
    }

    private async Task ReleaseStoryAuthoringLocksAsync()
    {
        foreach (var story in OpenDocuments.Select(document => document.FusionStory)
                     .OfType<FusionStoryDocumentViewModel>())
        {
            await story.ReleaseAsync();
        }
    }

    public async Task<DocumentSaveResult?> SaveSelectedDocumentAsync() =>
        SelectedDocument is null
            ? null
            : await SaveDocumentAsync(SelectedDocument);

    public async Task<DocumentSaveResult?> SaveDocumentAsync(DocumentTabViewModel document)
    {
        ArgumentNullException.ThrowIfNull(document);
        // Il testo digitato nei campi di Boss Battle va registrato prima del controllo dirty.
        document.FusionBoss?.CommitPendingEdits();
        document.FusionEnemy?.CommitPendingEdits();
        if (document.HasPendingEdits)
        {
            var invalid = new DocumentSaveResult { Status = DocumentSaveStatus.ValidationFailed,
                Message = "Completa le modifiche in attesa o correggi i campi non validi prima di salvare, oppure scegli esplicitamente di non salvare." };
            ApplySaveResult(document, invalid);
            return invalid;
        }
        if (IsBusy || !document.IsDirty)
        {
            return null;
        }

        ClearError();
        IsBusy = true;
        try
        {
            DocumentSaveResult result;
            if (document.FusionStory is { } story)
            {
                if (!story.CanSaveToStaging) result = new DocumentSaveResult { Status = DocumentSaveStatus.ValidationFailed,
                    Message = "La localizzazione Story richiede un intervento prima del salvataggio nello staging." };
                else
                {
                    await story.SaveToStagingAsync();
                    result = new DocumentSaveResult { Status = story.IsDirty ? DocumentSaveStatus.Failed : DocumentSaveStatus.Saved,
                        Message = story.IsDirty ? story.AuthoringMessage : null };
                }
            }
            else if (document.FusionAudio is { } fusionAudio && CurrentProject is { } project)
            {
                result = await SaveFusionAudioAsync(project, fusionAudio);
            }
            else if (document.DropTables is { } dropTables)
            {
                result = await dropTables.SaveAsync();
                if (result.Status == DocumentSaveStatus.Saved)
                {
                    _projectWriteCoordinator?.TrackSnapshot(dropTables.Document.Snapshot);
                    foreach (var opened in OpenDocuments) opened.Database?.ConfigureSynthChests(dropTables.BoundItemIds);
                }
            }
            else if (document.Prismatic is { } prismatic)
            {
                result = await prismatic.SaveAsync();
                if (result.Status == DocumentSaveStatus.Saved) _projectWriteCoordinator?.TrackSnapshot(prismatic.Document.Snapshot);
            }
            else if (document.Appearance is { } appearance)
            {
                result = await appearance.SaveAsync();
                if (result.Status == DocumentSaveStatus.Saved && appearance.Snapshot is { } saved) _projectWriteCoordinator?.TrackSnapshot(saved);
            }
            else if(document.Tilesets is{} tilesets){result=await tilesets.SaveAsync();}
            else if(document.MapDrawing is{} drawing){result=await drawing.SaveAsync();}
            else if (document.Traversal is { } traversal) { result = await traversal.SaveAsync(); }
            else if (document.Collisions is { } collisions)
            {
                result = await collisions.SaveAsync();
            }
            else if (document.Lighting is { } lighting)
            {
                result = await lighting.SaveAsync();
            }
            else if (document.EditSession is not null || document.Classes is not null)
            {
                var combat = document.Classes is { } classes
                    ? await classes.SaveAsync()
                    : await _combatStore.SaveAsync(document.EditSession!);
                result = new DocumentSaveResult
                {
                    Status = combat.Status switch
                    {
                        Services.Fusion.Combat.CombatSaveStatus.Saved => DocumentSaveStatus.Saved,
                        Services.Fusion.Combat.CombatSaveStatus.NoChanges => DocumentSaveStatus.NoChanges,
                        Services.Fusion.Combat.CombatSaveStatus.ValidationFailed => DocumentSaveStatus.ValidationFailed,
                        Services.Fusion.Combat.CombatSaveStatus.ExternalModification => DocumentSaveStatus.ExternalModification,
                        _ => DocumentSaveStatus.Failed,
                    },
                    Message = combat.Message + (combat.Files.Count > 1 && combat.IsSuccess ? " (" + string.Join(", ", combat.Files) + ")" : string.Empty)
                        + (combat.ReportPath is null ? string.Empty : " Resoconto: " + combat.ReportPath),
                };
            }
            else if (document.FusionEnemy is { } fusionEnemy)
            {
                result = await CreateFusionEnemyAuthoringService().SaveAsync(fusionEnemy.Session);
            }
            else if (document.FusionBossEditSession is { } fusionBossEditSession)
            {
                result = await _fusionBossAuthoringService.SaveAsync(fusionBossEditSession);
            }
            else
            {
                return null;
            }
            ApplySaveResult(document, result);
            if (result.Status == DocumentSaveStatus.Saved)
            {
                if (document.FusionEnemy is not null)
                {
                    await ReloadFusionEnemyDocumentAsync(document);
                }
                else if (document.FusionBossEditSession is not null)
                {
                    await ReloadFusionBossDocumentAsync(document);
                }
                await AnalyzePreflightAsync();
            }
            return result;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<DocumentSaveResult> SaveFusionAudioAsync(
        ZiapProject project,
        FusionAudioDocumentViewModel fusionAudio)
    {
        try
        {
            if (fusionAudio.IdentityError is { } identityError)
            {
                return new DocumentSaveResult
                {
                    Status = DocumentSaveStatus.ValidationFailed,
                    Message = identityError,
                };
            }
            var catalog = fusionAudio.BuildCatalog();
            var analysis = await _fusionAudioCatalogService.AnalyzeAsync(project, catalog);
            fusionAudio.UpdateAnalysis(analysis.Assets, analysis.Diagnostics);
            if (fusionAudio.HasErrors)
            {
                return new DocumentSaveResult
                {
                    Status = DocumentSaveStatus.ValidationFailed,
                    Message = "Il catalogo Fusion Audio contiene errori.",
                };
            }

            var snapshot = await _fusionAudioCatalogService.SaveAsync(
                project,
                catalog,
                fusionAudio.SourceSnapshot);
            fusionAudio.AcceptSaved(snapshot);
            return new DocumentSaveResult { Status = DocumentSaveStatus.Saved };
        }
        catch (ExternalDocumentModificationException exception)
        {
            return new DocumentSaveResult
            {
                Status = DocumentSaveStatus.ExternalModification,
                Message = exception.Message,
                Exception = exception,
            };
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
                System.Text.Json.JsonException or InvalidOperationException)
        {
            return new DocumentSaveResult
            {
                Status = DocumentSaveStatus.Failed,
                Message = exception.Message,
                Exception = exception,
            };
        }
    }

    public async Task<bool> SaveAllAsync()
    {
        if (IsBusy)
        {
            return false;
        }

        CommitPendingDocumentEdits();
        var dirtyDocuments = DirtyDocuments;
        foreach (var document in dirtyDocuments)
        {
            var result = await SaveDocumentAsync(document);
            if (result is not null && !result.IsSuccess)
            {
                SelectedDocument = document;
                return false;
            }
        }

        return true;
    }

    public void UndoSelectedDocument()
    {
        if (SelectedDocument?.Classes?.Undo() == true || SelectedDocument?.EditSession?.Undo() == true ||
            SelectedDocument?.FusionBossEditSession?.Undo() == true || SelectedDocument?.Tilesets?.Undo()==true || SelectedDocument?.MapDrawing?.Undo()==true || SelectedDocument?.Lighting?.Undo() == true || SelectedDocument?.Collisions?.Undo() == true || SelectedDocument?.Traversal?.Undo() == true || SelectedDocument?.Prismatic?.Undo() == true || SelectedDocument?.DropTables?.Undo() == true)
        {
            StatusMessage = $"Annullata l'ultima modifica in {SelectedDocument.DisplayName}.";
        }
    }

    public void RedoSelectedDocument()
    {
        if (SelectedDocument?.Classes?.Redo() == true || SelectedDocument?.EditSession?.Redo() == true ||
            SelectedDocument?.FusionBossEditSession?.Redo() == true || SelectedDocument?.Tilesets?.Redo()==true || SelectedDocument?.MapDrawing?.Redo()==true || SelectedDocument?.Lighting?.Redo() == true || SelectedDocument?.Collisions?.Redo() == true || SelectedDocument?.Traversal?.Redo() == true || SelectedDocument?.Prismatic?.Redo() == true || SelectedDocument?.DropTables?.Redo() == true)
        {
            StatusMessage = $"Ripristinata l'ultima modifica in {SelectedDocument.DisplayName}.";
        }
    }

    private ZiapStudio.Services.Fusion.Drops.DropTablesService CreateDropTablesService()
    {
        var fs = new ZiapStudio.Services.FileSystemService();
        return new(fs, new AtomicJsonFileWriter(fs, _projectWriteCoordinator));
    }

    public async Task OpenSelectedSynthChestTableAsync()
    {
        if (ActiveDatabaseDocument is not { SelectedIsSynthChest: true, SelectedEntry: { } selected }) return;
        var itemId = selected.Entry.Id;
        var explorer = FindExplorerItem(ProjectExplorerNodes, new Uri("fhddrops://catalog/"));
        if (explorer is null) { ErrorMessage = "FHD_DropTables.json non è disponibile nel progetto."; return; }
        await OpenDocumentAsync(explorer);
        ActiveDropTablesDocument?.SelectChest(itemId);
    }

    public async Task NavigateToReferenceAsync(string target)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var targetUri))
        {
            return;
        }

        if (targetUri.Scheme == "fhddrops" && targetUri.Host == "catalog")
        {
            var drops = FindExplorerItem(ProjectExplorerNodes, new Uri("fhddrops://catalog/"));
            if (drops is not null)
            {
                await OpenDocumentAsync(drops);
                var parts = targetUri.AbsolutePath.Trim('/').Split('/');
                if (parts.Length == 2 && parts[0] == "chest" && int.TryParse(parts[1], out var id)) ActiveDropTablesDocument?.SelectChest(id);
                else if (parts.Length == 2 && parts[0] == "table") ActiveDropTablesDocument?.SelectTable(Uri.UnescapeDataString(parts[1]));
            }
            return;
        }
        if (targetUri.Scheme == "prismatic" && targetUri.Host == "catalog")
        {
            var converter = FindExplorerItem(ProjectExplorerNodes, new Uri("prismatic://catalog/"));
            if (converter is not null) await OpenDocumentAsync(converter);
            return;
        }
        if (targetUri.Scheme.Equals("fusionaudio", StringComparison.OrdinalIgnoreCase) &&
            targetUri.Host.Equals("catalog", StringComparison.OrdinalIgnoreCase))
        {
            var resourceId = new Uri("fusionaudio://catalog");
            var fusionExplorerItem = FindExplorerItem(ProjectExplorerNodes, resourceId);
            if (fusionExplorerItem is null)
            {
                ErrorMessage = "L'integrazione Fusion Audio non è disponibile nel Project Explorer.";
                return;
            }
            await OpenDocumentAsync(fusionExplorerItem);
            var fusionSegments = targetUri.AbsolutePath.Trim('/').Split('/');
            if (fusionSegments.Length == 2 &&
                fusionSegments[0].Equals("event", StringComparison.OrdinalIgnoreCase))
            {
                ActiveFusionAudioDocument?.SelectEvent(Uri.UnescapeDataString(fusionSegments[1]));
            }
            return;
        }

        if (targetUri.Scheme.Equals("fusionboss", StringComparison.OrdinalIgnoreCase) &&
            targetUri.Host.Equals("workspace", StringComparison.OrdinalIgnoreCase))
        {
            var resourceId = new Uri("fusionboss://workspace/");
            var bossExplorerItem = FindExplorerItem(ProjectExplorerNodes, resourceId);
            if (bossExplorerItem is null)
            {
                ErrorMessage = "L'integrazione Fusion Boss Battle non è disponibile nel Project Explorer.";
                return;
            }
            await OpenDocumentAsync(bossExplorerItem);
            ActiveFusionBossDocument?.NavigateTo(targetUri);
            return;
        }

        if (targetUri.Scheme.Equals("fusionworld", StringComparison.OrdinalIgnoreCase) &&
            targetUri.Host.Equals("workspace", StringComparison.OrdinalIgnoreCase))
        {
            var resourceId = new Uri("fusionworld://workspace/");
            var worldExplorerItem = FindExplorerItem(ProjectExplorerNodes, resourceId);
            if (worldExplorerItem is null)
            {
                ErrorMessage = "L'integrazione World & Navigation non è disponibile nel Project Explorer.";
                return;
            }
            await OpenDocumentAsync(worldExplorerItem);
            return;
        }

        if (targetUri.Scheme.Equals("fusionstory", StringComparison.OrdinalIgnoreCase) &&
            targetUri.Host.Equals("workspace", StringComparison.OrdinalIgnoreCase))
        {
            var resourceId = new Uri("fusionstory://workspace/");
            var storyExplorerItem = FindExplorerItem(ProjectExplorerNodes, resourceId);
            if (storyExplorerItem is null)
            {
                ErrorMessage = "L'integrazione Story & Events non è disponibile nel Project Explorer.";
                return;
            }
            await OpenDocumentAsync(storyExplorerItem);
            if (ActiveFusionStoryDocument is { } story) await story.NavigateToAsync(targetUri);
            return;
        }

        if (!targetUri.Scheme.Equals("rpgmaker", StringComparison.OrdinalIgnoreCase) ||
            !targetUri.Host.Equals("database", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var segments = targetUri.AbsolutePath.Trim('/').Split('/');
        if (segments.Length != 2 || !int.TryParse(segments[1], out var entryId))
        {
            return;
        }

        var documentResourceId = new Uri($"rpgmaker://database/{segments[0]}");
        var explorerItem = FindExplorerItem(ProjectExplorerNodes, documentResourceId);
        if (explorerItem is null)
        {
            ErrorMessage = $"La risorsa '{documentResourceId}' non è presente nel Project Explorer.";
            return;
        }

        await OpenDocumentAsync(explorerItem);
        if (SelectedDocument?.Descriptor.ResourceId == documentResourceId)
        {
            SelectedDocument.Database?.SelectEntryById(entryId);
            SelectedDocument.FusionEnemy?.Select(entryId);
        }
    }

    private async Task LoadProjectAsync(string path)
    {
        IsBusy = true;
        var loaded = false;

        try
        {
            await ReleaseStoryAuthoringLocksAsync();
            var project = await _projectService.LoadAsync(path);
            CurrentProject = project;
            RegisterProjectSafety(project);
            await OpenCombatStoreAsync(project);
            ResetDocumentWorkspace(project);
            await RefreshProjectExplorerAsync(project);
            StatusMessage = $"{project.ProjectTypeDisplayName} • {project.Path}";
            loaded = true;

            try
            {
                ReplaceRecentProjects(await _recentProjectService.AddAsync(project));
            }
            catch (SettingsException exception)
            {
                ErrorMessage = exception.Message;
            }
        }
        catch (ProjectLoadException exception)
        {
            ErrorMessage = exception.Message;
            StatusMessage = "Il progetto non è stato caricato.";
        }
        finally
        {
            IsBusy = false;
        }

        if (loaded)
        {
            await AnalyzePreflightAsync();
            await RefreshRemoteLocalizationAsync();
        }
    }

    private void ReplaceRecentProjects(IEnumerable<ZiapProject> projects)
    {
        RecentProjects.Clear();
        foreach (var project in projects)
        {
            RecentProjects.Add(project);
        }
    }

    private async Task RefreshProjectExplorerAsync(ZiapProject project)
    {
        ProjectExplorerNodes.Clear();

        try
        {
            var nodes = ZiapStudio.Services.Providers.ExplorerSections.Arrange(await _projectProviderService.BuildExplorerAsync(project));
            foreach (var node in nodes)
            {
                ProjectExplorerNodes.Add(ProjectExplorerItemViewModel.FromRoot(node));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorMessage = "Il progetto è aperto, ma non è stato possibile costruire il Project Explorer.";
        }
    }

    private void ResetDocumentWorkspace(ZiapProject project)
    {
        _audioPreviewService.Stop();
        foreach (var document in OpenDocuments)
        {
            document.PropertyChanged -= DocumentTab_PropertyChanged;
            document.Dispose();
        }

        OpenDocuments.Clear();
        _remoteLocalizationDocument.Reset();
        _preflightResult = PreflightScanResult.Empty;
        _preflightDocument.Reset();
        RemoteLocalizationRecentProblems.Clear();
        var overview = DocumentTabViewModel.CreateProjectOverview(project.Id);
        OpenDocuments.Add(overview);
        SelectedDocument = overview;
        ResetRemoteLocalizationStatus(project.IsZiapInitialized
            ? "Verifica delle versioni pubblicate in attesa…"
            : "Inizializza il progetto ZIAP per verificare le versioni pubblicate.");
    }

    private void ApplyPreflightResult()
    {
        _preflightDocument.Update(_preflightResult);
        foreach (var document in OpenDocuments)
        {
            document.Database?.ApplyPreflightIssues(_preflightResult.ActiveIssues);
        }

        OnPropertyChanged(nameof(PreflightDocument));
    }

    private void DocumentTab_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(DocumentTabViewModel.IsDirty) or
            nameof(DocumentTabViewModel.CanUndo) or
            nameof(DocumentTabViewModel.CanRedo))
        {
            NotifyEditingPropertiesChanged();
        }
        if (args.PropertyName == nameof(DocumentTabViewModel.FusionBoss))
        {
            OnPropertyChanged(nameof(ActiveFusionBossDocument));
        }
        if (args.PropertyName == nameof(DocumentTabViewModel.FusionEnemy))
        {
            OnPropertyChanged(nameof(ActiveFusionEnemyDocument));
        }
    }

    private void TrackSessionSnapshots(FusionBossEditSession session)
    {
        foreach (var source in session.Sources)
        {
            if (session.SnapshotOf(source) is { } snapshot)
            {
                _projectWriteCoordinator?.TrackSnapshot(snapshot);
            }
        }
    }

    private ZiapStudio.Services.Fusion.Enemies.FusionEnemyAuthoringService CreateFusionEnemyAuthoringService()
    {
        var fileSystem = new ZiapStudio.Services.FileSystemService();
        var snapshots = new DocumentSnapshotService(fileSystem);
        return new ZiapStudio.Services.Fusion.Enemies.FusionEnemyAuthoringService(
            new ExternalModificationDetector(fileSystem, snapshots),
            new AtomicJsonFileWriter(fileSystem, _projectWriteCoordinator),
            snapshots,
            fileSystem);
    }

    /// <summary>
    /// Dopo il salvataggio il workspace Nemici riparte dai file sul disco: usi, prefab e
    /// diagnostica sono ricalcolati e il nemico scelto resta selezionato.
    /// </summary>
    private async Task ReloadFusionEnemyDocumentAsync(DocumentTabViewModel tab)
    {
        if (CurrentProject is null || tab.FusionEnemy is not { } previous)
        {
            return;
        }
        var selectedEnemyId = previous.SelectedRow?.Entry.EnemyId ?? 0;
        var showRules = previous.IsRulesSelected;
        var loaded = await _documentService.OpenAsync(CurrentProject, tab.Descriptor);
        if (loaded is not FusionEnemyWorkspaceDocument document)
        {
            throw new DocumentLoadException("Impossibile ricaricare i nemici dopo il salvataggio.");
        }
        var viewModel = new FusionEnemyDocumentViewModel(document, new FusionBossEditSession(document.EditSources()))
        {
            SaveHandler = () => SaveDocumentAsync(tab),
        };
        if (showRules)
        {
            viewModel.ShowRules();
        }
        else if (selectedEnemyId > 0)
        {
            viewModel.Select(selectedEnemyId);
        }
        tab.ReplaceFusionEnemy(viewModel);
        TrackSessionSnapshots(viewModel.Session);
        OnPropertyChanged(nameof(ActiveFusionEnemyDocument));
        NotifyEditingPropertiesChanged();
    }

    private void AttachFusionBossSaveHandler(DocumentTabViewModel tab)
    {
        if (tab.FusionBoss is { } fusionBoss)
        {
            fusionBoss.SaveHandler = () => SaveDocumentAsync(tab);
        }
    }

    private async Task ReloadFusionBossDocumentAsync(DocumentTabViewModel tab)
    {
        if (CurrentProject is null)
        {
            return;
        }
        // Sezione, scontro, fase, sequenza e azione selezionati sopravvivono al ricaricamento.
        var previousState = tab.FusionBoss?.CaptureViewState();
        var loaded = await _documentService.OpenAsync(CurrentProject, tab.Descriptor);
        if (loaded is not FusionBossWorkspaceDocument document)
        {
            throw new DocumentLoadException("Impossibile ricaricare Fusion Boss Battle dopo il salvataggio.");
        }
        var session = new FusionBossEditSession(document);
        var viewModel = new FusionBossDocumentViewModel(document, session, _bossBarPresets);
        viewModel.RestoreViewState(previousState);
        viewModel.SaveHandler = () => SaveDocumentAsync(tab);
        tab.ReplaceFusionBoss(viewModel, session);
        OnPropertyChanged(nameof(ActiveFusionBossDocument));
        NotifyEditingPropertiesChanged();
    }

    private void ApplySaveResult(
        DocumentTabViewModel document,
        DocumentSaveResult result)
    {
        switch (result.Status)
        {
            case DocumentSaveStatus.Saved:
                var warningCount = result.Validation.Issues.Count(issue =>
                    issue.Severity == DocumentValidationSeverity.Warning);
                StatusMessage = warningCount == 0
                    ? $"{document.DisplayName} salvato."
                    : $"{document.DisplayName} salvato con {warningCount} avvisi.";
                break;
            case DocumentSaveStatus.ValidationFailed:
                ErrorMessage = result.Validation.Issues.FirstOrDefault(issue =>
                    issue.Severity == DocumentValidationSeverity.Error)?.Message ??
                    result.Message;
                break;
            case DocumentSaveStatus.ExternalModification:
                ErrorMessage = $"{result.Message} Salvataggio annullato per proteggere la versione più recente.";
                break;
            case DocumentSaveStatus.Failed:
                ErrorMessage = result.Message;
                break;
        }
    }

    private void NotifyEditingPropertiesChanged()
    {
        OnPropertyChanged(nameof(CanSaveDocument));
        OnPropertyChanged(nameof(CanSaveAll));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(DirtyDocuments));
    }

    private static ProjectExplorerItemViewModel? FindExplorerItem(
        IEnumerable<ProjectExplorerItemViewModel> items,
        Uri resourceId)
    {
        foreach (var item in items)
        {
            if (item.Document?.ResourceId == resourceId)
            {
                return item;
            }

            var child = FindExplorerItem(item.Children, resourceId);
            if (child is not null)
            {
                return child;
            }
        }

        return null;
    }

    private void NotifyProjectPropertiesChanged()
    {
        OnPropertyChanged(nameof(HasProject));
        OnPropertyChanged(nameof(HasNoProject));
        OnPropertyChanged(nameof(NeedsInitialization));
        OnPropertyChanged(nameof(CanInitialize));
        OnPropertyChanged(nameof(ProjectStateLabel));
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(ProjectExplorerTitle));
        OnPropertyChanged(nameof(PackageName));
        OnPropertyChanged(nameof(ProjectVersion));
        OnPropertyChanged(nameof(ProjectType));
        OnPropertyChanged(nameof(Publisher));
        OnPropertyChanged(nameof(ProjectPath));
        OnPropertyChanged(nameof(HasRemoteLocalizationCard));
        OnPropertyChanged(nameof(HasPreflightCard));
        OnPropertyChanged(nameof(CanRefreshRemoteLocalization));
        OnPropertyChanged(nameof(CanAnalyzePreflight));
        NotifyProjectSafetyChanged();
    }

    public async Task PollProjectSafetyAsync(CancellationToken cancellationToken = default)
    {
        if (CurrentProject is not { } project || _projectWriteCoordinator is null)
        {
            return;
        }

        var state = _projectWriteCoordinator.SafetyState;
        if (state == ProjectSafetyState.RevalidationRequired)
        {
            var snapshots = OpenDocuments
                .Select(tab => tab.EditSession?.SourceSnapshot)
                .Where(snapshot => snapshot is not null)
                .Cast<DocumentSourceSnapshot>()
                .ToArray();
            try
            {
                await _projectWriteCoordinator.RevalidateAsync(project.Path, snapshots, cancellationToken);
            }
            catch (ProjectWriteException exception) when (
                exception.Failure == ProjectWriteFailure.ExternalModification)
            {
                _externalProjectChangesDetected = true;
                StatusMessage = "Sorgenti aggiornate esternamente: ricarica o scarta le modifiche locali prima di salvare.";
            }
        }

        if (_projectChangeMonitor is not null)
        {
            await _projectChangeMonitor.FlushAsync(cancellationToken);
        }
        NotifyProjectSafetyChanged();
    }

    /// <summary>
    /// Apre lo store delle sessioni del progetto e chiude i salvataggi interrotti: un journal rimasto si riporta
    /// agli originali solo per i file ancora come li ha lasciati Studio; gli altri si segnalano come conflitto.
    /// </summary>
    private async Task OpenCombatStoreAsync(ZiapProject project)
    {
        await _combatStore.OpenProjectAsync(project);
        try
        {
            foreach (var journal in await _combatStore.FindRecoveriesAsync())
            {
                var result = await _combatStore.RecoverAsync(journal.OperationId);
                StatusMessage = result.Complete
                    ? $"Salvataggio interrotto recuperato: {result.Restored.Count} file riportati agli originali."
                    : "Salvataggio interrotto: ripristino incompleto (" + string.Join("; ", result.Conflicts) + "). Il journal è in .ziap/recovery/combat.";
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ProjectWriteException)
        {
            StatusMessage = "Recupero del salvataggio interrotto non riuscito: " + exception.Message;
        }
    }

    private void RegisterProjectSafety(ZiapProject project)
    {
        _externalProjectChangesDetected = false;
        _dismissedProjectSafetyNotice = null;
        _projectWriteCoordinator?.OpenProject(project.Path);
        _projectChangeMonitor?.OpenProject(project.Path);
        NotifyProjectSafetyChanged();
    }

    private void ProjectChangeMonitor_Changed(object? sender, ProjectChangeNotification notification)
    {
        if (notification.Origin != ProjectChangeOrigin.ExternalWrite)
        {
            return;
        }

        _externalProjectChangesDetected = true;
        StatusMessage = $"Modifica esterna rilevata: {Path.GetFileName(notification.Change.Path)}.";
        NotifyProjectSafetyChanged();
    }

    private void NotifyProjectSafetyChanged()
    {
        var notice = GetProjectSafetyNoticeKey();
        if (_dismissedProjectSafetyNotice is not null && !string.Equals(
                _dismissedProjectSafetyNotice,
                notice,
                StringComparison.Ordinal))
        {
            _dismissedProjectSafetyNotice = null;
        }
        OnPropertyChanged(nameof(ProjectSafetyLabel));
        OnPropertyChanged(nameof(ProjectSafetyDescription));
        OnPropertyChanged(nameof(HasProjectSafetyNotification));
        OnPropertyChanged(nameof(CanSaveDocument));
        OnPropertyChanged(nameof(CanSaveAll));
    }

    private string? GetProjectSafetyNoticeKey() => _projectWriteCoordinator?.SafetyState switch
    {
        ProjectSafetyState.ProtectedCoexistence => "rpg-maker-active",
        ProjectSafetyState.RevalidationRequired => "revalidation-required",
        _ when _externalProjectChangesDetected => "external-change",
        _ => null,
    };

    private void NotifyAuthenticationPropertiesChanged()
    {
        OnPropertyChanged(nameof(IsAuthenticated));
        OnPropertyChanged(nameof(IsNotAuthenticated));
        OnPropertyChanged(nameof(AccountDisplayName));
        OnPropertyChanged(nameof(AccountDetail));
        OnPropertyChanged(nameof(CanSignIn));
        OnPropertyChanged(nameof(CanCloneFromGit));
        OnPropertyChanged(nameof(CanSignOut));
    }

    private void ResetRemoteLocalizationStatus(string message)
    {
        Interlocked.Increment(ref _remoteLocalizationRequestVersion);
        RemoteLocalizationFiles.Clear();
        _remoteLocalizationDocument.Reset();
        RemoteLocalizationRecentProblems.Clear();
        OnPropertyChanged(nameof(HasRemoteLocalizationFiles));
        RemoteLocalizationMessage = message;
        IsRemoteLocalizationChecking = false;
    }

    private bool IsCurrentRemoteRequest(ZiapProject project, int requestVersion) =>
        requestVersion == _remoteLocalizationRequestVersion &&
        CurrentProject?.Id.Equals(project.Id, StringComparison.OrdinalIgnoreCase) == true &&
        CurrentProject.Path.Equals(project.Path, StringComparison.OrdinalIgnoreCase);

    private static string BuildRemoteLocalizationSummary(
        IReadOnlyList<RemoteLocalizationFileStatus> files)
    {
        if (files.Count == 0)
        {
            return "Nessun file Localization locale o pubblicato trovato.";
        }

        var aligned = files.Count(file => file.Alignment == RemoteLocalizationAlignment.Aligned);
        var different = files.Count(file => file.Alignment == RemoteLocalizationAlignment.Different);
        var onlyLocal = files.Count(file =>
            file.Alignment == RemoteLocalizationAlignment.MissingRemote);
        var onlyPublished = files.Count(file =>
            file.Alignment == RemoteLocalizationAlignment.MissingLocal);
        var unresolved = files.Count - aligned - different - onlyLocal - onlyPublished;
        var parts = new List<string> { $"{aligned} allineati" };
        if (different > 0) parts.Add($"{different} differenti");
        if (onlyLocal > 0) parts.Add($"{onlyLocal} solo locali");
        if (onlyPublished > 0) parts.Add($"{onlyPublished} solo remoti");
        if (unresolved > 0) parts.Add($"{unresolved} non verificabili");
        return string.Join(" · ", parts);
    }

    private void UpdateRemoteLocalizationViews(DateTimeOffset checkedAt)
    {
        _remoteLocalizationDocument.Update(RemoteLocalizationFiles, checkedAt);
        RemoteLocalizationRecentProblems.Clear();
        foreach (var file in RemoteLocalizationFiles
                     .Where(file => file.Status.Alignment != RemoteLocalizationAlignment.Aligned)
                     .OrderBy(file => file.Status.Alignment == RemoteLocalizationAlignment.Different ? 0 : 1)
                     .ThenBy(file => file.DisplayName, StringComparer.OrdinalIgnoreCase)
                     .Take(3))
        {
            RemoteLocalizationRecentProblems.Add(file);
        }
        OnPropertyChanged(nameof(HasRemoteLocalizationRecentProblems));
    }

    public bool HasRemoteLocalizationRecentProblems =>
        RemoteLocalizationRecentProblems.Count > 0;

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private static string FormatCount(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";

    private static string ValueOrDash(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value;
}
