using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Prismatic;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Prismatic;

namespace ZiapStudio.ViewModels;

public sealed class PrismaticConverterViewModel(PrismaticConverterDocument document, PrismaticConverterService service) : INotifyPropertyChanged
{
    private readonly Stack<string> _undo = new(), _redo = new();
    private string _saved = document.Catalog.ToJsonString();
    private readonly Dictionary<string, (string Text, string Error)> _invalidDrafts = [];
    public PrismaticConverterDocument Document { get; private set; } = document;
    public JsonObject Working { get; private set; } = document.Catalog.DeepClone().AsObject();
    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? StructureChanged;
    public string Section { get; private set; } = "recipes";
    public int SelectedIndex { get; private set; }
    public JsonObject? Selected => Section is "settings" or "ui" ? Working[Section] as JsonObject : (Working[Section] as JsonArray)?.ElementAtOrDefault(SelectedIndex) as JsonObject;
    public bool IsDirty => _invalidDrafts.Count > 0 || Working.ToJsonString() != _saved;
    public bool CanUndo => _undo.Count > 0 || _invalidDrafts.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string DiagnosticsText => string.Join("\n", Diagnostics.Select(d => (d.IsError ? "Errore · " : "Avviso · ") + d.Path + ": " + d.Message));
    public IReadOnlyList<PrismaticDiagnostic> Diagnostics => _invalidDrafts.Select(d => new PrismaticDiagnostic(d.Key, "JSON incompleto o non valido: " + d.Value.Error)).Concat(PrismaticConverterValidator.Validate(Working, Document)).ToArray();
    public string RecordName(JsonObject row) => PrismaticConverterValidator.Display(row["name"]) is { Length: > 0 } name ? name :
        row["results"] is JsonArray { Count: > 0 } a && a[0] is JsonObject r ? Document.Items.FirstOrDefault(o => o.Kind == PrismaticConverterValidator.Text(r["kind"]) && o.Id == PrismaticConverterValidator.Integer(r["id"]))?.Name ?? PrismaticConverterValidator.Text(row["id"]) : PrismaticConverterValidator.Text(row["id"]);

    public void Select(string section, int index = 0)
    {
        Section = section; SelectedIndex = Math.Max(0, index); StructureChanged?.Invoke(this, EventArgs.Empty);
    }
    public void Edit(Action<JsonObject> edit, bool structure = false)
    {
        var before = Working.ToJsonString();
        // Mutate a clone first: failed edits never leave half a change behind.
        var next = Working.DeepClone().AsObject(); edit(next);
        if (next.ToJsonString() == before) return;
        _undo.Push(before); _redo.Clear(); Working = next; Changed();
        if (structure) StructureChanged?.Invoke(this, EventArgs.Empty);
    }
    public void Set(string key, JsonNode? value)
    {
        var section = Section; var index = SelectedIndex;
        Edit(root => { var row = section is "settings" or "ui" ? root[section]!.AsObject() : root[section]![index]!.AsObject(); row[key] = value?.DeepClone(); });
    }
    public void SetJson(string key, string text)
    {
        var draftKey = Section + "." + SelectedIndex + "." + key;
        try { var parsed = JsonNode.Parse(text); if (parsed is null) throw new JsonException("Usare true, false o una condizione JSON."); _invalidDrafts.Remove(draftKey); Set(key, parsed); Changed(); }
        catch (JsonException e) { _invalidDrafts[draftKey] = (text, e.Message); Changed(); }
    }
    public string JsonDraft(string key) => _invalidDrafts.TryGetValue(Section + "." + SelectedIndex + "." + key, out var draft) ? draft.Text : (Selected?[key]?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "true");
    public void Add()
    {
        if (Section is "settings" or "ui") return;
        var section = Section; var id = "new-" + Guid.NewGuid().ToString("N")[..8];
        var row = section switch
        {
            "categories" => new JsonObject { ["id"] = id, ["name"] = new JsonObject { ["it"] = "Nuova categoria", ["en"] = "New category" }, ["description"] = "", ["iconIndex"] = 0, ["visibleWhen"] = true },
            "ingredientGroups" => new JsonObject { ["id"] = id, ["name"] = new JsonObject { ["it"] = "Nuovo gruppo", ["en"] = "New group" }, ["members"] = new JsonArray() },
            _ => new JsonObject { ["id"] = id, ["categoryIds"] = new JsonArray(), ["results"] = new JsonArray(), ["ingredients"] = new JsonArray(), ["goldCost"] = 0,
                ["enabled"] = true, ["hidden"] = false, ["visibleWhen"] = true, ["unlockWhen"] = true, ["unlockMode"] = "dynamic", ["lockedPresentation"] = "visible", ["requireUsableSynthChest"] = false }
        };
        Edit(root => root[section]!.AsArray().Add(row)); SelectedIndex = Working[section]!.AsArray().Count - 1; StructureChanged?.Invoke(this, EventArgs.Empty);
    }
    public void Remove()
    {
        if (Section is "settings" or "ui" || Selected is null) return;
        var section = Section; var index = SelectedIndex;
        Edit(root => root[section]!.AsArray().RemoveAt(index)); SelectedIndex = Math.Max(0, index - 1); StructureChanged?.Invoke(this, EventArgs.Empty);
    }
    public bool Undo()
    {
        if (_invalidDrafts.Count > 0) { _invalidDrafts.Clear(); Changed(); StructureChanged?.Invoke(this, EventArgs.Empty); return true; }
        if (!_undo.TryPop(out var text)) return false;
        _redo.Push(Working.ToJsonString()); Working = JsonNode.Parse(text)!.AsObject(); Changed(); StructureChanged?.Invoke(this, EventArgs.Empty); return true;
    }
    public bool Redo()
    {
        if (!_redo.TryPop(out var text)) return false;
        _undo.Push(Working.ToJsonString()); Working = JsonNode.Parse(text)!.AsObject(); Changed(); StructureChanged?.Invoke(this, EventArgs.Empty); return true;
    }
    public async Task<DocumentSaveResult> SaveAsync()
    {
        if (_invalidDrafts.Count > 0) return new DocumentSaveResult { Status = DocumentSaveStatus.ValidationFailed, Message = DiagnosticsText };
        var result = await service.SaveAsync(Document, Working);
        if (result.Status == DocumentSaveStatus.Saved)
        {
            var bytes = Encoding.UTF8.GetBytes(Working.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            Document = Document with { Catalog = Working.DeepClone().AsObject(), Snapshot = Document.Snapshot with { ContentHash = Convert.ToHexString(SHA256.HashData(bytes)), Length = bytes.Length, LoadedAtUtc = DateTimeOffset.UtcNow } };
            _saved = Working.ToJsonString(); Changed();
        }
        return result;
    }
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
