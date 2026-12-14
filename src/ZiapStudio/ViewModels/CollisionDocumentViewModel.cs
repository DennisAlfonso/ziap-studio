using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services.Collisions;
using System.ComponentModel;
using ZiapStudio.Services.Editing;

namespace ZiapStudio.ViewModels;

public sealed class CollisionDocumentViewModel(CollisionWorkspaceDocument document, CollisionWorkspaceService service) : INotifyPropertyChanged
{
    private Task<CollisionDraftSession>? _draftTask;
    private CollisionDraftSession? _draft;
    private CollisionMapData? _map;
    private int _loadId;
    private CollisionRevalidationPlan? _review;
    public event PropertyChangedEventHandler? PropertyChanged;
    public CollisionWorkspaceDocument Document { get; private set; } = document;
    public MapContextEndpoint MapContext { get; } = new("collisions");
    public JsonObject? ViewState { get; set; }
    public JsonObject? RuntimeSnapshot { get; set; }
    public bool IsDirty => _draft?.IsDirty == true;
    public bool CanUndo => _draft?.CanUndo(_map?.MapId ?? 0) == true;
    public bool CanRedo => _draft?.CanRedo(_map?.MapId ?? 0) == true;
    public Func<Task<DocumentSaveResult?>>? SaveHandler { get; set; }
    public async Task<CollisionMapData> LoadMapAsync(int mapId)
    {
        var load = ++_loadId;
        _draft = await (_draftTask ??= service.LoadDraftAsync(Document));
        var map = await service.LoadMapAsync(Document, mapId);
        if (load == _loadId) { _map = map; Changed(); }
        return map;
    }
    public object EditingState()
    {
        string? error = _draft?.IdentityError;
        if (_map is not null && _draft?.Map(_map.MapId) is { } local)
            try { CollisionDraftSession.ValidateIdentity(local, _map); } catch (InvalidOperationException e) { error = e.Message; }
        return new { mapId = _map?.MapId ?? 0, map = _draft?.Map(_map?.MapId ?? 0), revision = _draft?.Revision ?? 0,
            actors = _draft?.Working["actors"], dirty = IsDirty, canUndo = CanUndo, canRedo = CanRedo, saving = _draft?.IsSaving == true,
            runtimeInstalled = Document.Plugins.Any(p => p.Active && p.Exists && p.Name.EndsWith("/ZDP_FusionCollisions", StringComparison.OrdinalIgnoreCase)),
            published = _draft?.IsPublished == true, error };
    }
    public async Task<ZiapStudio.Services.Maps.MapPlaytestScene> PlaytestSceneAsync(int id)
    {
        if (_draft is null || _map is null || id != _map.MapId || _draft.IsSaving) throw new InvalidOperationException("Attendi il completamento delle modifiche alla mappa.");
        if (_draft.IdentityError is not null) throw new InvalidOperationException(_draft.IdentityError);
        static string Hash(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        foreach (var (relative, expected) in new[] { ("data/Tilesets.json", _draft.TilesetsHash), ("data/System.json", _draft.Working["sourceSystemHash"]!.GetValue<string>()), ("js/plugins.js", Document.RegistryHash) })
            if (Hash(await File.ReadAllBytesAsync(Path.Combine(Document.ProjectPath, relative))) != expected) throw new InvalidOperationException("Configurazione cambiata fuori da Studio. Rivalida Collisioni prima della prova.");
        foreach (var plugin in Document.Plugins.Where(p => p.Active && p.Exists))
            if (Hash(await File.ReadAllBytesAsync(Path.Combine(Document.ProjectPath, plugin.SourcePath))) != plugin.Hash) throw new InvalidOperationException("Plugin cambiati fuori da Studio. Rivalida Collisioni prima della prova.");
        var current = await service.LoadMapAsync(Document, id);
        foreach (var (key, node) in _draft.Working["maps"]!.AsObject())
            CollisionDraftSession.ValidateIdentity(node!.AsObject(), await service.LoadMapAsync(Document, int.Parse(key)));
        return new(id, current.Map.DeepClone().AsObject(), Collisions: JsonNode.Parse(CollisionRuntimeService.Compile(_draft.Working, "playtest"))!.AsObject());
    }
    public void Apply(int mapId, int tilesetId, int tw, int th, JsonObject variant, int revision)
    {
        if (_map is null || _draft is null || _map.MapId != mapId) throw new InvalidOperationException("Mappa non corrente.");
        // Tile dimensions and tileset identity are host-validated, rather than trusted from the renderer.
        var system = JsonNode.Parse(File.ReadAllText(Path.Combine(Document.ProjectPath, "data", "System.json")))!;
        var actualTw = system["tileSize"]?.GetValue<int>() ?? 48;
        var tilesets = JsonNode.Parse(File.ReadAllText(Path.Combine(Document.ProjectPath, "data", "Tilesets.json")))!.AsArray();
        if (tw != actualTw || th != actualTw || tilesetId <= 0 || tilesetId >= tilesets.Count || tilesets[tilesetId] is null)
            throw new InvalidOperationException("Tileset o dimensione tile non validi.");
        _draft.Apply(_map, tilesetId, tw, th, variant, revision); Changed();
    }
    public bool Undo() { var result = _draft?.Undo(_map?.MapId ?? 0) == true; if (result) Changed(); return result; }
    public void ApplyActor(int actorId, JsonObject? profile, int revision)
    {
        if (_draft is null) throw new InvalidOperationException("Carica prima una mappa.");
        var actors = JsonNode.Parse(File.ReadAllText(Path.Combine(Document.ProjectPath,"data","Actors.json")))!.AsArray();
        if (actorId < 1 || actorId >= actors.Count || actors[actorId] is null) throw new InvalidOperationException("Attore non disponibile.");
        _draft.ApplyActor(actorId,profile,revision); Changed();
    }
    public bool Redo() { var result = _draft?.Redo(_map?.MapId ?? 0) == true; if (result) Changed(); return result; }
    public async Task<DocumentSaveResult?> SaveFromUiAsync() => SaveHandler is not null ? await SaveHandler() : await SaveAsync();
    public async Task<DocumentSaveResult> SaveAsync()
    {
        if (_draft is null) return new() { Status = DocumentSaveStatus.NoChanges };
        var task = service.SaveDraftAsync(Document, _draft); Changed();
        try { return await task; } finally { Changed(); }
    }
    public async Task<DocumentSaveResult?> PublishFromUiAsync()
    {
        if (_draft is null) return null;
        if (IsDirty)
        {
            var saved = await SaveFromUiAsync();
            if (saved?.Status is not (DocumentSaveStatus.Saved or DocumentSaveStatus.NoChanges)) return saved;
        }
        var task = service.PublishDraftAsync(Document, _draft); Changed();
        try { return await task; } finally { Changed(); }
    }
    public async Task<object> ReviewSourcesAsync(bool allMaps, bool archiveInvalid)
    {
        if (_draft is null) throw new InvalidOperationException("Carica prima una mappa.");
        _review = await service.ReviewSourcesAsync(Document, _draft, allMaps ? null : _map?.MapId, archiveInvalid);
        return new { token = _review.Token, changes = _review.Changes, archivedItems = _review.ArchivedItems };
    }
    public async Task<string> CommitRevalidationAsync(string token)
    {
        if (_draft is null || _review is null || _review.Token != token) throw new InvalidOperationException("Confronto scaduto: ripeti.");
        var plan = _review; _review = null;
        var backup = await service.CommitRevalidationAsync(_draft, plan);
        Document = plan.Workspace; RuntimeSnapshot = null;
        if (_map is not null && Document.Maps.Any(m => m.Id == _map.MapId && m.Exists)) _map = await service.LoadMapAsync(Document, _map.MapId);
        Changed(); return backup;
    }
    public async Task<string> ExportDraftAsync() => _draft is null ? throw new InvalidOperationException("Carica prima una mappa.") : await service.ExportDraftAsync(Document, _draft);
    public async Task<string> RestoreDraftAsync(JsonObject recovery)
    {
        if (_draft is null) throw new InvalidOperationException("Carica prima una mappa.");
        var backup = await service.RestoreDraftAsync(Document, _draft, recovery); _review = null; Changed(); return backup;
    }
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
