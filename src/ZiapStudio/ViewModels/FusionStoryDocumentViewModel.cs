using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Story;
using ZiapStudio.Core.Localization;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Integration.Remote;
using ZiapStudio.Services.Localization;
using ZiapStudio.Services.Fusion.Story;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.ViewModels;

public sealed class FusionStoryDocumentViewModel : INotifyPropertyChanged, IDisposable
{
    private StoryNavigationItem? _selectedSource;
    private StoryBlock? _selectedBlock;
    private IReadOnlyList<StoryBlock> _blocks = [];
    private readonly ZiapProject _project;
    private readonly StoryLocalizationAuthoringService _authoringService;
    private readonly Func<Task<FusionStoryWorkspaceDocument>> _reloadWorkspace;
    private StoryLocalizationAuthoringSession? _authoringSession;
    private CancellationTokenSource? _lockHeartbeatCancellation;
    private readonly ObservableCollection<StoryLocalizationFieldViewModel> _localizationFields = [];
    private bool _isAuthoringBusy;
    private string _authoringMessage = "Seleziona una reference master per modificare soltanto il leaf localizzato.";
    private bool _applyingMapContext;
    public MapContextEndpoint MapContext { get; } = new("story");
    public IReadOnlyList<StoryContextEvent> MapContextEvents { get; private set; } = [];
    public bool HasMapContext => MapContext.Current is not null;
    public bool CanOpenContextDrawing => HasMapContext && MapContext.AvailableTools.Contains("drawing");
    public bool CanOpenContextLighting => HasMapContext && MapContext.AvailableTools.Contains("lighting");
    public bool CanOpenContextCollisions => HasMapContext && MapContext.AvailableTools.Contains("collisions");
    public string MapContextSummary
    {
        get
        {
            if (MapContext.Current is not { } c) return "Seleziona una mappa o un evento per continuare negli altri strumenti.";
            var scenario = c["scenario"] as JsonObject;
            var count = ((scenario?["switches"] as JsonObject)?.Count ?? 0) + ((scenario?["variables"] as JsonObject)?.Count ?? 0);
            return $"Mappa #{c["mapId"]} · punto ({Math.Floor(MapContextCoordinator.Number(c,"focusX"))}, {Math.Floor(MapContextCoordinator.Number(c,"focusY"))}) · zoom {MapContextCoordinator.Number(c,"zoom")*100:0}%" +
                (count > 0 ? $" · {count} valori di scenario" : "") + (MapContextEvents.Count == 0 ? " · nessun evento nell’area" : "");
        }
    }

