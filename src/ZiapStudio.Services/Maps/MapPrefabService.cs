using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

public sealed record MapPrefabItem(int Id, string Name, int X, int Y, int? SwitchId, bool Editable, bool Removable, bool Animated);

/// <summary>Il record di un terminale Risonanza Psichica letto dai commenti dell'evento (contratto v1).</summary>
public sealed record PsychicTerminalRecord(string InstanceId, string PuzzleId, int? TargetEventId, string? Channel, bool Supported);

/// <summary>
/// Eventi prefabbricati di Disegno. È l'unico punto in cui lo Studio scrive in MapNNN.json da Disegno: cambia
/// soltanto l'elemento dell'evento toccato, il resto del file resta byte per byte.
/// </summary>
public sealed class MapPrefabService(FileSystemService files, AtomicJsonFileWriter? writer,
    ProjectWriteCoordinator? coordinator, MapDrawingSafetyGuard safety)
{
    public const string HookshotComment = "CGMZDT hookshot";
    public const string HookshotImage = "GadgetWeapon/$Tool_Stake";
    public const int DefaultRange = 8;
    public const string TerminalHeader = "FHD_PsychicTerminal v1";
    public const string TerminalImage = "!Crystal";
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static string MapFile(string root, int mapId) => Path.Combine(root, "data", $"Map{mapId:000}.json");
    private static JsonNode Parse(byte[] bytes) => JsonNode.Parse(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes.AsSpan(3) : bytes.AsSpan())!;

    public async Task<JsonObject> MapAsync(string root, int mapId) => Parse(await files.ReadAllBytesAsync(MapFile(root, mapId))).AsObject();

    private static IEnumerable<JsonObject> Commands(JsonObject e) =>
        e["pages"]!.AsArray().OfType<JsonObject>().SelectMany(p => p["list"]!.AsArray().OfType<JsonObject>());
    private static bool IsComment(JsonObject c) => c["code"]!.GetValue<int>() is 108 or 408;
    public static bool IsHookshot(JsonObject e) => Commands(e).Any(c => IsComment(c) && c["parameters"]![0]!.ToString().Trim() == HookshotComment);

    private static List<string> FirstPageComments(JsonObject e) => ((e["pages"] as JsonArray)?.FirstOrDefault()?["list"] as JsonArray)?.OfType<JsonObject>()
        .Where(IsComment).Select(c => c["parameters"]![0]!.ToString().Trim()).ToList() ?? [];

    /// <summary>null se l'evento non è un terminale.</summary>
    public static PsychicTerminalRecord? ReadTerminal(JsonObject e)
    {
        var lines = FirstPageComments(e);
        var start = lines.FindIndex(l => l.StartsWith("FHD_PsychicTerminal", StringComparison.Ordinal));
        if (start < 0) return null;
        string Value(string key) => lines.Skip(start + 1).FirstOrDefault(l => l.StartsWith(key + ":", StringComparison.Ordinal))?[(key.Length + 1)..].Trim() ?? "";
        var target = Regex.Match(Value("target"), "^([0-9]+) ([A-D])$");
        return new(Value("instance"), Value("puzzle"), target.Success ? int.Parse(target.Groups[1].Value) : null,
            target.Success ? target.Groups[2].Value : null, lines[start] == TerminalHeader);
    }

    public static bool IsTerminal(JsonObject e) => ReadTerminal(e) is not null;

    /// <summary>Puro: una pagina sola con i commenti del record e lo Script vuoto. Solo questi si cambiano da qui.</summary>
    public static bool IsPureTerminal(JsonObject e) => e["pages"]!.AsArray().Count == 1 && ReadTerminal(e) is { Supported: true } && Commands(e).All(c =>
        c["code"]!.GetValue<int>() == 0 || c["code"]!.GetValue<int>() == 355 && string.IsNullOrWhiteSpace(c["parameters"]![0]!.ToString()) ||
        IsComment(c) && Regex.IsMatch(c["parameters"]![0]!.ToString().Trim(), "^(FHD_PsychicTerminal v1|(instance|puzzle|target):.*)$"));

    public static string NewInstanceId() => "pr-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    private static JsonArray TerminalCommands(string instanceId, string puzzleId, int? targetEventId, string? channel)
    {
        JsonObject Command(int code, params JsonNode?[] parameters) => new() { ["code"] = code, ["indent"] = 0, ["parameters"] = new JsonArray(parameters) };
        var target = targetEventId is { } id ? $"{id} {channel}" : "none";
        return [Command(108, TerminalHeader), Command(408, "instance: " + instanceId), Command(408, "puzzle: " + puzzleId),
            Command(408, "target: " + target), Command(355, ""), Command(0)];
    }

    /// <summary>Scrive il record e la grafica in un terminale puro (o nuovo); nome, posto e interruttore come ogni prefabbricato.</summary>
    public static JsonObject Terminal(JsonObject? source, int id, string name, int x, int y, int? switchId, bool? animated,
        string instanceId, string puzzleId, int? targetEventId, string? channel, string graphic, int graphicIndex)
    {
        if (!Regex.IsMatch(instanceId, "^pr-[0-9a-f]{16}$")) throw new InvalidOperationException("Identificatore del terminale non valido.");
        if (!Regex.IsMatch(puzzleId, "^[A-Za-z][A-Za-z0-9_-]*$")) throw new InvalidOperationException("Scegli un rompicapo.");
        if (targetEventId is not null && channel is not ("A" or "B" or "C" or "D")) throw new InvalidOperationException("Scegli il Self Switch del collegamento.");
        if (graphic.Length is 0 or > 100 || graphic.Contains('\\') || graphic.Contains("..") || graphic.StartsWith('/')) throw new InvalidOperationException("Grafica non valida.");
        if (graphicIndex is < 0 or > 7) throw new InvalidOperationException("Grafica non valida.");
        var e = source?.DeepClone().AsObject();
        if (e is null)
        {
            e = NewHookshot(id, name, x, y, null, false);
            var page = e["pages"]![0]!.AsObject();
            page["directionFix"] = true; page["stepAnime"] = false;
        }
        var first = e["pages"]![0]!.AsObject();
        first["list"] = TerminalCommands(instanceId, puzzleId, targetEventId, channel);
        first["image"]!["characterName"] = graphic; first["image"]!["characterIndex"] = graphicIndex;
        return Updated(e, name, x, y, switchId, animated);
    }

    public static IReadOnlyList<MapPrefabItem> Terminals(JsonObject map) => map["events"]!.AsArray().OfType<JsonObject>().Where(IsTerminal).Select(e =>
    {
        var pages = e["pages"]!.AsArray(); var single = pages.Count == 1; var conditions = pages[0]!["conditions"]!; var pure = IsPureTerminal(e);
        return new MapPrefabItem(e["id"]!.GetValue<int>(), e["name"]!.GetValue<string>(), e["x"]!.GetValue<int>(), e["y"]!.GetValue<int>(),
            single && conditions["switch1Valid"]!.GetValue<bool>() ? conditions["switch1Id"]!.GetValue<int>() : null, pure, pure,
            pages[0]!["stepAnime"]?.GetValue<bool>() == true);
    }).ToList();

    /// <summary>Problemi di un terminale sulla sua mappa; elenco vuoto se è collegato bene (o senza collegamento).</summary>
    public static IReadOnlyList<string> TerminalProblems(JsonObject map, JsonObject e, IReadOnlySet<string> validPuzzles)
    {
        var record = ReadTerminal(e)!; var problems = new List<string>();
        if (!record.Supported) problems.Add("Versione del terminale non supportata.");
        var events = map["events"]!.AsArray();
        if (events.OfType<JsonObject>().Any(o => o["id"]!.GetValue<int>() != e["id"]!.GetValue<int>() && ReadTerminal(o)?.InstanceId == record.InstanceId))
            problems.Add("Identità ripetuta (copia incollata in RPG Maker): duplicalo da qui ed elimina la copia.");
        if (!validPuzzles.Contains(record.PuzzleId)) problems.Add("Il rompicapo assegnato manca o non è valido.");
        if (record.TargetEventId is { } target)
        {
            if (target >= events.Count || events[target] is not JsonObject other) problems.Add($"L'evento collegato {target} non c'è più.");
            else if (!HasSwitchPage(other, record.Channel!)) problems.Add($"L'evento «{other["name"]}» non ha una pagina con Self Switch {record.Channel}.");
        }
        return problems;
    }

    public static bool HasSwitchPage(JsonObject e, string channel) => e["pages"]!.AsArray().Any(p =>
        p!["conditions"]!["selfSwitchValid"]!.GetValue<bool>() && p["conditions"]!["selfSwitchCh"]!.GetValue<string>() == channel);

    public static IReadOnlyList<MapPrefabItem> Hookshots(JsonObject map) => map["events"]!.AsArray().OfType<JsonObject>().Where(IsHookshot).Select(e =>
    {
        var pages = e["pages"]!.AsArray(); var single = pages.Count == 1; var conditions = pages[0]!["conditions"]!;
        // Si elimina solo un Hookshot puro: se qualcuno gli ha aggiunto altro in RPG Maker, si toglie da lì.
        var pure = single && Commands(e).All(c => c["code"]!.GetValue<int>() == 0 || IsComment(c) && c["parameters"]![0]!.ToString().Trim() == HookshotComment);
        return new MapPrefabItem(e["id"]!.GetValue<int>(), e["name"]!.GetValue<string>(), e["x"]!.GetValue<int>(), e["y"]!.GetValue<int>(),
            single && conditions["switch1Valid"]!.GetValue<bool>() ? conditions["switch1Id"]!.GetValue<int>() : null, single, pure,
            pages[0]!["stepAnime"]?.GetValue<bool>() == true);
    }).ToList();

    public static JsonObject NewHookshot(int id, string name, int x, int y, int? switchId, bool animated = true)
    {
        var e = JsonNode.Parse("""
            {"id":0,"name":"","note":"","pages":[{"conditions":{"actorId":1,"actorValid":false,"itemId":1,"itemValid":false,"selfSwitchCh":"A","selfSwitchValid":false,"switch1Id":1,"switch1Valid":false,"switch2Id":1,"switch2Valid":false,"variableId":1,"variableValid":false,"variableValue":0},"directionFix":true,"image":{"characterIndex":0,"characterName":"","direction":2,"pattern":1,"tileId":0},"list":[{"code":108,"indent":0,"parameters":[""]},{"code":0,"indent":0,"parameters":[]}],"moveFrequency":3,"moveRoute":{"list":[{"code":0,"parameters":[]}],"repeat":true,"skippable":false,"wait":false},"moveSpeed":3,"moveType":0,"priorityType":1,"stepAnime":false,"through":false,"trigger":0,"walkAnime":false}],"x":0,"y":0}
            """)!.AsObject();
        e["id"] = id; e["pages"]![0]!["image"]!["characterName"] = HookshotImage; e["pages"]![0]!["list"]![0]!["parameters"]![0] = HookshotComment;
        return Updated(e, name, x, y, switchId, animated);
    }

    /// <summary>Cambia nome, posto e interruttore; ogni altra cosa dell'evento resta.</summary>
    public static JsonObject Updated(JsonObject source, string name, int x, int y, int? switchId, bool? animated = null)
    {
        var e = source.DeepClone().AsObject();
        name = name.Trim();
        if (name.Length is 0 or > 100 || name.Any(char.IsControl)) throw new InvalidOperationException("Scrivi un nome (al massimo 100 caratteri).");
        if (switchId is < 1) throw new InvalidOperationException("Interruttore non valido.");
        e["name"] = name; e["x"] = x; e["y"] = y;
        if (e["pages"]!.AsArray().Count == 1)
        {
            var conditions = e["pages"]![0]!["conditions"]!.AsObject();
            conditions["switch1Valid"] = switchId is not null;
            if (switchId is { } s) conditions["switch1Id"] = s;
            // «Passo-passo» di RPG Maker: la grafica si anima anche da ferma.
            if (animated is { } step) e["pages"]![0]!["stepAnime"] = step;
        }
        return e;
    }

    /// <summary>Gli elementi dell'array "events" con la loro posizione nel file.</summary>
    private static (List<(int Start, int Length)> Items, int Close) Spans(byte[] bytes)
    {
        var skip = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
        var reader = new Utf8JsonReader(bytes.AsSpan(skip));
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1 || !reader.ValueTextEquals("events")) continue;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) break;
            var items = new List<(int, int)>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                var start = (int)reader.TokenStartIndex; reader.Skip();
                items.Add((skip + start, (int)reader.BytesConsumed - start));
            }
            return (items, skip + (int)reader.TokenStartIndex);
        }
        throw new JsonException("La mappa non ha l'elenco degli eventi.");
    }

    /// <summary>Il primo posto libero, come fa RPG Maker.</summary>
    public static int FreeId(JsonObject map)
    {
        var events = map["events"]!.AsArray();
        for (var i = 1; i < events.Count; i++) if (events[i] is null) return i;
        return Math.Max(1, events.Count);
    }

    /// <summary>Scrive l'evento id (null lo toglie) solo se nel file è ancora <paramref name="expected"/>.</summary>
    public async Task WriteAsync(string root, int mapId, int id, JsonObject? expected, JsonObject? next)
    {
        safety.AssertEditable();
        var path = MapFile(root, mapId);
        var bytes = await files.ReadAllBytesAsync(path);
        var events = Parse(bytes)["events"]!.AsArray();
        if (!JsonNode.DeepEquals(id < events.Count ? events[id] : null, expected))
            throw new ExternalDocumentModificationException("L'evento è cambiato nel file: ricarica la mappa e riprova.");
        if (next is not null)
        {
            var width = Parse(bytes)["width"]!.GetValue<int>(); var height = Parse(bytes)["height"]!.GetValue<int>();
            int x = next["x"]!.GetValue<int>(), y = next["y"]!.GetValue<int>();
            if (x < 0 || y < 0 || x >= width || y >= height) throw new InvalidOperationException("Il punto è fuori dalla mappa.");
        }
        var (items, close) = Spans(bytes);
        var text = Encoding.UTF8.GetBytes(next?.ToJsonString(Compact) ?? "null");
        byte[] output;
        // Togliere l'ultimo posto lo accorcia: così annullare un'aggiunta riporta il file com'era.
        if (next is null && id > 0 && id == items.Count - 1) output = [.. bytes[..(items[id - 1].Start + items[id - 1].Length)], .. bytes[(items[id].Start + items[id].Length)..]];
        else if (id < items.Count) output = [.. bytes[..items[id].Start], .. text, .. bytes[(items[id].Start + items[id].Length)..]];
        else if (id == items.Count && next is not null)
        {
            var at = items.Count == 0 ? close : items[^1].Start + items[^1].Length;
            output = [.. bytes[..at], .. Encoding.UTF8.GetBytes(items.Count == 0 ? "" : ",\n"), .. text, .. bytes[at..]];
        }
        else if (next is null) return;
        else throw new InvalidOperationException("ID evento non valido.");
        _ = Parse(output);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (coordinator is not null)
            await coordinator.WriteAsync(new() { ProjectRoot = root, TargetPath = path, Contents = output, Operation = ProjectWriteOperation.ReplaceExisting,
                ExpectedContentHash = hash, BeforeCommitCheck = safety.AssertEditable });
        else if (writer is null) throw new InvalidOperationException("Scrittura delle mappe non configurata.");
        else await writer.WriteAsync(path, output, hash);
    }

    public async Task<IReadOnlyList<string>> SwitchesAsync(string root)
    {
        var path = Path.Combine(root, "data", "System.json");
        return files.FileExists(path) ? (Parse(await files.ReadAllBytesAsync(path))["switches"] as JsonArray)?.Select(n => n?.ToString() ?? "").ToList() ?? [] : [];
    }

    /// <summary>La portata del rampino in caselle, dai parametri di CGMZ_DungeonTools.</summary>
    public async Task<int> RangeAsync(string root)
    {
        var path = Path.Combine(root, "js", "plugins.js");
        if (!files.FileExists(path)) return DefaultRange;
        var match = Regex.Match(Encoding.UTF8.GetString(await files.ReadAllBytesAsync(path)), "\"Hookshot Tools\":\"(?<v>(?:[^\"\\\\]|\\\\.)*)\"");
        // Il valore è JSON annidato in stringhe: senza le barre la chiave si legge direttamente.
        var range = Regex.Match(match.Groups["v"].Value.Replace("\\", ""), "\"Range\":\"(\\d+)\"");
        return range.Success ? int.Parse(range.Groups[1].Value) : DefaultRange;
    }
}
