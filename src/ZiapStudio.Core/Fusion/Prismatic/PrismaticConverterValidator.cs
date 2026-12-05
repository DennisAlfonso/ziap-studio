using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;

namespace ZiapStudio.Core.Fusion.Prismatic;

/// <summary>Validates data only. Game JavaScript conditions are never executed in Studio.</summary>
public static class PrismaticConverterValidator
{
    public static string Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    public static int Integer(JsonNode? node, int fallback = -1) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : fallback;
    public static bool Boolean(JsonNode? node, bool fallback = false) => node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;
    public static string Display(JsonNode? node) => node is JsonObject o ? Text(o["it"] ?? o["en"]) : Text(node);

    public static IReadOnlyList<PrismaticDiagnostic> Validate(JsonObject root, PrismaticConverterDocument document)
    {
        var issues = new List<PrismaticDiagnostic>();
        void Add(string p, string m, bool error = true) => issues.Add(new(p, m, error));
        if (Integer(root["schemaVersion"]) != 1) Add("schemaVersion", "È richiesta schemaVersion 1.");
        var settings = root["settings"] as JsonObject;
        if (Integer(settings?["maxBatch"]) is < 1 or > 9999) Add("settings.maxBatch", "La quantità massima deve essere un intero da 1 a 9999.");
        if (settings?.ContainsKey("currencyIconIndex") == true && Integer(settings["currencyIconIndex"]) < 0) Add("settings.currencyIconIndex", "L'indice icona Rod deve essere un intero non negativo.");
        if (settings?["allowKeyItems"] is not JsonValue v || !v.TryGetValue<bool>(out _)) Add("settings.allowKeyItems", "Usare true o false.");
        if (settings?.ContainsKey("sound") == true)
        {
            bool Range(JsonNode? node, double min, double max) => node is JsonValue value && value.TryGetValue<double>(out var n) && double.IsFinite(n) && n >= min && n <= max;
            if (settings["sound"] is not JsonObject sound || sound["name"] is not JsonValue name || !name.TryGetValue<string>(out _) || !Range(sound["volume"], 0, 100) || !Range(sound["pitch"], 50, 150) || !Range(sound["pan"], -100, 100)) Add("settings.sound", "Suono RPG Maker non valido: name, volume 0..100, pitch 50..150, pan -100..100.");
        }
        var indexes = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var section in new[] { "categories", "ingredientGroups", "recipes" })
        {
            var set = new HashSet<string>(StringComparer.Ordinal); indexes[section] = set;
            if (root[section] is not JsonArray rows) { Add(section, "È richiesto un elenco."); continue; }
            foreach (var (row, i) in rows.Select((row, i) => (row, i)))
            {
                var id = row is JsonObject obj ? Text(obj["id"]) : "";
                if (!Regex.IsMatch(id, "^[a-zA-Z0-9_.-]+$") || !set.Add(id)) Add($"{section}[{i}].id", "ID mancante, non valido o duplicato (gli ID distinguono maiuscole e minuscole).");
            }
        }
        bool Positive(JsonNode? n) => Integer(n) > 0;
        void Reference(JsonNode? n, string p)
        {
            if (n is not JsonObject o || !document.Items.Any(i => i.Kind == Text(o["kind"]) && i.Id == Integer(o["id"]))) Add(p, "Oggetto non esistente nel database.");
        }
        void Condition(JsonNode? node, string p, int depth = 0)
        {
            if (node is JsonValue b && b.TryGetValue<bool>(out _)) return;
            if (node is not JsonObject c || depth > 16) { Add(p, "Condizione non valida o troppo annidata."); return; }
            var forms = new[] { "all", "any", "not", "switchId", "variableId", "crafted", "item", "script" }.Where(c.ContainsKey).ToArray();
            if (forms.Length != 1) { Add(p, "La condizione richiede una sola forma."); return; }
            switch (forms[0])
            {
                case "all": case "any":
                    if (c[forms[0]] is not JsonArray a || a.Count == 0) Add(p, "L'elenco condizioni non può essere vuoto.");
                    else foreach (var (child, i) in a.Select((child, i) => (child, i))) Condition(child, $"{p}.{forms[0]}[{i}]", depth + 1);
                    break;
                case "not":
                    if (c["not"] is null) Add(p, "La condizione negata manca."); else Condition(c["not"], p + ".not", depth + 1);
                    break;
                case "script":
                    if (string.IsNullOrWhiteSpace(Text(c["script"]))) Add(p, "Inserire il corpo JavaScript; deve restituire esattamente true.");
                    else Add(p, "Condizione JavaScript: sintassi e risultato si verificano nel gioco; Studio non la esegue.", false);
                    break;
                case "switchId":
                    if (!Positive(c["switchId"]) || Integer(c["switchId"]) >= document.SwitchCount) Add(p, "Interruttore fuori intervallo.");
                    if (c.ContainsKey("value") && (c["value"] is not JsonValue bv || !bv.TryGetValue<bool>(out _))) Add(p, "Il valore dell'interruttore deve essere booleano.");
                    break;
                case "variableId":
                    if (!Positive(c["variableId"]) || Integer(c["variableId"]) >= document.VariableCount) Add(p, "Variabile fuori intervallo.");
                    if (!new[] { "==", "!=", ">=", "<=", ">", "<" }.Contains(Text(c["operator"])) || c["value"] is not JsonValue nv || !nv.TryGetValue<double>(out var number) || !double.IsFinite(number)) Add(p, "Operatore o valore numerico non valido.");
                    break;
                case "crafted":
                    if (!indexes["recipes"].Contains(Text(c["crafted"])) || c.ContainsKey("quantity") && !Positive(c["quantity"])) Add(p, "Ricetta o quantità della condizione non valida.");
                    break;
                case "item": Reference(c["item"], p + ".item"); if (!Positive(c["quantity"])) Add(p, "Quantità non valida."); break;
            }
        }
        foreach (var c in (root["categories"] as JsonArray ?? []).OfType<JsonObject>()) if (c.ContainsKey("visibleWhen")) Condition(c["visibleWhen"], "categories." + Text(c["id"]) + ".visibleWhen");
        foreach (var g in (root["ingredientGroups"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var p = "ingredientGroups." + Text(g["id"]);
            if (g["members"] is not JsonArray members || members.Count == 0) Add(p, "Gruppo senza materiali.");
            else foreach (var (member, i) in members.Select((member, i) => (member, i))) Reference(member, $"{p}.members[{i}]");
        }
        foreach (var r in (root["recipes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var p = "recipes." + Text(r["id"]);
            if (r["categoryIds"] is not JsonArray categories || categories.Count == 0 || categories.Any(c => !indexes["categories"].Contains(Text(c)))) Add(p + ".categoryIds", "Associare almeno una categoria esistente.");
            if (Integer(r["goldCost"]) is < 0 or > 999999999) Add(p + ".goldCost", "Il costo in Rod deve essere un intero da 0 a 999999999.");
            if (r["results"] is not JsonArray results || results.Count == 0) Add(p + ".results", "Inserire almeno un risultato.");
            else foreach (var (result, i) in results.Select((result, i) => (result, i)))
            {
                Reference(result, $"{p}.results[{i}]");
                if (result is not JsonObject output) continue;
                if (Integer(output["quantity"]) is < 1 or > 999999) Add(p + ".results", "La quantità del risultato deve essere da 1 a 999999.");
                if (Boolean(r["requireUsableSynthChest"]) && (Text(output["kind"]) != "item" || !document.UsableSynthChests.Contains(Integer(output["id"])))) Add(p + ".results", "Sintocassa senza tabella premi utilizzabile: la conversione sarà bloccata nel gioco.", false);
            }
            if (r["ingredients"] is not JsonArray ingredients || ingredients.Count == 0 && Integer(r["goldCost"]) <= 0) Add(p + ".ingredients", "Inserire almeno un costo in materiali o Rod.");
            else foreach (var (ingredient, i) in ingredients.Select((ingredient, i) => (ingredient, i)))
            {
                var ip = $"{p}.ingredients[{i}]";
                if (ingredient is not JsonObject ing) { Add(ip, "Materiale non valido."); continue; }
                if (Integer(ing["quantity"]) is < 1 or > 999999) Add(ip, "La quantità del materiale deve essere da 1 a 999999.");
                if ((ing["item"] is not null) == (ing["groupId"] is not null)) Add(ip, "Scegliere un oggetto oppure un gruppo.");
                if (ing["item"] is not null) Reference(ing["item"], ip + ".item");
                if (ing["groupId"] is not null && !indexes["ingredientGroups"].Contains(Text(ing["groupId"]))) Add(ip, "Gruppo inesistente.");
                if (ing.ContainsKey("consume") && (ing["consume"] is not JsonValue cv || !cv.TryGetValue<bool>(out _))) Add(ip, "consume deve essere true o false.");
            }
            foreach (var flag in new[] { "enabled", "hidden", "requireUsableSynthChest" }) if (r.ContainsKey(flag) && (r[flag] is not JsonValue fv || !fv.TryGetValue<bool>(out _))) Add(p + "." + flag, "Usare true o false.");
            if (!new[] { "dynamic", "permanent" }.Contains(Text(r["unlockMode"]))) Add(p + ".unlockMode", "Scegliere dynamic o permanent.");
            if (!new[] { "visible", "hidden", "masked" }.Contains(Text(r["lockedPresentation"]))) Add(p + ".lockedPresentation", "Scegliere visible, hidden o masked.");
            if (r.ContainsKey("visibleWhen")) Condition(r["visibleWhen"], p + ".visibleWhen");
            if (r.ContainsKey("unlockWhen")) Condition(r["unlockWhen"], p + ".unlockWhen");
        }
        foreach (var warning in document.CompatibilityWarnings) Add("plugins", warning, false);
        return issues;
    }
}
