using System.ComponentModel;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Maps;
using ZiapStudio.Services.Traversal;

namespace ZiapStudio.ViewModels;

public sealed class TraversalDocumentViewModel : INotifyPropertyChanged
{
    private readonly TraversalWorkspaceService _service;
    private readonly Stack<(string Map, JsonNode? Before, JsonNode? After)> _undo = new(), _redo = new();
    private JsonObject _working;
    private string _saved;
    private string? _hash;
    private bool _saving;

    public TraversalDocumentViewModel(TraversalWorkspaceDocument document, TraversalWorkspaceService service)
    {
        Document = document; _service = service; _hash = document.ContentHash;
        _working = document.Root.DeepClone().AsObject(); _saved = _working.ToJsonString(); _mapList = document.Maps;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public TraversalWorkspaceDocument Document { get; }
    /// <summary>Le mappe del progetto, con la nota aggiornata quando la si accende da qui.</summary>
    public IReadOnlyList<TraversalMapInfo> MapList => _mapList;
    private IReadOnlyList<TraversalMapInfo> _mapList;
    public async Task EnableMapAsync(int mapId)
    {
        await _service.EnableMapAsync(Document, mapId);
        _mapList = _mapList.Select(m => m.Id == mapId ? m with { Enabled = true } : m).ToList();
    }
    public JsonObject? ViewState { get; set; }
    public MapContextEndpoint MapContext { get; } = new("traversal");
    /// <summary>La mappa così com'è nella scheda Disegno aperta, anche se non ancora salvata.</summary>
    public Func<int, JsonObject?>? OpenDrawing { get; set; }
    public async Task<JsonObject?> DrawingAsync(int mapId) => OpenDrawing?.Invoke(mapId) ?? await _service.DrawingAsync(Document, mapId);
    public bool IsDirty => _working.ToJsonString() != _saved;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public Func<Task<DocumentSaveResult?>>? SaveHandler { get; set; }

    private JsonObject Maps => _working["maps"]!.AsObject();
    public JsonNode? Entry(int mapId) => Maps[mapId.ToString()]?.DeepClone();
    public Task<JsonObject> MapAsync(int mapId) => _service.MapAsync(Document, mapId);
    // Come testo: il canale di WebView2 riordina le chiavi degli oggetti, e il file finirebbe riscritto in ordine alfabetico.
    public object EditingState() => new { entries = _working["maps"]!.ToJsonString(), dirty = IsDirty, canUndo = CanUndo, canRedo = CanRedo, saving = _saving };

    /// <summary>Sostituisce (o toglie, con null) le quote di una mappa: un passo di Annulla.</summary>
    public void Apply(int mapId, JsonObject? entry)
    {
        if (!Document.Maps.Any(m => m.Id == mapId)) throw new InvalidOperationException("Mappa non disponibile nel progetto.");
        var key = mapId.ToString(); var before = Maps[key]?.DeepClone();
        if (before?.ToJsonString() == entry?.ToJsonString()) return;
        _undo.Push((key, before, entry?.DeepClone())); _redo.Clear(); Set(key, entry);
    }
    private void Set(string key, JsonNode? value)
    {
        if (value is null) Maps.Remove(key); else Maps[key] = value.DeepClone();
        Changed();
    }
    public bool Undo() { if (!_undo.TryPop(out var step)) return false; _redo.Push(step); Set(step.Map, step.Before); return true; }
    public bool Redo() { if (!_redo.TryPop(out var step)) return false; _undo.Push(step); Set(step.Map, step.After); return true; }

    public async Task<DocumentSaveResult?> SaveFromUiAsync() => SaveHandler is not null ? await SaveHandler() : await SaveAsync();
    public async Task<DocumentSaveResult> SaveAsync()
    {
        if (!IsDirty) return new() { Status = DocumentSaveStatus.NoChanges };
        if (_saving) return new() { Status = DocumentSaveStatus.Failed, Message = "Salvataggio già in corso." };
        _saving = true; Changed();
        try
        {
            var snapshot = _working.DeepClone().AsObject();
            _hash = await _service.SaveAsync(Document, snapshot, _hash); _saved = snapshot.ToJsonString();
            return new() { Status = DocumentSaveStatus.Saved };
        }
        catch (ExternalDocumentModificationException e) { return new() { Status = DocumentSaveStatus.ExternalModification, Message = e.Message, Exception = e }; }
        catch (Exception e) { return new() { Status = DocumentSaveStatus.Failed, Message = e.Message, Exception = e }; }
        finally { _saving = false; Changed(); }
    }

    /// <summary>Le quote come si vedono ora nella scheda, anche non salvate.</summary>
    public JsonObject? CurrentEntry(int mapId) => Entry(mapId) as JsonObject;

    /// <summary>Uno stampo posato da Disegno: va subito nel file e nella scheda, senza salvare le altre modifiche in sospeso.</summary>
    public async Task ChangeFromDrawingAsync(int mapId, Func<JsonObject?, JsonObject?> change)
    {
        if (_saving) throw new InvalidOperationException("Attendi il salvataggio delle quote.");
        _saving = true;
        try
        {
            var (before, after) = await _service.ChangeAsync(Document.ProjectPath, mapId, change);
            // Un file cambiato altrove resta un conflitto: la nuova impronta si accetta solo se si partiva da quella letta.
            if (before == _hash) _hash = after.Length == 0 ? _hash : after;
            var key = mapId.ToString();
            foreach (var (text, apply) in new[] { (_saved, (Action<string>)(s => _saved = s)), (_working.ToJsonString(), s => _working = JsonNode.Parse(s)!.AsObject()) })
            {
                var root = JsonNode.Parse(text)!.AsObject(); var maps = root["maps"]!.AsObject();
                var next = change(maps[key]?.DeepClone() as JsonObject);
                if (JsonNode.DeepEquals(next, maps[key])) continue;
                if (next is null) maps.Remove(key); else maps[key] = next;
                apply(root.ToJsonString());
            }
            // I passi di Annulla di questa mappa sono precedenti allo stampo: ripristinarli lo cancellerebbe.
            foreach (var stack in new[] { _undo, _redo })
            {
                var keep = stack.Where(s => s.Map != key).Reverse().ToList();
                stack.Clear(); foreach (var step in keep) stack.Push(step);
            }
        }
        finally { _saving = false; Changed(); }
    }

    /// <summary>La prova usa il file su disco: prima va salvato.</summary>
    public async Task<MapPlaytestScene> PlaytestSceneAsync(int mapId)
    {
        if (IsDirty) throw new InvalidOperationException("Salva le quote prima di provare: il gioco legge il file.");
        var map = await MapAsync(mapId);
        // Come «Prova da qui» di Disegno: il gioco di prova riceve anche il disegno non ancora applicato.
        JsonObject? maps = null;
        if (await DrawingAsync(mapId) is { } drawing)
            maps = new() { ["schema"] = ZiapStudio.Services.Maps.FusionMapRuntimeService.Schema, ["maps"] = new JsonObject { [mapId.ToString()] = drawing.DeepClone() } };
        return new(mapId, map, maps);
    }

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
