using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;

namespace ZiapStudio.Core.Fusion.Drops;

public static class DropTablesCatalog
{
    public static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    public static double Number(JsonNode? n) => double.TryParse(n?.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : double.NaN;
    public static int Int(JsonNode? n, int fallback = -1) { var x = Number(n); return double.IsFinite(x) && x == Math.Truncate(x) && x is >= 0 and <= int.MaxValue ? (int)x : fallback; }
    public static bool Enabled(JsonObject table) => table["enabled"] is not JsonValue v || !v.TryGetValue<bool>(out var value) || value;
    public static bool HasChestTag(string note) => Regex.IsMatch(note, @"<Category:\s*Sintocassa\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static JsonObject? Table(JsonObject root, string? id) => (root["tables"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(t => Text(t["id"]) == id);
    public static JsonObject? Binding(JsonObject root, int itemId) => (root["synthChests"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(b => Int(b["itemId"]) == itemId);
    public static bool IsChest(DropTablesDocument document, JsonObject root, int itemId) => document.Items.Any(i => i.Kind == "item" && i.Id == itemId && (i.ChestTagged || Binding(root, itemId) is not null));

    public static DropTablesAnalysis Analyze(JsonObject root, IReadOnlyList<DropItemOption> items)
    {
        var issues = new List<DropTableDiagnostic>(); var tables = new Dictionary<string, JsonObject>(StringComparer.Ordinal); var invalid = new HashSet<string>(StringComparer.Ordinal);
        void Add(string path, string message, bool error = true, string? tableId = null) { issues.Add(new(path, message, error, tableId)); if (error && tableId is not null) invalid.Add(tableId); }
        if (Int(root["schemaVersion"]) != 1) Add("schemaVersion", "È richiesta schemaVersion 1.");
        if (root["tables"] is not JsonArray) Add("tables", "È richiesto un elenco di tabelle.");
        if (root["synthChests"] is not JsonArray) Add("synthChests", "È richiesto un elenco di Sintocasse.");
        if (root.ContainsKey("defaultText") && (root["defaultText"] is not JsonValue dt || !dt.TryGetValue<string>(out _))) Add("defaultText", "Il messaggio predefinito deve essere una stringa.");
        foreach (var (node, index) in (root["tables"] as JsonArray ?? []).Select((node, index) => (node, index)))
        {
            if (node is not JsonObject table || !Regex.IsMatch(Text(table["id"]), "^[a-zA-Z0-9_.-]+$") || !tables.TryAdd(Text(table["id"]), table)) Add($"tables[{index}].id", "ID tabella mancante, non valido o duplicato.");
        }
        foreach (var (id, table) in tables)
        {
            var p = "tables." + id; var enabled = Enabled(table);
            void Local(string path, string message) => Add(path, message, enabled, id);
            if (table.ContainsKey("enabled") && (table["enabled"] is not JsonValue b || !b.TryGetValue<bool>(out _))) Local(p + ".enabled", "Usare true o false.");
            foreach (var key in new[] { "nothingChance", "emptyChance", "Nothing Chance" }) if (table.ContainsKey(key)) Local(p, "Le estrazioni vuote non sono supportate.");
            if (table["entries"] is not JsonArray entries) { Local(p + ".entries", "È richiesto un elenco di premi."); continue; }
            var total = 0.0;
            foreach (var (node, index) in entries.Select((node, index) => (node, index)))
            {
                var ep = $"{p}.entries[{index}]";
                if (node is not JsonObject e || !new[] { "item", "weapon", "armor", "gold", "table" }.Contains(Text(e["kind"]))) { Local(ep, "Tipo premio non valido."); continue; }
                var weight = Number(e["weight"]); if (!double.IsFinite(weight) || weight is < 0 or > 1000000000) Local(ep + ".weight", "Peso non valido (0..1000000000)."); else total += weight;
                if (Text(e["kind"]) == "table")
                {
                    if (!tables.ContainsKey(Text(e["tableId"]))) Local(ep + ".tableId", "Tabella collegata inesistente.");
                    if (e.ContainsKey("amount") && Int(e["amount"]) != 1 || e.ContainsKey("variance") && Int(e["variance"]) != 0) Local(ep, "La quantità dipende dalla tabella collegata.");
                }
                else
                {
                    var amount = Int(e["amount"]); var variance = Int(e["variance"]);
                    if (amount is < 1 or > 999999 || variance is < 0 or > 999999 || (long)amount + variance > 999999) Local(ep, "Quantità e variazione richiedono un intervallo positivo fino a 999999.");
                    if (Text(e["kind"]) == "gold")
                    {
                        if (e.ContainsKey("currencyId") && (e["currencyId"] is not JsonValue cv || !cv.TryGetValue<string>(out _))) Local(ep + ".currencyId", "ID valuta non valido.");
                    }
                    else if (!items.Any(i => i.Kind == Text(e["kind"]) && i.Id == Int(e["id"]))) Local(ep, "Oggetto, arma o armatura inesistente.");
                    if (e.ContainsKey("text") && (e["text"] is not JsonValue tv || !tv.TryGetValue<string>(out _))) Local(ep + ".text", "Il messaggio deve essere una stringa.");
                }
            }
            if (!double.IsFinite(total) || total <= 0) Local(p, "Tabella senza premi con peso positivo: non è estraibile.");
        }
        var states = new Dictionary<string, bool>(StringComparer.Ordinal);
        var heights = new Dictionary<string, int>(StringComparer.Ordinal);
        bool Usable(string id, IReadOnlyList<string> chain)
        {
            if (!tables.TryGetValue(id, out var table) || !Enabled(table) || invalid.Contains(id)) return false;
            if (chain.Contains(id) || chain.Count > 64) { Add("tables." + id, "Riferimenti ciclici o profondità oltre 64.", true, id); return false; }
            if (states.TryGetValue(id, out var known)) return known;
            var ok = true; var height = 0;
            foreach (var entry in (table["entries"] as JsonArray ?? []).OfType<JsonObject>().Where(e => Text(e["kind"]) == "table" && Number(e["weight"]) > 0))
            {
                var child = Text(entry["tableId"]);
                if (!Usable(child, chain.Append(id).ToArray())) { Add("tables." + id, $"La tabella collegata '{child}' non è estraibile.", true, id); ok = false; }
                height = Math.Max(height, 1 + heights.GetValueOrDefault(child));
            }
            heights[id] = height;
            if (height > 64) { Add("tables." + id, "Profondità dei riferimenti oltre 64.", true, id); ok = false; }
            states[id] = ok; return ok;
        }
        foreach (var id in tables.Keys) Usable(id, []);
        var bindings = new HashSet<int>();
        foreach (var (node, index) in (root["synthChests"] as JsonArray ?? []).Select((node, index) => (node, index)))
        {
            if (node is not JsonObject binding || !items.Any(i => i.Kind == "item" && i.Id == Int(binding["itemId"])) || !bindings.Add(Int(binding["itemId"]))) { Add($"synthChests[{index}]", "Oggetto Sintocassa inesistente o duplicato."); continue; }
            var id = Text(binding["tableId"]);
            if (!tables.ContainsKey(id)) Add($"synthChests[{index}].tableId", "Tabella Sintocassa inesistente.");
            else if (!Usable(id, [])) Add($"synthChests[{index}].tableId", "Sintocassa con tabella non ancora pronta: apertura bloccata.", false);
        }
        foreach (var item in items.Where(i => i.Kind == "item" && i.ChestTagged && !bindings.Contains(i.Id))) Add("items." + item.Id, "Sintocassa senza collegamento a una tabella premi.", false);
        var usable = issues.Any(i => i.IsError && i.TableId is null) ? new HashSet<string>(StringComparer.Ordinal) : tables.Keys.Where(id => Usable(id, [])).ToHashSet(StringComparer.Ordinal);
        return new(issues, usable);
    }
}
