using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Drops;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Drops;

namespace ZiapStudio.ViewModels;

public sealed class DropTablesViewModel(DropTablesDocument document, DropTablesService service) : INotifyPropertyChanged
{
    private readonly Stack<string> _undo = new(), _redo = new();
    private string _saved = document.Catalog.ToJsonString();
    public DropTablesDocument Document { get; private set; } = document;
    public JsonObject Working { get; private set; } = document.Catalog.DeepClone().AsObject();
    public bool TablesOnly { get; private set; }
    public int SelectedChestId { get; private set; } = 0;
    private string? _selectedTableId;
    public string? SelectedTableId => TablesOnly ? _selectedTableId : DropTablesCatalog.Text(DropTablesCatalog.Binding(Working, SelectedChestId)?["tableId"]);
    public JsonObject? SelectedTable => DropTablesCatalog.Table(Working, SelectedTableId);
    public IReadOnlyList<DropItemOption> Chests => Document.Items.Where(i => i.Kind == "item" && DropTablesCatalog.IsChest(Document, Working, i.Id)).ToArray();
    public IReadOnlyList<JsonObject> Tables => (Working["tables"] as JsonArray ?? []).OfType<JsonObject>().ToArray();
    public IReadOnlyList<int> BoundItemIds => (Working["synthChests"] as JsonArray ?? []).OfType<JsonObject>().Select(b => DropTablesCatalog.Int(b["itemId"])).Where(i => i > 0).ToArray();
    public bool IsDirty => _saved != Working.ToJsonString();
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public DropTablesAnalysis Analysis => DropTablesCatalog.Analyze(Working, Document.Items);
    public string Status => SelectedTable is null ? "Sintocassa senza tabella premi: configurare il collegamento." : Analysis.UsableTableIds.Contains(SelectedTableId!) ? "Pronta: ogni apertura assegna un premio." : "Tabella non pronta: apertura e consumo della cassa sono bloccati.";
    public string DiagnosticsText => string.Join("\n", Analysis.Diagnostics.Select(d => (d.IsError ? "Errore · " : "Avviso · ") + d.Path + ": " + d.Message)) + (Document.PluginActive ? "" : "\nAvviso · Il runtime FHD_DropTables / CGMZ_DropTables non è attivo.");
    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? StructureChanged;