    public FusionStoryDocumentViewModel(
        FusionStoryWorkspaceDocument document,
        ZiapProject project,
        StoryLocalizationAuthoringService authoringService,
        StoryCompositionService compositionService,
        Func<Task<FusionStoryWorkspaceDocument>> reloadWorkspace)
    {
        Document = document;
        LocalizationFields = new ReadOnlyObservableCollection<StoryLocalizationFieldViewModel>(_localizationFields);
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _authoringService = authoringService ?? throw new ArgumentNullException(nameof(authoringService));
        _reloadWorkspace = reloadWorkspace ?? throw new ArgumentNullException(nameof(reloadWorkspace));
        Composer = new StoryComposerViewModel(
            _project,
            compositionService,
            ReloadWorkspaceAsync,
            () => _authoringSession?.Lock.AcquiredAt);
        Navigator = new StoryNavigatorViewModel(Document.Workspace);
        Navigator.LocationSelected += Navigator_LocationSelected;
        Navigator.PropertyChanged += ContextNavigatorChanged;
        MapContext.Received += ContextReceived;
        if (Navigator.SelectedPage is { } initialPage)
        {
            NavigateToLocation(initialPage.Location);
        }
        else if (Navigator.SelectedMap is { } initialMap)
        {
            MapContext.Publish(NewMapContext(initialMap.Map, Math.Max(.5, initialMap.Map.Width/2d), Math.Max(.5, initialMap.Map.Height/2d)));
            UpdateContextCard();
        }
        _ = Composer.LoadRecoveriesAsync();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public FusionStoryWorkspaceDocument Document { get; private set; }

    public StoryComposerViewModel Composer { get; }

    public StoryNavigatorViewModel Navigator { get; }

    public StoryNavigationItem? SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (value is null || !value.IsSelectable || ReferenceEquals(_selectedSource, value))
            {
                return;
            }
            _selectedSource = value;
            _blocks = value.Blocks.Select(ProjectBlockForAuthoring).ToArray();
            SelectedBlock = _blocks.FirstOrDefault();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Blocks));
            OnPropertyChanged(nameof(SelectedSourceTitle));
            OnPropertyChanged(nameof(SelectedSourceDetail));
            Composer.SetAnchor(value.Target, SelectedBlock);
        }
    }

    public IReadOnlyList<StoryBlock> Blocks => _blocks;

    public bool IsAuthoringBusy
    {
        get => _isAuthoringBusy;
        private set => SetProperty(ref _isAuthoringBusy, value);
    }

    public bool HasAuthoringSession => _authoringSession?.EditSession is not null;
    public bool IsDirty => _authoringSession?.EditSession?.IsDirty == true;

    public bool CanBeginEditing => StoryLocalizationAuthoringAvailability.CanBeginEditing(
        IsAuthoringBusy,
        SelectedBlock,
        _authoringSession);

    public bool CanSaveToStaging => !IsAuthoringBusy && _authoringSession?.EditSession?.IsDirty == true &&
        _authoringSession.State is not LocalizationAuthoringState.Conflict and
            not LocalizationAuthoringState.LockedByOther and not LocalizationAuthoringState.LocalOutOfSync;

    public bool CanUndoLocalization => !IsAuthoringBusy && _authoringSession?.EditSession?.CanUndo == true;

    public bool CanRedoLocalization => !IsAuthoringBusy && _authoringSession?.EditSession?.CanRedo == true;

    public bool CanDiscardLocalization => !IsAuthoringBusy && _authoringSession?.EditSession?.IsDirty == true;

    public bool CanRetryMirror => !IsAuthoringBusy &&
        _authoringSession?.State == LocalizationAuthoringState.LocalOutOfSync;

    public string AuthoringStateText => _authoringSession is null
        ? "IT MASTER · READ ONLY"
        : _authoringSession.State switch
        {
            LocalizationAuthoringState.Clean => _authoringSession.EditSession?.Snapshot.HasStaging == true
                ? "IT MASTER · STAGING" : "IT MASTER · PUBLISHED",
            LocalizationAuthoringState.LocalChanges => "IT MASTER · LOCAL CHANGES",
            LocalizationAuthoringState.Staging => "IT MASTER · STAGING",
            LocalizationAuthoringState.Conflict => "IT MASTER · CONFLICT",
            LocalizationAuthoringState.LocalOutOfSync => "IT MASTER · LOCAL OUT OF SYNC",
            LocalizationAuthoringState.LockedByOther => "IT MASTER · LOCKED BY OTHER USER",
            _ => "IT MASTER",
        };

    public string AuthoringMessage => _authoringMessage;

    /// <summary>
    /// Stable collection for the Inspector. Items are rebuilt only when the
    /// authoring context changes, never for an individual text edit.
    /// </summary>
    public ReadOnlyObservableCollection<StoryLocalizationFieldViewModel> LocalizationFields { get; }

    public StoryBlock? SelectedBlock
    {
        get => _selectedBlock;
        set
        {
            if (ReferenceEquals(_selectedBlock, value))
            {
                return;
            }
            _selectedBlock = value;
            RebuildLocalizationFields();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedBlockDetails));
            OnPropertyChanged(nameof(SelectedBlockRawCommands));
            NotifyAuthoringPropertiesChanged();
            Composer.SetAnchor(SelectedSource?.Target, value);
        }
    }

    public IReadOnlyList<string> SelectedBlockDetails => SelectedBlock?.Details ?? [];

    public IReadOnlyList<StoryRawCommand> SelectedBlockRawCommands => SelectedBlock?.SourceCommands ?? [];

    public string SelectedSourceTitle => SelectedSource?.Title ?? "Seleziona una page o un Common Event";

    public string SelectedSourceDetail => SelectedSource?.Context ?? "La timeline è read-only.";

    public string WorkspaceStatusText => Document.ErrorCount > 0
        ? $"{Document.ErrorCount} errori · {Document.WarningCount} avvisi"
        : $"{Document.PageCount} page · {Document.BlockCount} blocchi · authoring localizzazione";


    public async Task BeginEditingAsync()
    {
        var origin = IsNarrativeMasterEditable(SelectedBlock)
            ? SelectedBlock!.LocalizationOrigins.FirstOrDefault(IsMasterEditable)
            : null;
        if (origin is null)
        {
            _authoringMessage = "Il blocco non contiene una reference Localization master modificabile.";
            NotifyAuthoringPropertiesChanged();
            return;
        }
        if (_authoringSession?.EditSession?.IsDirty == true && !IsSameFile(origin, _authoringSession.Origin))
        {
            _authoringMessage = "Salva o scarta le modifiche locali prima di passare a un altro file Localization.";
            NotifyAuthoringPropertiesChanged();
            return;
        }
        if (_authoringSession?.EditSession is not null && IsSameFile(origin, _authoringSession.Origin))
        {
            _authoringMessage = "Editing master già attivo per questo file Localization.";
            NotifyAuthoringPropertiesChanged();
            return;
        }

        IsAuthoringBusy = true;
        try
        {
            if (_authoringSession is not null)
            {
                await ReleaseAsync();
            }
            _authoringSession = await _authoringService.BeginAsync(_project, origin);
            if (_authoringSession.EditSession is null)
            {
                RebuildLocalizationFields();
                _authoringMessage = $"In modifica da {_authoringSession.Lock.Owner ?? "un altro utente"}.";
                return;
            }
            _authoringSession.EditSession.PropertyChanged += EditSession_PropertyChanged;
            StartLockHeartbeat();
            _authoringMessage = "Editing · lock acquired. Le modifiche restano locali finché non salvi nello staging.";
            RefreshStoryProjection();
        }
        catch (RemoteLocalizationAuthoringException exception)
        {
            _authoringMessage = exception.Failure switch
            {
                RemoteLocalizationAuthoringFailure.Unauthorized => "Accedi con myZenkai per modificare lo staging.",
                RemoteLocalizationAuthoringFailure.Network => "Network error: impossibile acquisire il lock.",
                _ => exception.Message,
            };
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _authoringMessage = exception.Message;
        }
        finally
        {
            IsAuthoringBusy = false;
            NotifyAuthoringPropertiesChanged();
        }
    }

    public async Task SaveToStagingAsync()
    {
        if (_authoringSession?.EditSession is null)
        {
            return;
        }
        IsAuthoringBusy = true;
        try
        {
            var result = await _authoringService.SaveAsync(_project, _authoringSession);
            _authoringMessage = result.LocalMirrorSynchronized
                ? "Remote staging saved · local mirror synchronized."
                : result.Message ?? "Nessuna modifica locale da inviare.";
            RefreshStoryProjection();
        }
        catch (RemoteLocalizationAuthoringException exception)
        {
            _authoringMessage = exception.Failure == RemoteLocalizationAuthoringFailure.Network
                ? "Network error: il salvataggio nello staging non è stato confermato."
                : exception.Message;
        }
        finally
        {
            IsAuthoringBusy = false;
            NotifyAuthoringPropertiesChanged();
        }
    }

    public void UndoLocalization()
    {
        if (_authoringSession?.EditSession?.Undo() == true)
        {
            _authoringSession.State = LocalizationAuthoringState.LocalChanges;
            RefreshStoryProjection();
        }
    }

    public void RedoLocalization()
    {
        if (_authoringSession?.EditSession?.Redo() == true)
        {
            _authoringSession.State = LocalizationAuthoringState.LocalChanges;
            RefreshStoryProjection();
        }
    }

    public void DiscardLocalization()
    {
        if (_authoringSession?.EditSession is null)
        {
            return;
        }
        _authoringSession.EditSession.Discard();
        _authoringSession.State = _authoringSession.EditSession.Snapshot.HasStaging
            ? LocalizationAuthoringState.Staging : LocalizationAuthoringState.Clean;
        _authoringMessage = "Modifiche locali scartate; lo staging remoto non è stato modificato.";
        RefreshStoryProjection();
    }

    public async Task RetryMirrorAsync()
    {
        if (_authoringSession is null)
        {
            return;
        }
        IsAuthoringBusy = true;
        try
        {
            var result = await _authoringService.RetryMirrorAsync(_project, _authoringSession);
            _authoringMessage = result.LocalMirrorSynchronized
                ? "Local mirror synchronized con lo staging remoto."
                : result.Message ?? "Mirror locale ancora non sincronizzabile.";
            RefreshStoryProjection();
        }
        finally
        {
            IsAuthoringBusy = false;
            NotifyAuthoringPropertiesChanged();
        }
    }

    public async Task ReleaseAsync()
    {
        StopLockHeartbeat();
        var session = _authoringSession;
        if (session?.EditSession is not null)
        {
            session.EditSession.PropertyChanged -= EditSession_PropertyChanged;
            try
            {
                await _authoringService.ReleaseAsync(_project, session);
            }
            catch (Exception exception) when (exception is RemoteLocalizationAuthoringException or IOException)
            {
                // Lock expiration is deliberately the fallback for an interrupted close/project change.
            }
        }
        _authoringSession = null;
        RebuildLocalizationFields();
        NotifyAuthoringPropertiesChanged();
    }

    public void Dispose()
    {
        StopLockHeartbeat();
        Navigator.LocationSelected -= Navigator_LocationSelected;
        Navigator.PropertyChanged -= ContextNavigatorChanged;
        MapContext.Received -= ContextReceived;
        Navigator.Dispose();
        if (_authoringSession?.EditSession is { } editSession)
        {
            editSession.PropertyChanged -= EditSession_PropertyChanged;
        }
        // The window close path cannot await IDisposable. The API itself treats release as best effort.
        if (_authoringSession is { EditSession: not null } session)
        {
            _ = _authoringService.ReleaseAsync(_project, session);
        }
    }

    private void SetLocalizationFieldValue(LocalizationReferenceOrigin origin, string value)
    {
        if (_authoringSession?.State is LocalizationAuthoringState.Conflict or
            LocalizationAuthoringState.LockedByOther or LocalizationAuthoringState.LocalOutOfSync)
        {
            return;
        }
        if (_authoringSession?.EditSession?.SetValue(origin, value) == true)
        {
            _authoringSession.State = LocalizationAuthoringState.LocalChanges;
            // Keeping the field VM and block identity stable preserves the
            // WinUI TextBox instance, focus and caret while the user types.
            NotifyAuthoringEditStateChanged();
        }
    }

    private void EditSession_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        // LocalizationEditSession emits IsDirty, CanUndo, CanRedo and ChangeSet
        // together. IsDirty is the single authoritative notification needed by
        // these command states; rebuilding fields here would replace a focused
        // TextBox for every character.
        if (args.PropertyName == nameof(LocalizationEditSession.IsDirty))
        {
            NotifyAuthoringEditStateChanged();
        }
    }

    private void StartLockHeartbeat()
    {
        StopLockHeartbeat();
        _lockHeartbeatCancellation = new CancellationTokenSource();
        _ = RenewLockLoopAsync(_lockHeartbeatCancellation.Token);
    }

    private async Task RenewLockLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (_authoringSession is not { EditSession: not null } session)
                {
                    return;
                }
                try
                {
                    session.UpdateLock(await _authoringService.RenewAsync(_project, session, cancellationToken));
                    NotifyAuthoringPropertiesChanged();
                }
                catch (RemoteLocalizationAuthoringException exception)
                {
                    session.State = exception.Failure == RemoteLocalizationAuthoringFailure.LockedByOther
                        ? LocalizationAuthoringState.LockedByOther
                        : LocalizationAuthoringState.Conflict;
                    _authoringMessage = "Lock perso o non rinnovabile: salva è bloccato finché non ricarichi la base.";
                    NotifyAuthoringPropertiesChanged();
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void StopLockHeartbeat()
    {
        _lockHeartbeatCancellation?.Cancel();
        _lockHeartbeatCancellation?.Dispose();
        _lockHeartbeatCancellation = null;
    }

    private void RefreshStoryProjection()
    {
        (int Start, int End)? selectedLocation = _selectedBlock is null
            ? null
            : (Start: _selectedBlock.CommandStartIndex, End: _selectedBlock.CommandEndIndex);
        _blocks = SelectedSource?.Blocks.Select(ProjectBlockForAuthoring).ToArray() ?? [];
        if (selectedLocation is not null)
        {
            _selectedBlock = _blocks.FirstOrDefault(block =>
                block.CommandStartIndex == selectedLocation.Value.Start && block.CommandEndIndex == selectedLocation.Value.End) ??
                _blocks.FirstOrDefault();
        }
        RebuildLocalizationFields();
        OnPropertyChanged(nameof(Blocks));
        OnPropertyChanged(nameof(SelectedBlock));
        OnPropertyChanged(nameof(SelectedBlockDetails));
        OnPropertyChanged(nameof(SelectedBlockRawCommands));
        NotifyAuthoringPropertiesChanged();
        // The index follows the same working localization overlay used by the
        // timeline. Rebuilding is debounced by the navigator.
        Navigator.RefreshSearchIndex(ProjectBlockForAuthoring);
    }

    private async Task ReloadWorkspaceAsync()
    {
        var previousLocation = GetCurrentLocation();
        Document = await _reloadWorkspace();
        Navigator.Reload(Document.Workspace, previousLocation);
        OnPropertyChanged(nameof(Document));
        OnPropertyChanged(nameof(WorkspaceStatusText));
        RefreshStoryProjection();
    }

    private void Navigator_LocationSelected(object? sender, StoryLocation location) => NavigateToLocation(location);

    private void ContextNavigatorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_applyingMapContext || e.PropertyName != nameof(StoryNavigatorViewModel.SelectedMap) || Navigator.SelectedMap is not { } selected) return;
        if (MapContext.Current?["mapId"]?.GetValue<int>() == selected.Map.Id) return;
        var saved = MapContext.GetMapContext?.Invoke(selected.Map.Id);
        if (saved is not null) MapContext.Publish(saved);
        else MapContext.Publish(NewMapContext(selected.Map, Math.Max(.5, selected.Map.Width / 2d), Math.Max(.5, selected.Map.Height / 2d)));
        UpdateContextCard();
    }
    private static JsonObject NewMapContext(StoryMap map, double x, double y) => new()
    { ["schema"] = MapContextCoordinator.Schema, ["mapId"] = map.Id, ["centerX"] = x, ["centerY"] = y, ["focusX"] = x, ["focusY"] = y, ["zoom"] = 1 };
    private void ContextReceived(object? sender, EventArgs e)
    {
        if (MapContext.Current is not { } context) return;
        var mapId = context["mapId"]!.GetValue<int>(); var map = Document.Workspace.Maps.FirstOrDefault(m => m.Id == mapId); if (map is null) return;
        _applyingMapContext = true;
        try
        {
            Navigator.Navigate(StoryLocation.ForMap(mapId));
            var id = context["selection"]?["eventId"]?.GetValue<int>();
            var selected = map.Events.FirstOrDefault(evt => evt.Id == id);
            var nearby = ContextEvents(map, context).ToArray();
            if (id is null && selected is null && nearby.Length == 1) selected = map.Events.First(evt => evt.Id == nearby[0].Id);
            if (selected is not null)
            {
                var page = selected.Pages.FirstOrDefault(p => p.Number == context["selection"]?["page"]?.GetValue<int>()) ?? selected.Pages.FirstOrDefault();
                if (page is not null)
                {
                    Navigator.Navigate(StoryLocation.ForPage(mapId, selected.Id, page.Number));
                    var observed=context.DeepClone().AsObject();observed["selection"]??=new JsonObject();observed["selection"]!["eventId"]=selected.Id;observed["selection"]!["page"]=page.Number;MapContext.Publish(observed);
                }
            }
            else
            {
                Navigator.ClearEventSelection();
                SelectedSource = StoryNavigationItem.Source(map.DisplayName, 0, "Contesto condiviso: scegli uno degli eventi nell’area o nel navigatore.", [], null);
            }
            if (context["selection"]?["commonEventId"] is { } common && Document.Workspace.CommonEvents.Any(c => c.Id == common.GetValue<int>())) Navigator.Navigate(StoryLocation.ForCommonEvent(common.GetValue<int>()));
        }
        finally { _applyingMapContext = false; UpdateContextCard(); }
    }
    private static IEnumerable<StoryContextEvent> ContextEvents(StoryMap map, JsonObject context)
    {
        var area = context["selection"]?["area"] as JsonObject; var fx = MapContextCoordinator.Number(context,"focusX"); var fy = MapContextCoordinator.Number(context,"focusY");
        return map.Events.Where(evt => area is not null
            ? evt.X >= MapContextCoordinator.Number(area,"x") && evt.Y >= MapContextCoordinator.Number(area,"y") && evt.X < MapContextCoordinator.Number(area,"x") + MapContextCoordinator.Number(area,"width") && evt.Y < MapContextCoordinator.Number(area,"y") + MapContextCoordinator.Number(area,"height")
            : Math.Abs(evt.X + .5 - fx) + Math.Abs(evt.Y + .5 - fy) <= 2).Take(12).Select(evt => new StoryContextEvent(evt.Id, $"#{evt.Id} · {evt.Name}"));
    }
    private void UpdateContextCard()
    {
        MapContextEvents = MapContext.Current is { } c && Document.Workspace.Maps.FirstOrDefault(m => m.Id == c["mapId"]!.GetValue<int>()) is { } map ? ContextEvents(map,c).ToArray() : [];
        OnPropertyChanged(nameof(MapContextEvents)); OnPropertyChanged(nameof(MapContextSummary)); OnPropertyChanged(nameof(HasMapContext));
        OnPropertyChanged(nameof(CanOpenContextDrawing)); OnPropertyChanged(nameof(CanOpenContextLighting)); OnPropertyChanged(nameof(CanOpenContextCollisions));
    }
    public void SelectContextEvent(int id)
    {
        if (MapContext.Current is not { } c) return;
        var evt = Document.Workspace.Maps.FirstOrDefault(m => m.Id == c["mapId"]!.GetValue<int>())?.Events.FirstOrDefault(e => e.Id == id);
        if (evt?.Pages.FirstOrDefault() is { } page) Navigator.Navigate(StoryLocation.ForPage(c["mapId"]!.GetValue<int>(),id,page.Number));
    }
    private void PublishStoryLocation(StoryLocation location)
    {
        if (_applyingMapContext) return;
        if (location.SourceKind == StoryLocationSourceKind.CommonEvent)
        {
            if (MapContext.Current is { } current) { var copy=current.DeepClone().AsObject();copy["selection"]??=new JsonObject();copy["selection"]!["commonEventId"]=location.EventId;MapContext.Publish(copy);UpdateContextCard(); }
            return;
        }
        var map = Document.Workspace.Maps.FirstOrDefault(m => m.Id == location.MapId);var evt=map?.Events.FirstOrDefault(e=>e.Id==location.EventId);if(map is null||evt is null)return;
        var currentContext=MapContext.Current;var same=currentContext?["mapId"]?.GetValue<int>()==map.Id;
        var context=same?currentContext!.DeepClone().AsObject():MapContext.GetMapContext?.Invoke(map.Id)??NewMapContext(map,evt.X+.5,evt.Y+.5);
        if(context["selection"]?["eventId"]?.GetValue<int>()!=evt.Id){context["centerX"]=evt.X+.5;context["centerY"]=evt.Y+.5;context["focusX"]=evt.X+.5;context["focusY"]=evt.Y+.5;context["selection"]=new JsonObject();}
        context["selection"]??=new JsonObject();context["selection"]!["eventId"]=evt.Id;context["selection"]!["page"]=location.PageNumber??1;
        context["selection"]!.AsObject().Remove("commonEventId");MapContext.Publish(context);UpdateContextCard();
    }

    public async Task NavigateToAsync(Uri target)
    {
        var parts = target.AbsolutePath.Trim('/').Split('/');
        StoryLocation? location = null;
        if (parts.Length == 4 && parts[0] == "common" && parts[2] == "command" && int.TryParse(parts[1], out var common) && int.TryParse(parts[3], out var command))
            location = new StoryLocation { SourceKind = StoryLocationSourceKind.CommonEvent, EventId = common, CommandStartIndex = command, CommandEndIndex = command };
        else if (parts.Length == 8 && parts[0] == "map" && parts[2] == "event" && parts[4] == "page" && parts[6] == "command" &&
            int.TryParse(parts[1], out var map) && int.TryParse(parts[3], out var evt) && int.TryParse(parts[5], out var page) && int.TryParse(parts[7], out var index))
            location = new StoryLocation { SourceKind = StoryLocationSourceKind.Map, MapId = map, EventId = evt, PageNumber = page, CommandStartIndex = index, CommandEndIndex = index };
        if (location is null) return;
        await ReloadWorkspaceAsync();
        Navigator.Navigate(location);
    }

    private void NavigateToLocation(StoryLocation location)
    {
        PublishStoryLocation(location);
        if (location.SourceKind == StoryLocationSourceKind.CommonEvent)
        {
            var commonEvent = Document.Workspace.CommonEvents.FirstOrDefault(@event => @event.Id == location.EventId);
            if (commonEvent is null)
            {
                return;
            }
            SelectedSource = StoryNavigationItem.Source(
                commonEvent.DisplayName,
                0,
                $"Common Event · Trigger {commonEvent.Trigger} · Switch {commonEvent.SwitchId}",
                commonEvent.Blocks,
                commonEvent.CommandListTarget);
            SelectBlockAt(location, commonEvent.Blocks);
            return;
        }

        var map = Document.Workspace.Maps.FirstOrDefault(candidate => candidate.Id == location.MapId);
        var @event = map?.Events.FirstOrDefault(candidate => candidate.Id == location.EventId);
        var page = @event?.Pages.FirstOrDefault(candidate => candidate.Number == location.PageNumber);
        if (map is null || @event is null || page is null)
        {
            return;
        }
        SelectedSource = StoryNavigationItem.Source(
            page.DisplayName,
            0,
            $"{map.DisplayName} › Event {@event.Id} {@event.Name} › {page.ConditionsSummary}",
            page.Blocks,
            page.CommandListTarget);
        SelectBlockAt(location, page.Blocks);
    }

    private void SelectBlockAt(StoryLocation location, IReadOnlyList<StoryBlock> blocks)
    {
        if (blocks.Count == 0 || location.CommandStartIndex is null)
        {
            return;
        }
        var block = blocks.FirstOrDefault(candidate =>
                        candidate.CommandStartIndex == location.CommandStartIndex &&
                        candidate.CommandEndIndex == location.CommandEndIndex) ??
                    blocks.OrderBy(candidate => Math.Abs(candidate.CommandStartIndex - location.CommandStartIndex.Value))
                        .ThenBy(candidate => candidate.CommandStartIndex)
                        .First();
        SelectedBlock = Blocks.FirstOrDefault(candidate =>
                            candidate.CommandStartIndex == block.CommandStartIndex &&
                            candidate.CommandEndIndex == block.CommandEndIndex) ??
                        ProjectBlockForAuthoring(block);
    }

    private StoryLocation? GetCurrentLocation()
    {
        var target = SelectedSource?.Target;
        if (target is null)
        {
            return null;
        }
        if (target.Kind == StoryCommandListKind.CommonEvent)
        {
            return StoryLocation.ForCommonEvent(target.EventId, SelectedBlock);
        }
        if (target.MapId is not { } mapId || target.PageNumber is not { } pageNumber)
        {
            return null;
        }
        return SelectedBlock is null
            ? StoryLocation.ForPage(mapId, target.EventId, pageNumber)
            : StoryLocation.ForBlock(mapId, target.EventId, pageNumber, SelectedBlock);
    }

    private void NotifyAuthoringPropertiesChanged()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(HasAuthoringSession));
        OnPropertyChanged(nameof(CanBeginEditing));
        OnPropertyChanged(nameof(CanSaveToStaging));
        OnPropertyChanged(nameof(CanUndoLocalization));
        OnPropertyChanged(nameof(CanRedoLocalization));
        OnPropertyChanged(nameof(CanDiscardLocalization));
        OnPropertyChanged(nameof(CanRetryMirror));
        OnPropertyChanged(nameof(AuthoringStateText));
        OnPropertyChanged(nameof(AuthoringMessage));
    }

    private void NotifyAuthoringEditStateChanged()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSaveToStaging));
        OnPropertyChanged(nameof(CanUndoLocalization));
        OnPropertyChanged(nameof(CanRedoLocalization));
        OnPropertyChanged(nameof(CanDiscardLocalization));
        OnPropertyChanged(nameof(AuthoringStateText));
    }

    private void RebuildLocalizationFields()
    {
        _localizationFields.Clear();
        var selectedBlock = SelectedBlock;
        var authoringSession = _authoringSession;
        if (!IsNarrativeMasterEditable(selectedBlock) || authoringSession?.EditSession is not { } editSession)
        {
            return;
        }

        foreach (var (origin, index) in selectedBlock!.LocalizationOrigins
                     .Where(origin => IsSameFile(origin, authoringSession.Origin) && editSession.CanEdit(origin))
                     .Select((origin, index) => (origin, index)))
        {
            _localizationFields.Add(new StoryLocalizationFieldViewModel(
                GetFieldLabel(selectedBlock, index, origin),
                origin,
                editSession.TryGetValue(origin, out var value) ? value : string.Empty,
                SetLocalizationFieldValue,
                authoringSession.State is LocalizationAuthoringState.Conflict or
                    LocalizationAuthoringState.LockedByOther or
                    LocalizationAuthoringState.LocalOutOfSync));
        }
    }

    private static bool IsSameFile(LocalizationReferenceOrigin left, LocalizationReferenceOrigin right) =>
        left.Locale.Equals(right.Locale, StringComparison.OrdinalIgnoreCase) &&
        left.SourceFile.Equals(right.SourceFile, StringComparison.OrdinalIgnoreCase);

    private StoryBlock ProjectBlockForAuthoring(StoryBlock block)
    {
        if (_authoringSession?.EditSession is not { } editSession)
        {
            return block;
        }
        var title = block.Title;
        var displayText = block.DisplayText;
        foreach (var origin in block.LocalizationOrigins.Where(origin =>
                     IsSameFile(origin, _authoringSession.Origin) &&
                     origin.ResolvedValue is not null &&
                     editSession.TryGetValue(origin, out _)))
        {
            if (!editSession.TryGetValue(origin, out var currentValue) ||
                string.Equals(origin.ResolvedValue, currentValue, StringComparison.Ordinal))
            {
                continue;
            }
            title = title.Replace(origin.ResolvedValue!, currentValue, StringComparison.Ordinal);
            displayText = displayText.Replace(origin.ResolvedValue!, currentValue, StringComparison.Ordinal);
        }
        return block with {Title = title, DisplayText = displayText};
    }

    private static bool IsNarrativeMasterEditable(StoryBlock? block) =>
        block?.Kind is StoryBlockKind.Dialogue or StoryBlockKind.Choices;

    private static bool IsMasterEditable(LocalizationReferenceOrigin origin) =>
        origin.Locale.Equals(LocalizationService.DefaultLocale, StringComparison.OrdinalIgnoreCase) &&
        origin.Segments.Count > 0;

    private static string GetFieldLabel(StoryBlock block, int index, LocalizationReferenceOrigin origin) =>
        block.Kind == StoryBlockKind.Dialogue && index == 0 ? "Speaker" :
        block.Kind == StoryBlockKind.Dialogue && index == 1 ? "Text" :
        $"Localized value · {origin.Path}";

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
}

