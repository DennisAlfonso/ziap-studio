using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

/// <summary>Designer metadata for the native MZ Region IDs. Never changes a map or plugin configuration.</summary>
public sealed partial class RegionRegistryService(FileSystemService files, ProjectWriteCoordinator? writes = null)
{
    public const string RelativePath = ".ziap/world/regions.json";
    private const int MaximumBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<JsonObject> LoadAsync(string root)
    {
        JsonObject metadata = new(); string? hash = null; var warnings = new List<string>(); var editable = true;
        try { (metadata, hash) = await ReadAsync(root); }
        catch (JsonException e) { editable = false; warnings.Add("Registry non modificabile: " + e.Message + " Correggi il file e ricarica; il contenuto è stato conservato."); }
        var usage = await ScanAsync(root, warnings);
        var regions = new JsonArray();
        for (var id = 0; id <= 255; id++)
        {
            var entry = metadata[id.ToString(CultureInfo.InvariantCulture)] as JsonObject;
            var sources = usage.Consumers.GetValueOrDefault(id, []);
            regions.Add(new JsonObject
            {
                ["id"] = id, ["name"] = id == 0 ? "Nessuna Regione" : entry?["name"]?.DeepClone() ?? JsonValue.Create($"Regione {id}"),
                ["color"] = entry?["color"]?.DeepClone() ?? JsonValue.Create(DefaultColor(id)),
                ["description"] = entry?["description"]?.DeepClone() ?? JsonValue.Create(""),
                ["category"] = entry?["category"]?.DeepClone() ?? JsonValue.Create(""), ["owner"] = entry?["owner"]?.DeepClone() ?? JsonValue.Create(""),
                ["reserved"] = entry?["reserved"]?.DeepClone() ?? JsonValue.Create(false), ["registered"] = entry is not null,
                ["systems"] = entry?["systems"]?.DeepClone() ?? new JsonArray(),
                ["consumers"] = JsonSerializer.SerializeToNode(sources, Options),
                ["maps"] = JsonSerializer.SerializeToNode(usage.Maps.GetValueOrDefault(id, []), Options)
            });
        }
        return new() { ["hash"] = hash, ["editable"] = editable, ["regions"] = regions,
            ["warnings"] = JsonSerializer.SerializeToNode(warnings), ["path"] = RelativePath,
            ["scope"] = "Usi rilevati nei file salvati: layer Regioni, incontri MZ, parametri plugin, luci Community Lighting e noPassRegions delle abilità. Script e riferimenti dinamici possono richiedere annotazioni manuali. Le bozze aperte sono conteggiate solo nello strumento corrente." };
    }

