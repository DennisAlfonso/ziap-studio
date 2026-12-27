using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

public sealed record PsychicUsage(int MapId, int EventId, string EventName);

/// <summary>
/// Catalogo delle definizioni di Risonanza Psichica: data/FHD_PsychicResonance.json e i titoli nella sezione 55 di
/// locales/*/plugin.json. Cambia soltanto il rompicapo o la chiave toccati, il resto dei file resta byte per byte.
/// </summary>
public sealed class PsychicResonanceCatalogService(FileSystemService files, AtomicJsonFileWriter? writer,
    ProjectWriteCoordinator? coordinator, MapDrawingSafetyGuard safety)
{
    public const string ContractMarker = "FHD_PSYRES_CONTRACT_V1";
    public const string Section = "FHD_PsychicResonance";
    private const string PluginPath = "js/plugins/zenkaiDevPlugins/FHD_PsychicTerminal.js";
    private static readonly string[] Languages = ["it", "en", "de", "jp"];
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Database(string root) => Path.Combine(root, "data", "FHD_PsychicResonance.json");
    private static string Locale(string root, string language) => Path.Combine(root, "locales", language, "plugin.json");
    private static int Bom(byte[] bytes) => bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
    private static JsonNode Parse(byte[] bytes) => JsonNode.Parse(bytes.AsSpan(Bom(bytes)))!;
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>Stringa vuota se il progetto supporta il contratto; altrimenti il motivo, da mostrare.</summary>
    public async Task<string> UnsupportedReasonAsync(string root)
    {
        var plugin = Path.Combine(root, PluginPath);
        if (!files.FileExists(plugin) || !Encoding.UTF8.GetString(await files.ReadAllBytesAsync(plugin)).Contains(ContractMarker, StringComparison.Ordinal))
            return "Questo progetto non ha il plugin FHD_PsychicTerminal con il contratto v1: aggiorna il gioco.";
        var plugins = Path.Combine(root, "js", "plugins.js");
        var list = files.FileExists(plugins) ? Encoding.UTF8.GetString(await files.ReadAllBytesAsync(plugins)) : "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(list, "\"name\":\"zenkaiDevPlugins/FHD_PsychicTerminal\",\"status\":true"))
            return "Attiva il plugin FHD_PsychicTerminal nel progetto.";
        if (!files.FileExists(Database(root))) return "Manca data/FHD_PsychicResonance.json.";
        try
        {
            var database = Parse(await files.ReadAllBytesAsync(Database(root)));
            if (database["schemaVersion"]?.GetValue<int>() != PsychicResonanceModel.SchemaVersion || database["sectors"]?.GetValue<int>() != PsychicResonanceModel.Sectors)
                return "Il database dei rompicapi ha uno schema che questa versione di Studio non conosce.";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return "Il database dei rompicapi non è leggibile."; }
        return "";
    }

    /// <summary>I terminali di tutte le mappe che usano un rompicapo. Complete è false se una mappa non si legge.</summary>
    public async Task<(Dictionary<string, List<PsychicUsage>> Uses, bool Complete)> UsageAsync(string root)
    {
        var uses = new Dictionary<string, List<PsychicUsage>>(StringComparer.Ordinal);
        var complete = true;
        foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "data"), "Map*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(path)[3..];
            if (!int.TryParse(name, out var mapId)) continue;
            try
            {
                var map = Parse(await files.ReadAllBytesAsync(path));
                foreach (var e in (map["events"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    if (MapPrefabService.ReadTerminal(e) is not { } terminal || terminal.PuzzleId.Length == 0) continue;
                    if (!uses.TryGetValue(terminal.PuzzleId, out var list)) uses[terminal.PuzzleId] = list = [];
                    list.Add(new(mapId, e["id"]!.GetValue<int>(), e["name"]!.GetValue<string>()));
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException or NullReferenceException) { complete = false; }
        }
        return (uses, complete);
    }

    private async Task<JsonObject> TitlesAsync(string root)
    {
        var path = Locale(root, "it");
        if (!files.FileExists(path)) return [];
        var document = Parse(await files.ReadAllBytesAsync(path)).AsArray();
        var section = document.OfType<JsonObject>().FirstOrDefault(s => s["name"]?.GetValue<string>() == Section);
        return section?["strings"]?[0]?.DeepClone() as JsonObject ?? [];
    }

    public async Task<JsonObject> LoadAsync(string root, bool usage = true)
    {
        var reason = await UnsupportedReasonAsync(root);
        if (reason.Length > 0) return new() { ["supported"] = false, ["reason"] = reason, ["puzzles"] = new JsonArray() };
        var bytes = await files.ReadAllBytesAsync(Database(root));
        var titles = await TitlesAsync(root);
        var (uses, complete) = usage ? await UsageAsync(root) : (new Dictionary<string, List<PsychicUsage>>(), true);
        var result = new JsonArray();
        foreach (var puzzle in Parse(bytes)["puzzles"]!.AsArray().OfType<JsonObject>())
        {
            var id = puzzle["id"]?.GetValue<string>() ?? "";
            var errors = PsychicResonanceModel.Validate(puzzle);
            var key = puzzle["titleKey"]?.GetValue<string>() ?? "";
            var title = titles[key]?.GetValue<string>();
            var moves = errors.Count == 0 ? await Task.Run(() => PsychicResonanceModel.Optimal(puzzle)) : null;
            var all = errors.ToList();
            if (string.IsNullOrWhiteSpace(title)) all.Add("Manca il nome italiano.");
            if (errors.Count == 0 && moves is null) all.Add("Non si può risolvere.");
            result.Add(new JsonObject
            {
                ["definition"] = puzzle.DeepClone(), ["id"] = id, ["title"] = string.IsNullOrWhiteSpace(title) ? id : title,
                ["baseline"] = PsychicResonanceModel.Baseline.Contains(id), ["valid"] = all.Count == 0,
                ["errors"] = new JsonArray(all.Select(e => (JsonNode)e).ToArray()),
                // Il numero di mosse dei livelli di playtest non si mostra: il Game Director non deve vederlo prima di provarli.
                ["moves"] = PsychicResonanceModel.Baseline.Contains(id) ? null : moves,
                ["uses"] = new JsonArray((uses.GetValueOrDefault(id) ?? []).Select(u => (JsonNode)new JsonObject { ["mapId"] = u.MapId, ["eventId"] = u.EventId, ["name"] = u.EventName }).ToArray())
            });
        }
        return new() { ["supported"] = true, ["reason"] = "", ["hash"] = Hash(bytes), ["usageComplete"] = complete, ["puzzles"] = result };
    }

    public async Task<JsonObject?> PuzzleAsync(string root, string id) =>
        files.FileExists(Database(root))
            ? Parse(await files.ReadAllBytesAsync(Database(root)))["puzzles"]!.AsArray().OfType<JsonObject>().FirstOrDefault(p => p["id"]?.GetValue<string>() == id)?.DeepClone().AsObject()
            : null;

    /// <summary>Completa e controlla una bozza. Restituisce gli errori e, se è valida, le mosse minime.</summary>
    public static (IReadOnlyList<string> Errors, int? Moves) Check(JsonObject puzzle, string title, CancellationToken cancel = default)
    {
        var errors = PsychicResonanceModel.Validate(puzzle).ToList();
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 60 || title.Any(char.IsControl)) errors.Add("Scrivi il nome in italiano (al massimo 60 caratteri).");
        if (errors.Count > 0) return (errors, null);
        var moves = PsychicResonanceModel.Optimal(puzzle, cancel);
        if (moves is null) errors.Add("Da queste fasi il bersaglio non si raggiunge: cambia fasi o legami.");
        return (errors, moves);
    }

    /// <summary>
    /// Salva una definizione nuova (id vuoto) o modificata: prima il titolo, poi il database. Se la seconda scrittura
    /// fallisce resta solo una chiave inutilizzata.
    /// </summary>
    public async Task<string> SaveAsync(string root, JsonObject draft, string title, string expectedHash)
    {
        safety.AssertEditable();
        if (await UnsupportedReasonAsync(root) is { Length: > 0 } reason) throw new InvalidOperationException(reason);
        var bytes = await files.ReadAllBytesAsync(Database(root));
        if (Hash(bytes) != expectedHash) throw new ExternalDocumentModificationException("Il database dei rompicapi è cambiato: ricarica il catalogo. La bozza resta qui.");
        var puzzles = Parse(bytes)["puzzles"]!.AsArray().OfType<JsonObject>().ToList();
        var puzzle = draft.DeepClone().AsObject();
        var id = puzzle["id"]?.GetValue<string>() ?? "";
        var index = puzzles.FindIndex(p => p["id"]?.GetValue<string>() == id);
        if (id.Length > 0 && index < 0) throw new InvalidOperationException("Quel rompicapo non c'è più nel database.");
        if (PsychicResonanceModel.Baseline.Contains(id)) throw new InvalidOperationException("I sei livelli di playtest non si modificano: duplicali.");
        if (index < 0)
        {
            id = "rp-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            puzzle["id"] = id;
            puzzle["titleKey"] = id.Replace("-", "") + "Title";
            puzzle["order"] = puzzles.Count == 0 ? 1 : puzzles.Max(p => p["order"]?.GetValue<int>() ?? 0) + 1;
            puzzle["tutorialKeys"] ??= new JsonArray();
        }
        else
        {
            // Identità e posizione restano quelle salvate; i campi che Studio non conosce si conservano.
            var merged = puzzles[index].DeepClone().AsObject();
            foreach (var (key, value) in puzzle) if (key is not ("id" or "titleKey" or "order")) merged[key] = value?.DeepClone();
            puzzle = merged;
        }
        var (errors, _) = await Task.Run(() => Check(puzzle, title));
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
        var others = (await TitlesAsync(root)).Where(p => p.Key.EndsWith("Title", StringComparison.Ordinal) && p.Key != (string)puzzle["titleKey"]!)
            .Where(p => puzzles.Any(o => o["titleKey"]?.GetValue<string>() == p.Key)).Select(p => p.Value?.GetValue<string>());
        if (others.Contains(title.Trim(), StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Esiste già un rompicapo con questo nome.");

        foreach (var language in Languages)
            await SetTextAsync(root, language, (string)puzzle["titleKey"]!, language == "it" ? title.Trim() : "", language == "it");

        var (items, close) = Elements(bytes, "puzzles");
        var text = Encoding.UTF8.GetBytes(puzzle.ToJsonString(Readable));
        var newline = bytes.AsSpan().IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n";
        byte[] output;
        if (index >= 0) output = [.. bytes[..items[index].Start], .. text, .. bytes[(items[index].Start + items[index].Length)..]];
        else
        {
            var at = items.Count == 0 ? close : items[^1].Start + items[^1].Length;
            output = [.. bytes[..at], .. Encoding.UTF8.GetBytes((items.Count == 0 ? "" : ",") + newline + "    "), .. text, .. bytes[at..]];
        }
        await WriteAsync(root, Database(root), bytes, output);
        return id;
    }

    /// <summary>Toglie una definizione che nessun terminale usa. Con una scansione incompleta non toglie nulla.</summary>
    public async Task DeleteAsync(string root, string id, string expectedHash)
    {
        safety.AssertEditable();
        if (PsychicResonanceModel.Baseline.Contains(id)) throw new InvalidOperationException("I sei livelli di playtest non si eliminano.");
        var bytes = await files.ReadAllBytesAsync(Database(root));
        if (Hash(bytes) != expectedHash) throw new ExternalDocumentModificationException("Il database dei rompicapi è cambiato: ricarica il catalogo.");
        var (uses, complete) = await UsageAsync(root);
        if (!complete) throw new InvalidOperationException("Non riesco a leggere tutte le mappe: per sicurezza non elimino.");
        if (uses.ContainsKey(id)) throw new InvalidOperationException("Il rompicapo è usato da almeno un terminale.");
        var index = Parse(bytes)["puzzles"]!.AsArray().ToList().FindIndex(p => p?["id"]?.GetValue<string>() == id);
        if (index < 0) throw new InvalidOperationException("Quel rompicapo non c'è più.");
        var (items, _) = Elements(bytes, "puzzles");
        var from = index > 0 ? items[index - 1].Start + items[index - 1].Length : items[index].Start;
        var to = index > 0 || items.Count == 1 ? items[index].Start + items[index].Length : items[index + 1].Start;
        await WriteAsync(root, Database(root), bytes, [.. bytes[..from], .. bytes[to..]]);
    }

    private static (List<(int Start, int Length)> Items, int Close) Elements(byte[] bytes, string property)
    {
        var skip = Bom(bytes);
        var reader = new Utf8JsonReader(bytes.AsSpan(skip));
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1 || !reader.ValueTextEquals(property)) continue;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) break;
            var items = new List<(int, int)>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                var start = (int)reader.TokenStartIndex; reader.Skip();
                items.Add((skip + start, (int)reader.BytesConsumed - start));
            }
            return (items, skip + (int)reader.TokenStartIndex);
        }
        throw new JsonException($"Manca l'elenco «{property}».");
    }

    // Aggiunge o cambia una sola chiave nella sezione 55, senza riscrivere il file.
    private async Task SetTextAsync(string root, string language, string key, string value, bool replace)
    {
        var path = Locale(root, language);
        if (!files.FileExists(path)) return;
        var bytes = await files.ReadAllBytesAsync(path);
        var output = WithText(bytes, key, value, replace) ?? throw new InvalidOperationException($"locales/{language}/plugin.json non ha la sezione {Section}.");
        if (!ReferenceEquals(output, bytes)) await WriteAsync(root, path, bytes, output);
    }

    /// <summary>Il file con la chiave aggiunta o cambiata; lo stesso array se non serve; null se manca la sezione.</summary>
    private static byte[]? WithText(byte[] bytes, string key, string value, bool replace)
    {
        var skip = Bom(bytes);
        var reader = new Utf8JsonReader(bytes.AsSpan(skip));
        var inSection = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.String && reader.CurrentDepth == 2 && reader.ValueTextEquals(Section)) inSection = true;
            if (!inSection || reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("strings")) continue;
            reader.Read(); reader.Read();
            if (reader.TokenType != JsonTokenType.StartObject) break;
            var depth = reader.CurrentDepth;
            var last = skip + (int)reader.BytesConsumed;
            var count = 0;
            while (reader.Read() && !(reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == depth))
            {
                var same = reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals(key);
                reader.Read();
                var start = skip + (int)reader.TokenStartIndex;
                reader.Skip();
                last = skip + (int)reader.BytesConsumed;
                count++;
                if (!same) continue;
                return replace ? [.. bytes[..start], .. Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Readable)), .. bytes[last..]] : bytes;
            }
            var newline = bytes.AsSpan().IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n";
            var insert = $"{(count > 0 ? "," : "")}{newline}        {JsonSerializer.Serialize(key, Readable)}: {JsonSerializer.Serialize(value, Readable)}";
            return [.. bytes[..last], .. Encoding.UTF8.GetBytes(insert), .. bytes[last..]];
        }
        return null;
    }

    private async Task WriteAsync(string root, string path, byte[] before, byte[] output)
    {
        _ = Parse(output);
        if (coordinator is not null)
            await coordinator.WriteAsync(new() { ProjectRoot = root, TargetPath = path, Contents = output, Operation = ProjectWriteOperation.ReplaceExisting,
                ExpectedContentHash = Hash(before), BeforeCommitCheck = safety.AssertEditable });
        else if (writer is null) throw new InvalidOperationException("Scrittura non configurata.");
        else await writer.WriteAsync(path, output, Hash(before));
    }
}