public sealed class StoryLocalizationFieldViewModel : INotifyPropertyChanged
{
    private readonly Action<LocalizationReferenceOrigin, string> _setValue;
    private string _value;

    public StoryLocalizationFieldViewModel(
        string label,
        LocalizationReferenceOrigin origin,
        string value,
        Action<LocalizationReferenceOrigin, string> setValue,
        bool isReadOnly)
    {
        Label = label;
        Origin = origin;
        _value = value;
        _setValue = setValue;
        IsReadOnly = isReadOnly;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Label { get; }
    public LocalizationReferenceOrigin Origin { get; }
    public string Path => $"{Origin.SourceFile} · {Origin.Path}";
    public bool IsReadOnly { get; }

    public string Value
    {
        get => _value;
        set
        {
            value ??= string.Empty;
            if (string.Equals(_value, value, StringComparison.Ordinal))
            {
                return;
            }
            _setValue(Origin, value);
            _value = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
        }
    }
}

public sealed record StoryNavigationItem
{
    public required string Title { get; init; }
    public required int Depth { get; init; }
    public string Context { get; init; } = string.Empty;
    public IReadOnlyList<StoryBlock> Blocks { get; init; } = [];
    public StoryCommandListTarget? Target { get; init; }
    public bool IsSelectable { get; init; }

    public string DisplayTitle => string.Concat(Enumerable.Repeat("   ", Depth)) + Title;
    public string KindText => IsSelectable ? "Timeline" : "";

    public static StoryNavigationItem Group(string title, int depth, string? context = null) => new()
    {
        Title = title,
        Depth = depth,
        Context = context ?? string.Empty,
    };

    public static StoryNavigationItem Source(
        string title,
        int depth,
        string context,
        IReadOnlyList<StoryBlock> blocks,
        StoryCommandListTarget? target) => new()
    {
        Title = title,
        Depth = depth,
        Context = context,
        Blocks = blocks,
        Target = target,
        IsSelectable = true,
    };
}

public sealed record StoryContextEvent(int Id, string DisplayName);