    public async Task<JsonObject> SaveAsync(string root, JsonObject request, bool remove = false)
    {
        var (data, hash) = await ReadAsync(root);
        if (!request.ContainsKey("hash") || request["hash"]?.GetValue<string>() != hash)
            throw new InvalidOperationException("Il registry è cambiato in un altro editor. Ricarica la palette prima di salvare; i campi digitati restano disponibili.");
        if (request["id"] is not JsonValue idNode || !idNode.TryGetValue<int>(out var id) || id is < 1 or > 255)
            throw new JsonException("L’ID Regione deve essere compreso fra 1 e 255. Lo zero indica nessuna Regione.");
        var key = id.ToString(CultureInfo.InvariantCulture);
        if (remove)
        {
            if (!data.Remove(key)) throw new InvalidOperationException("La Regione non ha una definizione da rimuovere.");
        }
        else
        {
            var entry = data[key] as JsonObject ?? new JsonObject();
            entry["name"] = Text(request, "name", 100, required: true); entry["description"] = Text(request, "description", 2000, multiline: true);
            entry["category"] = Text(request, "category", 80); entry["owner"] = Text(request, "owner", 100);
            var color = Text(request, "color", 7);
            if (!Regex.IsMatch(color, "^#[a-fA-F0-9]{6}$")) throw new JsonException("Usa un colore nel formato #RRGGBB.");
            entry["color"] = color.ToUpperInvariant();
            entry["reserved"] = request["reserved"]?.GetValue<bool>() ?? false;
            entry["systems"] = ReadSystems(request).DeepClone();
            if (data[key] is null) data[key] = entry;
        }
        Validate(data);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, Options);
        if (bytes.Length > MaximumBytes) throw new JsonException("Registry troppo grande (massimo 1 MB).");
        var coordinator = writes ?? new ProjectWriteCoordinator(files);
        if (writes is null) coordinator.OpenProject(root);
        await coordinator.WriteAsync(new() { ProjectRoot = root, TargetPath = Path.Combine(root, RelativePath), Contents = bytes,
            ExpectedContentHash = hash, Operation = hash is null ? ProjectWriteOperation.CreateNew : ProjectWriteOperation.ReplaceExisting, ValidateJson = true });
        return await LoadAsync(root);
    }

    private async Task<(JsonObject Data, string? Hash)> ReadAsync(string root)
    {
        var path = Path.Combine(root, RelativePath);
        if (!files.FileExists(path)) return (new(), null);
        if (files.GetFileLength(path) > MaximumBytes) throw new JsonException("regions.json supera 1 MB.");
        var bytes = await files.ReadAllBytesAsync(path);
        // Enumerate first: JsonNode materialization alone can hide duplicate/aliased IDs.
        using var parsed = JsonDocument.Parse(bytes);
        if (parsed.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("regions.json deve essere un oggetto indicizzato per ID.");
        var ids = new HashSet<int>();
        foreach (var p in parsed.RootElement.EnumerateObject())
            if (!int.TryParse(p.Name, out var id) || id is < 1 or > 255 || p.Name != id.ToString(CultureInfo.InvariantCulture) || !ids.Add(id))
                throw new JsonException($"ID Regione non valido o duplicato: {p.Name}.");
        var data = JsonNode.Parse(bytes)!.AsObject(); Validate(data);
        return (data, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static void Validate(JsonObject data)
    {
        foreach (var (id, value) in data)
        {
            if (value is not JsonObject entry) throw new JsonException($"La definizione della Regione {id} deve essere un oggetto.");
            Text(entry, "name", 100); Text(entry, "category", 80); Text(entry, "owner", 100); Text(entry, "description", 2000, multiline: true);
            if (entry["color"] is not null && !Regex.IsMatch(Text(entry, "color", 7), "^#[a-fA-F0-9]{6}$")) throw new JsonException($"Colore non valido nella Regione {id}.");
            if (entry["reserved"] is not null && (entry["reserved"] is not JsonValue flag || !flag.TryGetValue<bool>(out _))) throw new JsonException($"Stato riservata non valido nella Regione {id}.");
            ReadSystems(entry);
        }
    }
    private static JsonArray ReadSystems(JsonObject entry)
    {
        if (entry["systems"] is null) return new();
        if (entry["systems"] is not JsonArray { Count: <= 30 } systems) throw new JsonException("Indica al massimo 30 sistemi.");
        var result = new JsonArray(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in systems)
        {
            if (node is not JsonValue v || !v.TryGetValue<string>(out var text) || text.Trim().Length is < 1 or > 120 || text.Any(char.IsControl)) throw new JsonException("Nome del sistema non valido.");
            if (seen.Add(text.Trim())) result.Add(text.Trim());
        }
        return result;
    }
    private static string Text(JsonObject entry, string key, int max, bool required = false, bool multiline = false)
    {
        if (entry[key] is null) { if (required) throw new JsonException($"Campo {key} obbligatorio."); return ""; }
        if (entry[key] is not JsonValue v || !v.TryGetValue<string>(out var value)) throw new JsonException($"Campo {key} non valido.");
        value = value.Trim();
        if (value.Length > max || required && value.Length == 0 || value.Any(c => char.IsControl(c) && !(multiline && c is '\r' or '\n' or '\t'))) throw new JsonException($"Campo {key} non valido (massimo {max} caratteri).");
        return value;
    }
    public static string DefaultColor(int id)
    {
        if (id == 0) return "#64748B";
        var hue = id * 137.508 % 360; const double s = .60, l = .55;
        var a = s * Math.Min(l, 1 - l);
        int Channel(int n) { var k = (n + hue / 30) % 12; return (int)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)))); }
        return $"#{Channel(0):X2}{Channel(8):X2}{Channel(4):X2}";
    }
}
