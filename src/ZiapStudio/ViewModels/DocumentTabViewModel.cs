using System.ComponentModel;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Assets;
using ZiapStudio.Core.Editing;
using ZiapStudio.Services.Git;

namespace ZiapStudio.ViewModels;

public sealed class DocumentTabViewModel : INotifyPropertyChanged
{
    private DocumentTabViewModel(
        DocumentDescriptor descriptor,
        RpgMakerDatabaseDocumentViewModel? database,
        RemoteLocalizationDocumentViewModel? remoteLocalization = null,
        PreflightDocumentViewModel? preflight = null,
        FusionAudioDocumentViewModel? fusionAudio = null,
        FusionPuzzleDocumentViewModel? fusionPuzzle = null,
        FusionBossDocumentViewModel? fusionBoss = null,
        FusionWorldDocumentViewModel? fusionWorld = null,
        FusionStoryDocumentViewModel? fusionStory = null,
        FusionSkillDocumentViewModel? fusionSkill = null,
        DocumentEditSession? editSession = null,
        FusionBossEditSession? fusionBossEditSession = null,
        LightingDocumentViewModel? lighting = null,
        FusionEnemyDocumentViewModel? fusionEnemy = null,
        PrismaticConverterViewModel? prismatic = null,
        DropTablesViewModel? dropTables = null,
        CollisionDocumentViewModel? collisions = null,
        MapDrawingDocumentViewModel? mapDrawing = null,
        TilesetDocumentViewModel? tilesets = null,
        MapLinksDocumentViewModel? mapLinks = null,
        CharacterAppearanceViewModel? appearance = null,
        ClassWorkspaceViewModel? classes = null,
        TraversalDocumentViewModel? traversal = null)
    {
        Traversal = traversal;
        if (Traversal is not null) Traversal.PropertyChanged += Lighting_PropertyChanged;
        Classes = classes;
        if (Classes is not null) Classes.PropertyChanged += Lighting_PropertyChanged;
        MapLinks = mapLinks;
        Appearance = appearance;
        if (Appearance is not null) Appearance.PropertyChanged += PrismaticChanged;
        DropTables = dropTables;
        if (DropTables is not null) DropTables.PropertyChanged += DropTablesChanged;
        Prismatic = prismatic;
        if (Prismatic is not null) Prismatic.PropertyChanged += PrismaticChanged;
        FusionEnemy = fusionEnemy;
        Descriptor = descriptor;
        Database = database;
        RemoteLocalization = remoteLocalization;
        Preflight = preflight;
        FusionAudio = fusionAudio;
        FusionPuzzle = fusionPuzzle;
        FusionBoss = fusionBoss;
        FusionWorld = fusionWorld;
        FusionStory = fusionStory;
        if (FusionStory is not null)
        {
            FusionStory.PropertyChanged += StoryChanged;
            FusionStory.Composer.PropertyChanged += StoryChanged;
        }
        FusionSkill = fusionSkill;
        EditSession = editSession;
        FusionBossEditSession = fusionBossEditSession;
        Lighting = lighting;
        Collisions = collisions;
        MapDrawing=mapDrawing;
        Tilesets=tilesets;if(Tilesets is not null)Tilesets.PropertyChanged+=Lighting_PropertyChanged;
        if(MapDrawing is not null)MapDrawing.PropertyChanged+=Lighting_PropertyChanged;
        if (Lighting is not null) Lighting.PropertyChanged += Lighting_PropertyChanged;
        if (Collisions is not null) Collisions.PropertyChanged += Lighting_PropertyChanged;
        if (EditSession is not null)
        {
            EditSession.PropertyChanged += EditSession_PropertyChanged;
        }
        if (FusionAudio is not null)
        {
            FusionAudio.PropertyChanged += FusionAudio_PropertyChanged;
        }
        if (FusionBossEditSession is not null)
        {
            FusionBossEditSession.PropertyChanged += FusionBossEditSession_PropertyChanged;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public GitPanelModel? Git { get; private init; }
    public bool IsGit => Git is not null;

    public static DocumentTabViewModel CreateGit(string projectId, GitPanelModel git) => new(
        new DocumentDescriptor
        {
            Id = new DocumentId($"{projectId}:git"),
            DisplayName = "Git",
            Kind = DocumentKind.Tool,
            ResourceId = new Uri("ziap://project/git"),
        },
        database: null)
    { Git = git };

    public DocumentDescriptor Descriptor { get; }

    public string DisplayName => Descriptor.DisplayName;

    public string Header => IsDirty ? $"{DisplayName} *" : DisplayName;

    public bool IsClosable => Descriptor.Kind != DocumentKind.ProjectOverview;

    public bool IsProjectOverview => Descriptor.Kind == DocumentKind.ProjectOverview;

    public bool IsRemoteLocalization => RemoteLocalization is not null;

    public bool IsPreflight => Preflight is not null;

    public bool IsFusionAudio => FusionAudio is not null;

    public bool IsFusionPuzzle => FusionPuzzle is not null;

    public bool IsFusionBoss => FusionBoss is not null;

    public bool IsFusionWorld => FusionWorld is not null;

    public bool IsLighting => Lighting is not null;
    public bool IsCollisions => Collisions is not null;
    public TraversalDocumentViewModel? Traversal { get; }
    public bool IsTraversal => Traversal is not null;
    public MapLinksDocumentViewModel? MapLinks {get;}
    public bool IsMapLinks => MapLinks is not null;
    public bool IsMapDrawing=>MapDrawing is not null;
    public bool IsTilesets=>Tilesets is not null;
    public TilesetDocumentViewModel? Tilesets {get;}
    public MapDrawingDocumentViewModel? MapDrawing {get;}
    public CollisionDocumentViewModel? Collisions { get; }
    public bool IsPrismatic => Prismatic is not null;
    public bool IsAppearance => Appearance is not null;
    public bool IsClasses => Classes is not null;
    public ClassWorkspaceViewModel? Classes { get; }
    public CharacterAppearanceViewModel? Appearance { get; }
    public bool IsDropTables => DropTables is not null;
    public DropTablesViewModel? DropTables { get; }
    public PrismaticConverterViewModel? Prismatic { get; }
    public LightingDocumentViewModel? Lighting { get; }

    public bool IsFusionStory => FusionStory is not null;

    public bool IsFusionSkill => FusionSkill is not null;

    public bool IsFusionEnemy => FusionEnemy is not null;

    /// <summary>Il workspace Nemici; la sua sessione multi-file sta in <see cref="FusionBossEditSession"/>.</summary>
    public FusionEnemyDocumentViewModel? FusionEnemy { get; private set; }

    public RpgMakerDatabaseDocumentViewModel? Database { get; }

    public RemoteLocalizationDocumentViewModel? RemoteLocalization { get; }

    public PreflightDocumentViewModel? Preflight { get; }

    public FusionAudioDocumentViewModel? FusionAudio { get; }

    public FusionPuzzleDocumentViewModel? FusionPuzzle { get; }

    public FusionBossDocumentViewModel? FusionBoss { get; private set; }

    public FusionWorldDocumentViewModel? FusionWorld { get; }

    public FusionStoryDocumentViewModel? FusionStory { get; }

    public FusionSkillDocumentViewModel? FusionSkill { get; }

    public DocumentEditSession? EditSession { get; }

    public FusionBossEditSession? FusionBossEditSession { get; private set; }

    public bool HasPendingEdits => FusionBoss?.HasPendingEdits == true || FusionEnemy?.HasPendingEdits == true || FusionStory?.Composer.HasUnsavedDraft == true;

    public bool IsDirty => HasPendingEdits || Classes?.IsDirty == true || FusionStory?.IsDirty == true || EditSession?.IsDirty == true ||
        FusionAudio?.IsDirty == true || Tilesets?.IsDirty==true || MapDrawing?.IsDirty==true || Lighting?.IsDirty == true || Collisions?.IsDirty == true || Traversal?.IsDirty == true || Prismatic?.IsDirty == true || DropTables?.IsDirty == true || Appearance?.IsDirty == true ||
        FusionBossEditSession?.IsDirty == true;

    public bool CanUndo => Classes?.CanUndo == true || EditSession?.CanUndo == true || Tilesets?.CanUndo==true || MapDrawing?.CanUndo==true || Lighting?.CanUndo == true || Collisions?.CanUndo == true || Traversal?.CanUndo == true || Prismatic?.CanUndo == true || DropTables?.CanUndo == true ||
        FusionBossEditSession?.CanUndo == true;

    public bool CanRedo => Classes?.CanRedo == true || EditSession?.CanRedo == true || Tilesets?.CanRedo==true || MapDrawing?.CanRedo==true || Lighting?.CanRedo == true || Collisions?.CanRedo == true || Traversal?.CanRedo == true || Prismatic?.CanRedo == true || DropTables?.CanRedo == true ||
        FusionBossEditSession?.CanRedo == true;

    public static DocumentTabViewModel CreateProjectOverview(string projectId) => new(
        new DocumentDescriptor
        {
            Id = new DocumentId($"{projectId}:overview"),
            DisplayName = "Overview",
            Kind = DocumentKind.ProjectOverview,
            ResourceId = new Uri("ziap://project/overview"),
        },
        database: null);

    public static DocumentTabViewModel CreateRemoteLocalization(
        string projectId,
        RemoteLocalizationDocumentViewModel remoteLocalization) => new(
        new DocumentDescriptor
        {
            Id = new DocumentId($"{projectId}:remote-localization"),
            DisplayName = "Remote Localization",
            Kind = DocumentKind.Tool,
            ResourceId = new Uri("ziap://project/remote-localization"),
        },
        database: null,
        remoteLocalization: remoteLocalization);

    public static DocumentTabViewModel CreatePreflight(
        string projectId,
        PreflightDocumentViewModel preflight) => new(
        new DocumentDescriptor
        {
            Id = new DocumentId($"{projectId}:preflight"),
            DisplayName = "Pre-Flight",
            Kind = DocumentKind.Tool,
            ResourceId = new Uri("ziap://project/preflight"),
        },
        database: null,
        preflight: preflight);

    public static DocumentTabViewModel CreateFusionAudio(
        FusionAudioDocument document,
        FusionAudioDocumentViewModel fusionAudio) => new(
        document.Descriptor,
        database: null,
        fusionAudio: fusionAudio);

    public static DocumentTabViewModel CreateFusionBoss(
        FusionBossWorkspaceDocument document,
        FusionBossDocumentViewModel fusionBoss,
        FusionBossEditSession? editSession) => new(
        document.Descriptor,
        database: null,
        fusionBoss: fusionBoss,
        fusionBossEditSession: editSession);

    public static DocumentTabViewModel CreateFusionPuzzle(
        FusionPuzzleWorkspaceDocument document,
        FusionPuzzleDocumentViewModel fusionPuzzle) => new(
        document.Descriptor,
        database: null,
        fusionPuzzle: fusionPuzzle);

    public static DocumentTabViewModel CreateFusionWorld(
        FusionWorldWorkspaceDocument document,
        FusionWorldDocumentViewModel fusionWorld) => new(
        document.Descriptor,
        database: null,
        fusionWorld: fusionWorld);

    public static DocumentTabViewModel CreateLighting(LightingWorkspaceDocument document, LightingDocumentViewModel lighting) =>
        new(document.Descriptor, database: null, lighting: lighting);

    public static DocumentTabViewModel CreateCollisions(CollisionWorkspaceDocument document, CollisionDocumentViewModel collisions) =>
        new(document.Descriptor, database: null, collisions: collisions);
    public static DocumentTabViewModel CreateTraversal(TraversalWorkspaceDocument document, TraversalDocumentViewModel model) => new(document.Descriptor, database:null, traversal:model);
    public static DocumentTabViewModel CreateMapLinks(MapLinksWorkspaceDocument document, MapLinksDocumentViewModel model) => new(document.Descriptor, database:null, mapLinks:model);
    public static DocumentTabViewModel CreateMapDrawing(MapDrawingWorkspaceDocument document,MapDrawingDocumentViewModel model)=>new(document.Descriptor,database:null,mapDrawing:model);
    public static DocumentTabViewModel CreateTilesets(TilesetWorkspaceDocument document,TilesetDocumentViewModel model)=>new(document.Descriptor,database:null,tilesets:model);

    public static DocumentTabViewModel CreateClasses(FusionClassWorkspaceDocument document, ClassWorkspaceViewModel model) =>
        new(document.Descriptor, database: null, classes: model);

    public static DocumentTabViewModel CreateAppearance(CharacterAppearanceDocument document, CharacterAppearanceViewModel model) =>
        new(document.Descriptor, database: null, appearance: model);

    public static DocumentTabViewModel CreatePrismatic(PrismaticConverterDocument document, PrismaticConverterViewModel model) =>
        new(document.Descriptor, database: null, prismatic: model);

    public static DocumentTabViewModel CreateDropTables(DropTablesDocument document, DropTablesViewModel model) =>
        new(document.Descriptor, database: null, dropTables: model);

    public static DocumentTabViewModel CreateFusionStory(
        FusionStoryWorkspaceDocument document,
        FusionStoryDocumentViewModel fusionStory) => new(
        document.Descriptor,
        database: null,
        fusionStory: fusionStory);

    public static DocumentTabViewModel CreateFusionSkill(
        FusionSkillWorkspaceDocument document,
        FusionSkillDocumentViewModel fusionSkill,
        DocumentEditSession editSession) => new(
        document.Descriptor,
        database: null,
        fusionSkill: fusionSkill,
        editSession: editSession);

    public static DocumentTabViewModel CreateFusionEnemy(
        FusionEnemyWorkspaceDocument document,
        FusionEnemyDocumentViewModel fusionEnemy) => new(
        document.Descriptor,
        database: null,
        fusionBossEditSession: fusionEnemy.Session,
        fusionEnemy: fusionEnemy);

    /// <summary>Dopo un salvataggio il workspace Nemici riparte dai file appena scritti.</summary>
    public void ReplaceFusionEnemy(FusionEnemyDocumentViewModel fusionEnemy)
    {
        ArgumentNullException.ThrowIfNull(fusionEnemy);
        FusionEnemy?.Dispose();
        if (FusionBossEditSession is not null)
        {
            FusionBossEditSession.PropertyChanged -= FusionBossEditSession_PropertyChanged;
        }
        FusionEnemy = fusionEnemy;
        FusionBossEditSession = fusionEnemy.Session;
        FusionBossEditSession.PropertyChanged += FusionBossEditSession_PropertyChanged;
        OnPropertyChanged(nameof(FusionEnemy));
        OnPropertyChanged(nameof(FusionBossEditSession));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public void ReplaceFusionBoss(
        FusionBossDocumentViewModel fusionBoss,
        FusionBossEditSession editSession)
    {
        ArgumentNullException.ThrowIfNull(fusionBoss);
        ArgumentNullException.ThrowIfNull(editSession);
        FusionBoss?.CloseExternalSurfaces();
        if (FusionBossEditSession is not null)
        {
            FusionBossEditSession.PropertyChanged -= FusionBossEditSession_PropertyChanged;
        }
        FusionBoss = fusionBoss;
        FusionBossEditSession = editSession;
        FusionBossEditSession.PropertyChanged += FusionBossEditSession_PropertyChanged;
        OnPropertyChanged(nameof(FusionBoss));
        OnPropertyChanged(nameof(FusionBossEditSession));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public static DocumentTabViewModel Create(
        RpgMakerDatabaseDocument document,
        IReadOnlyDictionary<AssetPreviewKey, AssetPreviewResult> assetPreviews,
        DocumentEditSession editSession) =>
        new(
            document.Descriptor,
            new RpgMakerDatabaseDocumentViewModel(document, assetPreviews, editSession),
            editSession: editSession);

    public void Dispose()
    {
        if (FusionStory is not null)
        {
            FusionStory.PropertyChanged -= StoryChanged;
            FusionStory.Composer.PropertyChanged -= StoryChanged;
        }
        if(Tilesets is not null)Tilesets.PropertyChanged-=Lighting_PropertyChanged;
        if (DropTables is not null) DropTables.PropertyChanged -= DropTablesChanged;
        if (Prismatic is not null) Prismatic.PropertyChanged -= PrismaticChanged;
        if (Appearance is not null) Appearance.PropertyChanged -= PrismaticChanged;
        Lighting?.CloseExternalSurfaces();
        if (Lighting is not null) Lighting.PropertyChanged -= Lighting_PropertyChanged;
        MapDrawing?.CloseExternalSurfaces();
        if (Collisions is not null) Collisions.PropertyChanged -= Lighting_PropertyChanged;
        if (Traversal is not null) Traversal.PropertyChanged -= Lighting_PropertyChanged;
        if(MapDrawing is not null)MapDrawing.PropertyChanged-=Lighting_PropertyChanged;
        if (EditSession is not null)
        {
            EditSession.PropertyChanged -= EditSession_PropertyChanged;
        }
        if (FusionAudio is not null)
        {
            FusionAudio.PropertyChanged -= FusionAudio_PropertyChanged;
        }
        if (FusionBossEditSession is not null)
        {
            FusionBossEditSession.PropertyChanged -= FusionBossEditSession_PropertyChanged;
        }
        FusionBoss?.CloseExternalSurfaces();
        FusionStory?.Dispose();
        FusionSkill?.Dispose();
        FusionEnemy?.Dispose();
        if (Classes is not null) Classes.PropertyChanged -= Lighting_PropertyChanged;
        Classes?.Dispose();
    }

    private void StoryChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(Header));
    }

    private void EditSession_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DocumentEditSession.IsDirty))
        {
            OnPropertyChanged(nameof(IsDirty));
            OnPropertyChanged(nameof(Header));
        }

        if (args.PropertyName == nameof(DocumentEditSession.CanUndo))
        {
            OnPropertyChanged(nameof(CanUndo));
        }

        if (args.PropertyName == nameof(DocumentEditSession.CanRedo))
        {
            OnPropertyChanged(nameof(CanRedo));
        }
    }

    private void FusionAudio_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(FusionAudioDocumentViewModel.IsDirty))
        {
            OnPropertyChanged(nameof(IsDirty));
            OnPropertyChanged(nameof(Header));
        }
    }

    private void Lighting_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(IsDirty)); OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo));
    }

    private void PrismaticChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(IsDirty)); OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo));
    }

    private void DropTablesChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(IsDirty)); OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo));
    }

    private void FusionBossEditSession_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(FusionBossEditSession.IsDirty))
        {
            OnPropertyChanged(nameof(IsDirty));
            OnPropertyChanged(nameof(Header));
        }
        if (args.PropertyName == nameof(FusionBossEditSession.CanUndo))
        {
            OnPropertyChanged(nameof(CanUndo));
        }
        if (args.PropertyName == nameof(FusionBossEditSession.CanRedo))
        {
            OnPropertyChanged(nameof(CanRedo));
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