    public void InitializeSelection() { if (Chests.FirstOrDefault() is { } item) SelectChest(item.Id); else if (Tables.FirstOrDefault() is { } table) SelectTable(DropTablesCatalog.Text(table["id"])); }
    public bool SelectChest(int id) { if (!Chests.Any(c => c.Id == id)) return false; TablesOnly = false; SelectedChestId = id; Refresh(); return true; }
    public void SelectTable(string id) { TablesOnly = true; _selectedTableId = id; Refresh(); }
    public void SetMode(bool tablesOnly)
    {
        TablesOnly = tablesOnly;
        if (tablesOnly && !Tables.Any(t => DropTablesCatalog.Text(t["id"]) == _selectedTableId)) _selectedTableId = Tables.FirstOrDefault() is { } first ? DropTablesCatalog.Text(first["id"]) : null;
        if (!tablesOnly && !Chests.Any(c => c.Id == SelectedChestId)) SelectedChestId = Chests.FirstOrDefault()?.Id ?? 0;
        Refresh();
    }
    public void Edit(Action<JsonObject> edit, bool structure = false)
    {
        var old = Working.ToJsonString(); var next = Working.DeepClone().AsObject(); edit(next);
        if (next.ToJsonString() == old) return;
        _undo.Push(old); _redo.Clear(); Working = next; Changed(); if (structure) StructureChanged?.Invoke(this, EventArgs.Empty);
    }
    private static JsonArray Array(JsonObject root, string key) { if (root[key] is JsonArray a) return a; var next = new JsonArray(); root[key] = next; return next; }
    public void BindChest(string tableId)
    {
        if (TablesOnly || SelectedChestId <= 0 || DropTablesCatalog.Table(Working, tableId) is null) return;
        var chestId = SelectedChestId;
        Edit(root => { var b = DropTablesCatalog.Binding(root, chestId); if (b is not null) b["tableId"] = tableId; else Array(root, "synthChests").Add(new JsonObject { ["itemId"] = chestId, ["tableId"] = tableId }); }, true);
    }
    public void CreateTable()
    {
        var prefix = !TablesOnly && SelectedChestId > 0 ? "sintocassa-item-" + SelectedChestId : "table";
        var id = prefix; for (var n = 2; DropTablesCatalog.Table(Working, id) is not null; n++) id = prefix + "-" + n;
        var chest = SelectedChestId; var bind = !TablesOnly && chest > 0;
        Edit(root => {
            Array(root, "tables").Add(new JsonObject { ["id"] = id, ["enabled"] = false, ["entries"] = new JsonArray() });
            if (bind) { var b = DropTablesCatalog.Binding(root, chest); if (b is not null) b["tableId"] = id; else Array(root, "synthChests").Add(new JsonObject { ["itemId"] = chest, ["tableId"] = id }); }
        });
        _selectedTableId = id; Refresh();
    }
    public void SetTableField(string field, JsonNode? value) { var id = SelectedTableId; if (id is not null) Edit(root => { if (DropTablesCatalog.Table(root, id) is { } table) table[field] = value?.DeepClone(); }); }
    public void SetDefaultText(string value) => Edit(root => root["defaultText"] = value);
    public void SetEntry(int index, string field, JsonNode? value)
    {
        var id = SelectedTableId;
        if (id is not null && index >= 0) Edit(root => { var table = DropTablesCatalog.Table(root, id); if (table?["entries"] is JsonArray a && index < a.Count && a[index] is JsonObject row) row[field] = value?.DeepClone(); });
    }
    public void SetKind(int index, string kind)
    {
        var id = SelectedTableId;
        if (id is null || index < 0 || SelectedTable?["entries"] is not JsonArray entries || index >= entries.Count) return;
        Edit(root => {
            if (DropTablesCatalog.Table(root, id)?["entries"]?[index] is not JsonObject row) return;
            row["kind"] = kind; row.Remove("id"); row.Remove("currencyId"); row.Remove("tableId");
            if (kind == "table") { row["tableId"] = Tables.FirstOrDefault(t => DropTablesCatalog.Text(t["id"]) != id)?["id"]?.DeepClone(); row["amount"] = 1; row["variance"] = 0; }
            else { if (kind == "gold") row["currencyId"] = ""; else row["id"] = Document.Items.FirstOrDefault(i => i.Kind == kind)?.Id ?? 0; if (DropTablesCatalog.Int(row["amount"]) < 1) row["amount"] = 1; if (DropTablesCatalog.Int(row["variance"]) < 0) row["variance"] = 0; }
        }, true);
    }
    public void AddEntry()
    {
        var id = SelectedTableId; if (id is null || SelectedTable is null) return;
        Edit(root => Array(DropTablesCatalog.Table(root, id)!, "entries").Add(new JsonObject { ["kind"] = "item", ["id"] = Document.Items.FirstOrDefault(i => i.Kind == "item")?.Id ?? 0, ["amount"] = 1, ["variance"] = 0, ["weight"] = 1 }), true);
    }
    public void RemoveEntry(int index)
    {
        var id = SelectedTableId; if (id is null) return;
        Edit(root => { var list = DropTablesCatalog.Table(root, id)?["entries"] as JsonArray; if (list is not null && index >= 0 && index < list.Count) list.RemoveAt(index); }, true);
    }
    public string Probability(int index)
    {
        var entries = (SelectedTable?["entries"] as JsonArray ?? []).OfType<JsonObject>().ToArray();
        var sum = entries.Sum(e => Math.Max(0, double.IsFinite(DropTablesCatalog.Number(e["weight"])) ? DropTablesCatalog.Number(e["weight"]) : 0));
        var weight = index < entries.Length ? DropTablesCatalog.Number(entries[index]["weight"]) : 0;
        return sum > 0 && double.IsFinite(weight) && weight >= 0 ? (100 * weight / sum).ToString("0.###", System.Globalization.CultureInfo.CurrentCulture) + "%" : "—";
    }
    public bool Undo() { if (!_undo.TryPop(out var json)) return false; _redo.Push(Working.ToJsonString()); Working = JsonNode.Parse(json)!.AsObject(); Refresh(); return true; }
    public bool Redo() { if (!_redo.TryPop(out var json)) return false; _undo.Push(Working.ToJsonString()); Working = JsonNode.Parse(json)!.AsObject(); Refresh(); return true; }
    public async Task<DocumentSaveResult> SaveAsync()
    {
        var result = await service.SaveAsync(Document, Working);
        if (result.Status == DocumentSaveStatus.Saved) { var bytes = DropTablesService.Serialize(Working); Document = Document with { Catalog = Working.DeepClone().AsObject(), Snapshot = Document.Snapshot with { ContentHash = Convert.ToHexString(SHA256.HashData(bytes)), Length = bytes.Length, LoadedAtUtc = DateTimeOffset.UtcNow } }; _saved = Working.ToJsonString(); Changed(); }
        return result;
    }
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    private void Refresh() { Changed(); StructureChanged?.Invoke(this, EventArgs.Empty); }
}
