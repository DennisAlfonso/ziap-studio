using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

public sealed class MapMaterialLibrarySession(JsonObject data, string? hash)
{
    public JsonObject Data { get; internal set; } = data;
    public string? Hash { get; internal set; } = hash;
    public bool Saving { get; internal set; }
}

/// <summary>Project-local reusable tiles and map stamps, independent of map drafts.</summary>
public sealed class MapMaterialLibraryService(FileSystemService files, AtomicJsonFileWriter? writer,
    ProjectWriteCoordinator? coordinator, MapDrawingSafetyGuard safety)
{
    public const string RelativePath = ".ziap/map-material-library.json";
    public const string Schema = "ziap.map-material-library/v1";
    private const int MaximumBytes = 32 * 1024 * 1024;

    public async Task<MapMaterialLibrarySession> LoadAsync(string root)
    {
        var path = Path.Combine(root, RelativePath);
        if (!files.FileExists(path)) return new(new() { ["schema"] = Schema, ["entries"] = new JsonArray() }, null);
        if (files.GetFileLength(path) > MaximumBytes) throw new JsonException("Biblioteca troppo grande.");
        var bytes = await files.ReadAllBytesAsync(path);
        var data = JsonNode.Parse(bytes)?.AsObject() ?? throw new JsonException("Biblioteca non valida.");
        Validate(data);
        return new(data, Hash(bytes));
    }

    public object State(string root, MapMaterialLibrarySession session, JsonArray tilesets) => new
    {
        hash = session.Hash,
        entries = session.Data["entries"],
        issues = session.Data["entries"]!.AsArray().OfType<JsonObject>().ToDictionary(
            e => e["id"]!.GetValue<string>(), e => SourceIssue(root, e, tilesets))
    };

    public async Task MutateAsync(string root, MapMaterialLibrarySession session, JsonObject request, JsonArray tilesets)
    {
        safety.AssertEditable();
        if (session.Saving) throw new InvalidOperationException("Attendi il salvataggio della biblioteca.");
        if (request["hash"]?.GetValue<string>() != session.Hash) throw new ExternalDocumentModificationException("Biblioteca aggiornata: ricaricala prima di riprovare.");
        session.Saving = true;
        try
        {
            var next = session.Data.DeepClone().AsObject();
            var entries = next["entries"]!.AsArray();
            var operation = request["operation"]?.GetValue<string>();
            if (operation == "add")
            {
                if (entries.Count >= 500) throw new InvalidOperationException("La biblioteca può contenere al massimo 500 elementi.");
                var kind = request["kind"]?.GetValue<string>();
                if (kind is not ("stamp" or "material")) throw new JsonException("Tipo di elemento non valido.");
                var entry = new JsonObject
                {
                    ["id"] = Guid.NewGuid().ToString("N"), ["kind"] = kind,
                    ["name"] = Text(request, "name", 100, true), ["category"] = Text(request, "category", 80),
                    ["favorite"] = request["favorite"]?.GetValue<bool>() ?? kind == "material",
                    ["payload"] = request["payload"]?.DeepClone() ?? throw new JsonException("Contenuto dell'elemento mancante.")
                };
                var (width, height, cells) = ReadPayload(entry);
                var baseId = cells.FirstOrDefault(c => c.TileId != 0)?.TilesetId ?? tilesets.OfType<JsonObject>().First()["id"]!.GetValue<int>();
                var native = new JsonObject { ["width"] = width, ["height"] = height, ["tilesetId"] = baseId, ["scrollType"] = 0,
                    ["data"] = new JsonArray(Enumerable.Repeat(0, width * height * 6).Select(n => (JsonNode?)JsonValue.Create(n)).ToArray()) };
                FusionMapRuntimeService.Compile(native, tilesets, 48, cells);
                var sources = new JsonObject();
                foreach (var id in cells.Where(c => c.TileId != 0).Select(c => c.TilesetId).Distinct()) sources[id.ToString()] = tilesets[id]!["tilesetNames"]!.DeepClone();
                entry["sourceNames"] = sources;
                entries.Add(entry);
            }
            else if (operation is "edit" or "remove")
            {
                var id = request["id"]?.GetValue<string>();
                var entry = entries.OfType<JsonObject>().SingleOrDefault(e => e["id"]!.GetValue<string>() == id) ?? throw new InvalidOperationException("Elemento non più disponibile: ricarica la biblioteca.");
                if (operation == "remove") entries.Remove(entry);
                else
                {
                    if (request.ContainsKey("name")) entry["name"] = Text(request, "name", 100, true);
                    if (request.ContainsKey("category")) entry["category"] = Text(request, "category", 80);
                    if (request.ContainsKey("favorite")) entry["favorite"] = request["favorite"]!.GetValue<bool>();
                }
            }
            else throw new JsonException("Operazione biblioteca non valida.");

            Validate(next);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(next, new JsonSerializerOptions(JsonSerializerOptions.Default) { WriteIndented = true });
            if (bytes.Length > MaximumBytes) throw new JsonException("Biblioteca troppo grande.");
            safety.AssertEditable();
            var path = Path.Combine(root, RelativePath);
            if (coordinator is not null)
                await coordinator.WriteAsync(new() { ProjectRoot = root, TargetPath = path, Contents = bytes,
                    Operation = session.Hash is null ? ProjectWriteOperation.CreateNew : ProjectWriteOperation.ReplaceExisting,
                    ExpectedContentHash = session.Hash, BeforeCommitCheck = safety.AssertEditable });
            else if (writer is null) throw new InvalidOperationException("Salvataggio protetto della biblioteca non disponibile.");
            else if (session.Hash is null) await writer.WriteNewAsync(path, bytes);
            else await writer.WriteAsync(path, bytes, session.Hash);
            session.Data = next; session.Hash = Hash(bytes);
        }
        finally { session.Saving = false; }
    }

    private static void Validate(JsonObject data)
    {
        if (data["schema"]?.GetValue<string>() != Schema || data["entries"] is not JsonArray entries || entries.Count > 500) throw new JsonException("Formato della biblioteca non supportato.");
        var ids = new HashSet<string>(); var total = 0;
        foreach (var node in entries)
        {
            if (node is not JsonObject entry || !Guid.TryParse(entry["id"]?.GetValue<string>(), out _) || !ids.Add(entry["id"]!.GetValue<string>())) throw new JsonException("Identità di un elemento non valida o duplicata.");
            Text(entry, "name", 100, true); Text(entry, "category", 80);
            if (entry["favorite"] is not JsonValue flag || !flag.TryGetValue<bool>(out _)) throw new JsonException("Stato preferito non valido.");
            var (_, _, cells) = ReadPayload(entry); total += cells.Count;
            if (total > 1_000_000) throw new JsonException("La biblioteca contiene troppi tile. Rimuovi gli elementi non necessari.");
            if (entry["sourceNames"] is not JsonObject sources) throw new JsonException("Sorgenti dell'elemento mancanti.");
            foreach (var (id, names) in sources)
                if (!int.TryParse(id, out var set) || set is < 1 or > 9999 || names is not JsonArray { Count: 9 } sheets || sheets.Any(n => n is not JsonValue v || !v.TryGetValue<string>(out _))) throw new JsonException("Sorgenti dell'elemento non valide.");
            foreach (var cell in cells.Where(c => c.TileId != 0))
                if (sources[cell.TilesetId.ToString()] is not JsonArray) throw new JsonException("Una sorgente dell'elemento non è registrata.");
        }
    }

    private static (int Width, int Height, List<FusionMapCell> Cells) ReadPayload(JsonObject entry)
    {
        var payload = entry["payload"] as JsonObject ?? throw new JsonException("Contenuto biblioteca non valido.");
        var cells = new List<FusionMapCell>(); int width, height;
        void Cell(JsonNode? node, int x, int y, int z)
        {
            if (node is not JsonArray { Count: 2 } pair || pair[0] is not JsonValue a || !a.TryGetValue<int>(out var source) || source is < 1 or > 9999 ||
                pair[1] is not JsonValue b || !b.TryGetValue<int>(out var tile) || !(tile is >= 0 and < 1024 or >= 1536 and < 1664 or >= 2048 and < 8192)) throw new JsonException("Tile della biblioteca non valido.");
            if (tile >= 2048)
            {
                var kind = (tile - 2048) / 48; var shape = (tile - 2048) % 48;
                var wall = tile is >= 4352 and < 5888 || tile >= 5888 && kind / 8 % 2 == 1;
                var waterfall = tile < 2816 && kind >= 4 && kind % 2 == 1;
                if (shape >= (waterfall ? 4 : wall ? 16 : 48)) throw new JsonException("Forma autotile della biblioteca non valida.");
            }
            cells.Add(new(x, y, z, source, tile));
        }
        if (entry["kind"]?.GetValue<string>() == "material")
        {
            if (payload["brush"] is not JsonArray rows || rows.Count is < 1 or > 256 || rows[0] is not JsonArray first || first.Count is < 1 or > 256 || payload["fixed"] is not JsonValue fixedFlag || !fixedFlag.TryGetValue<bool>(out _)) throw new JsonException("Pennello della biblioteca non valido.");
            width = first.Count; height = rows.Count;
            for (var y = 0; y < height; y++)
            {
                if (rows[y] is not JsonArray row || row.Count != width) throw new JsonException("Il pennello deve essere rettangolare.");
                for (var x = 0; x < width; x++) Cell(row[x], x, y, 0);
            }
        }
        else if (entry["kind"]?.GetValue<string>() == "stamp")
        {
            if (payload["schema"]?.GetValue<string>() != "ziap.map-clipboard/v1" || payload["width"] is not JsonValue w || !w.TryGetValue<int>(out width) || width is < 1 or > 256 ||
                payload["height"] is not JsonValue h || !h.TryGetValue<int>(out height) || height is < 1 or > 256 || payload["layers"] is not JsonArray { Count: >= 1 and <= 4 } layers) throw new JsonException("Stampo della biblioteca non valido.");
            var seen = new HashSet<int>();
            foreach (var layer in layers)
            {
                if (layer is not JsonObject l || l["z"] is not JsonValue zValue || !zValue.TryGetValue<int>(out var z) || z is < 0 or > 3 || !seen.Add(z) || l["cells"] is not JsonArray data || data.Count != width * height) throw new JsonException("Livelli dello stampo non validi.");
                for (var i = 0; i < data.Count; i++) Cell(data[i], i % width, i / width, z);
            }
        }
        else throw new JsonException("Tipo di elemento non supportato.");
        // Le quote del Traversal che accompagnano uno stampo: stesse regole del file di gioco, dentro l'area.
        if (payload["quotes"] is { } quotes)
            ZiapStudio.Services.Traversal.TraversalFile.ValidateEntry(quotes.DeepClone() as JsonObject ?? throw new JsonException("Quote dello stampo non valide."), width, height);
        return (width, height, cells);
    }

    private string? SourceIssue(string root, JsonObject entry, JsonArray tilesets)
    {
        var (_, _, cells) = ReadPayload(entry);
        foreach (var cell in cells.Where(c => c.TileId != 0).DistinctBy(c => (c.TilesetId, Slot(c.TileId))))
        {
            var id = cell.TilesetId; var slot = Slot(cell.TileId);
            if (id >= tilesets.Count || tilesets[id] is not JsonObject current) return $"Tileset {id} non più disponibile.";
            if (current["tilesetNames"] is not JsonArray { Count: 9 } names) return $"Fogli del tileset {id} non validi.";
            var name = names[slot]?.GetValue<string>();
            if (name != entry["sourceNames"]![id.ToString()]![slot]?.GetValue<string>()) return $"La grafica del tileset {id} è cambiata. Ricrea l'elemento dalla nuova sorgente.";
            if (string.IsNullOrEmpty(name) || !Tilesets.TilesetEditSession.ValidImageName(name)) return $"Foglio del tileset {id} non assegnato o non valido.";
            if (!files.FileExists(Path.Combine(root, "img/tilesets", name + ".png")) && !files.FileExists(Path.Combine(root, "img/tilesets", name + ".png_"))) return $"{name}.png non trovato in {Path.Combine(root, "img/tilesets")}.";
        }
        return null;
    }

    private static int Slot(int id) => id < 1024 ? 5 + id / 256 : id < 2048 ? 4 : id < 2816 ? 0 : id < 4352 ? 1 : id < 5888 ? 2 : 3;
    private static string Text(JsonObject node, string key, int maximum, bool required = false)
    {
        var value = node[key]?.GetValue<string>()?.Trim() ?? "";
        if (value.Length > maximum || required && value.Length == 0 || value.Any(char.IsControl)) throw new JsonException($"Campo {key} non valido.");
        return value;
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
