using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services.Fusion.Enemies;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Maps;

public sealed record MapReturnProposal(string Token, int MapId, int EventId, JsonObject Event, byte[] Contents,
    IReadOnlyDictionary<string, string> SourceHashes);

/// <summary>Static MZ transfer index. Dynamic destinations are preserved as references, never guessed.</summary>
public sealed class MapLinksService(FileSystemService files, ProjectWriteCoordinator? writes = null)
{
    private static int Int(JsonNode? n, int fallback = 0) => n is JsonValue v && v.TryGetValue<int>(out var x) ? x : fallback;
    private static bool Flag(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    private static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static JsonNode Parse(byte[] bytes) => JsonNode.Parse(bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? bytes.AsSpan(3) : bytes.AsSpan())!;
    private static string MapPath(int id) => $"data/Map{id:000}.json";
    private static bool Inside(JsonObject map, int x, int y) => x >= 0 && y >= 0 && x < Int(map["width"]) && y < Int(map["height"]);

    public async Task<MapLinksWorkspaceDocument> LoadAsync(string root, DocumentDescriptor descriptor, CancellationToken token = default)
    {
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        async Task<JsonNode> Read(string relative)
        {
            var path = Path.Combine(root, relative);
            if (files.GetFileLength(path) > 32 * 1024 * 1024) throw new InvalidOperationException($"{relative}: file troppo grande.");
            var bytes = await files.ReadAllBytesAsync(path, token); hashes[relative] = Hash(bytes);
            return Parse(bytes);
        }
        var infos = (await Read("data/MapInfos.json")).AsArray();
        var system = files.FileExists(Path.Combine(root, "data/System.json")) ? await Read("data/System.json") : new JsonObject();
        var commons = files.FileExists(Path.Combine(root, "data/CommonEvents.json")) ? (await Read("data/CommonEvents.json")).AsArray() : new JsonArray();
        var commonById = commons.OfType<JsonObject>().ToDictionary(c => Int(c["id"]));
        var maps = new Dictionary<int, JsonObject>(); var native = new Dictionary<int, JsonObject>(); var diagnostics = new JsonArray();
        var metadata = infos.OfType<JsonObject>().Where(m => Int(m["id"]) is > 0 and <= 9999).ToList();
        foreach (var file in files.EnumerateFiles(Path.Combine(root, "data"), "Map*.json"))
        {
            var filename = Path.GetFileNameWithoutExtension(file);
            if (!int.TryParse(filename.AsSpan(3), out var id) || id is < 1 or > 9999 || filename != $"Map{id:000}" || metadata.Any(m => Int(m["id"]) == id)) continue;
            metadata.Add(new() { ["id"] = id, ["name"] = "Mappa fuori catalogo", ["order"] = int.MaxValue });
            diagnostics.Add($"Map{id:000}.json presente su disco ma assente da MapInfos.json.");
        }
        if (metadata.Count > 1000) throw new InvalidOperationException("Troppe mappe per il navigatore (massimo 1.000).");
        foreach (var info in metadata)
        {
            token.ThrowIfCancellationRequested();
            var id = Int(info["id"]); var path = MapPath(id);
            var item = new JsonObject { ["id"] = id, ["name"] = Text(info["name"]), ["parentId"] = Int(info["parentId"]), ["order"] = Int(info["order"]), ["exists"] = false };
            maps[id] = item;
            try
            {
                if (!files.FileExists(Path.Combine(root, path))) throw new FileNotFoundException("File mappa non trovato.");
                var map = (await Read(path)).AsObject();
                if (Int(map["width"]) <= 0 || Int(map["height"]) <= 0 || map["events"] is not JsonArray) throw new JsonException("Dimensioni o eventi non validi.");
                native[id] = map; item["exists"] = true; item["width"] = Int(map["width"]); item["height"] = Int(map["height"]);
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException)
            { item["error"] = e.Message; diagnostics.Add($"Map{id:000}: {e.Message}"); }
        }
        var links = new JsonArray(); var referenced = new HashSet<int>();
        string Named(string kind, int id) => $"{kind} #{id} {Text(system[kind == "Switch" ? "switches" : "variables"] is JsonArray a && id >= 0 && id < a.Count ? a[id] : null)}".Trim();
        string Conditions(JsonObject? c)
        {
            if (c is null) return ""; var result = new List<string>();
            if (Flag(c["switch1Valid"])) result.Add(Named("Switch", Int(c["switch1Id"])) + " ON");
            if (Flag(c["switch2Valid"])) result.Add(Named("Switch", Int(c["switch2Id"])) + " ON");
            if (Flag(c["variableValid"])) result.Add(Named("Variabile", Int(c["variableId"])) + " ≥ " + Int(c["variableValue"]));
            if (Flag(c["selfSwitchValid"])) result.Add("Self Switch " + Text(c["selfSwitchCh"]) + " ON");
            if (Flag(c["actorValid"])) result.Add("Attore #" + Int(c["actorId"]));
            if (Flag(c["itemValid"])) result.Add("Oggetto #" + Int(c["itemId"]));
            return result.Count == 0 ? "Nessuna condizione di pagina" : string.Join(" · ", result);
        }
        void Walk(int mapId, JsonObject evt, int page, int trigger, string conditions, JsonArray list, string key, HashSet<int> stack, int commonId = 0)
        {
            if (links.Count >= 20000) throw new InvalidOperationException("Indice troppo grande (massimo 20.000 trasferimenti).");
            for (var index = 0; index < list.Count; index++)
            {
                if (list[index] is not JsonObject command) continue;
                var code = Int(command["code"]); var args = command["parameters"] as JsonArray ?? new JsonArray(); var commandKey = key + "/" + index;
                if (code == 117)
                {
                    var target = Int(args.FirstOrDefault()); referenced.Add(target);
                    if (!commonById.TryGetValue(target, out var common)) { diagnostics.Add($"Mappa #{mapId}, evento #{Int(evt["id"])}: Common Event #{target} non trovato."); continue; }
                    if (stack.Contains(target) || stack.Count >= 24) { diagnostics.Add($"Common Event #{target}: richiamo ciclico o troppo profondo, espansione interrotta."); continue; }
                    if (common["list"] is JsonArray commands) Walk(mapId, evt, page, trigger, conditions, commands, commandKey + "/ce" + target, new HashSet<int>(stack) { target }, target);
                    continue;
                }
                var script = code == 355 && string.Join("\n", list.Skip(index).TakeWhile((n, i) => i == 0 || Int(n?["code"]) == 655).Select(n => Text(n?["parameters"]?[0]))).Contains("reserveTransfer", StringComparison.Ordinal);
                if (code != 201 && !script) continue;
                var direct = code == 201 && args.Count >= 6 && Int(args[0], -1) == 0;
                var variable = code == 201 && args.Count >= 6 && Int(args[0], -1) == 1;
                var destinationId = direct ? Int(args[1], -1) : 0; var x = direct ? Int(args[2], -1) : -1; var y = direct ? Int(args[3], -1) : -1;
                var issues = new JsonArray();
                if (direct)
                {
                    if (!native.TryGetValue(destinationId, out var destination)) issues.Add("Mappa di destinazione assente o non leggibile.");
                    else if (!Inside(destination, x, y)) issues.Add($"Arrivo ({x}, {y}) fuori dalla mappa {Int(destination["width"])} × {Int(destination["height"])}.");
                    if (!new[] { 0, 2, 4, 6, 8 }.Contains(Int(args[4], -1)) || Int(args[5], -1) is < 0 or > 2) issues.Add("Direzione o dissolvenza non valida.");
                }
                else if (!variable && !script) issues.Add("Parametri del trasferimento non validi.");
                if (variable && args.Skip(1).Take(3).Any(n => Int(n) <= 0 || system["variables"] is JsonArray variables && Int(n) >= variables.Count)) issues.Add("Il trasferimento usa un ID variabile non valido.");
                if (mapId > 0 && native.TryGetValue(mapId, out var source) && !Inside(source, Int(evt["x"], -1), Int(evt["y"], -1))) issues.Add("Evento sorgente fuori dalla mappa.");
                if (links.Count >= 20000) throw new InvalidOperationException("Indice troppo grande (massimo 20.000 trasferimenti).");
                links.Add(new JsonObject {
                    ["id"] = commandKey, ["sourceMapId"] = mapId, ["eventId"] = Int(evt["id"]), ["eventName"] = Text(evt["name"]),
                    ["eventX"] = mapId > 0 ? evt["x"]?.DeepClone() : null, ["eventY"] = mapId > 0 ? evt["y"]?.DeepClone() : null,
                    ["page"] = page, ["trigger"] = trigger, ["conditions"] = conditions, ["nested"] = stack.Count > 0 || Int(command["indent"]) > 0,
                    ["commonEventId"] = commonId, ["commandIndex"] = index, ["kind"] = script ? "script" : variable ? "variable" : direct ? "direct" : "invalid",
                    ["targetMapId"] = direct ? destinationId : null, ["x"] = direct ? x : null, ["y"] = direct ? y : null,
                    ["direction"] = !script && args.Count > 4 ? args[4]?.DeepClone() : null, ["fade"] = !script && args.Count > 5 ? args[5]?.DeepClone() : null,
                    ["variables"] = variable ? new JsonArray(args[1]?.DeepClone(), args[2]?.DeepClone(), args[3]?.DeepClone()) : null,
                    ["issues"] = issues, ["returnCandidates"] = new JsonArray()
                });
            }
        }
        foreach (var (id, map) in native)
            foreach (var evt in map["events"]!.AsArray().OfType<JsonObject>())
                if (evt["pages"] is JsonArray pages)
                    for (var p = 0; p < pages.Count; p++)
                        if (pages[p]?["list"] is JsonArray list) Walk(id, evt, p + 1, Int(pages[p]?["trigger"]), Conditions(pages[p]?["conditions"] as JsonObject), list, $"m{id}/e{Int(evt["id"])}/p{p+1}", []);
        foreach (var (id, common) in commonById)
            if ((!referenced.Contains(id) || Int(common["trigger"]) > 0) && common["list"] is JsonArray list)
                Walk(0, common, 0, Int(common["trigger"]), Int(common["trigger"]) > 0 ? Named("Switch", Int(common["switchId"])) + " ON · Common Event globale" : "Common Event senza contesto mappa", list, "ce" + id, [id], id);
        var directLinks = links.OfType<JsonObject>().Where(l => Text(l["kind"]) == "direct" && l["issues"]!.AsArray().Count == 0 && Int(l["sourceMapId"]) > 0).ToArray();
        foreach (var link in directLinks)
            foreach (var candidate in directLinks.Where(c => c != link && Int(c["sourceMapId"]) == Int(link["targetMapId"]) && Int(c["targetMapId"]) == Int(link["sourceMapId"]) &&
                Math.Abs(Int(c["eventX"]) - Int(link["x"])) + Math.Abs(Int(c["eventY"]) - Int(link["y"])) <= 2 &&
                Math.Abs(Int(c["x"]) - Int(link["eventX"])) + Math.Abs(Int(c["y"]) - Int(link["eventY"])) <= 2))
                link["returnCandidates"]!.AsArray().Add(Text(candidate["id"]));
        return new() { Descriptor = descriptor, ProjectPath = root, SourceHashes = hashes,
            Catalog = new() { ["maps"] = new JsonArray(maps.Values.Select(m => (JsonNode)m).ToArray()), ["links"] = links, ["diagnostics"] = diagnostics, ["scannedAt"] = DateTimeOffset.UtcNow } };
    }

    private static void AssertHashes(string root, IReadOnlyDictionary<string, string> hashes)
    {
        foreach (var (relative, hash) in hashes)
            if (!File.Exists(Path.Combine(root, relative)) || Hash(File.ReadAllBytes(Path.Combine(root, relative))) != hash)
                throw new InvalidOperationException($"{relative} è cambiato fuori dal navigatore. Premi Aggiorna prima di continuare.");
    }
    public async Task<JsonObject> MapAsync(MapLinksWorkspaceDocument doc, int id)
    {
        if (id <= 0 || !doc.SourceHashes.TryGetValue(MapPath(id), out var hash)) throw new InvalidOperationException("Mappa non disponibile.");
        var bytes = await files.ReadAllBytesAsync(Path.Combine(doc.ProjectPath, MapPath(id)));
        if (Hash(bytes) != hash) throw new InvalidOperationException("La mappa è cambiata. Aggiorna il navigatore.");
        return Parse(bytes).AsObject();
    }

    public async Task<MapReturnProposal> PrepareReturnAsync(MapLinksWorkspaceDocument doc, string linkId, JsonObject request)
    {
        var link = doc.Catalog["links"]!.AsArray().OfType<JsonObject>().FirstOrDefault(l => Text(l["id"]) == linkId) ?? throw new InvalidOperationException("Collegamento non trovato.");
        var sourceId = Int(link["sourceMapId"]); var targetId = Int(link["targetMapId"]);
        if (Text(link["kind"]) != "direct" || sourceId < 1 || targetId < 1 || link["issues"]!.AsArray().Count > 0) throw new InvalidOperationException("Il ritorno richiede un trasferimento fisso valido con una mappa sorgente nota.");
        var hashes = doc.SourceHashes.Where(p => p.Key == MapPath(sourceId) || p.Key == MapPath(targetId) || p.Key is "data/MapInfos.json" or "data/CommonEvents.json").ToDictionary(p => p.Key, p => p.Value);
        AssertHashes(doc.ProjectPath, hashes);
        var source = await MapAsync(doc, sourceId); var destination = await MapAsync(doc, targetId);
        var px = Int(request["eventX"], -1); var py = Int(request["eventY"], -1); var rx = Int(request["returnX"], -1); var ry = Int(request["returnY"], -1);
        var trigger = Int(request["trigger"], -1); var direction = Int(request["direction"], -1); var name = Text(request["name"]).Trim();
        if (!Inside(destination, px, py) || !Inside(source, rx, ry)) throw new InvalidOperationException("Le coordinate dell’evento e dell’arrivo di ritorno devono essere interne alle rispettive mappe.");
        if (trigger is not (0 or 1) || !new[] { 0, 2, 4, 6, 8 }.Contains(direction) || name.Length is < 1 or > 100) throw new InvalidOperationException("Nome, attivazione o direzione non validi.");
        if (trigger == 1 && px == Int(link["x"]) && py == Int(link["y"])) throw new InvalidOperationException("Un ritorno al contatto sulla casella d’arrivo potrebbe riportare subito indietro il giocatore. Scegli una casella diversa o il pulsante azione.");
        if (rx == Int(link["eventX"]) && ry == Int(link["eventY"]) && Int(link["trigger"]) is 1 or 2) throw new InvalidOperationException("L’arrivo di ritorno coincide con il trasferimento sorgente al contatto e potrebbe riattivarlo. Scegli una casella adiacente.");
        if (destination["events"]!.AsArray().OfType<JsonObject>().Any(e => Int(e["x"]) == px && Int(e["y"]) == py)) throw new InvalidOperationException("Questa casella contiene già un evento. Scegli un’altra posizione per il ritorno.");
        var events = destination["events"]!.AsArray(); var id = Math.Max(1, events.Count);
        if (events.Count == 0 || events[0] is not null) throw new InvalidOperationException("L’elenco eventi non rispetta la struttura MZ (indice 0 riservato). Correggi la mappa prima di aggiungere il ritorno.");
        if (id > 9999) throw new InvalidOperationException("Limite degli ID evento raggiunto.");
        var evt = new JsonObject { ["id"] = id, ["name"] = name, ["note"] = "", ["x"] = px, ["y"] = py, ["pages"] = new JsonArray(new JsonObject {
            ["conditions"] = new JsonObject { ["actorId"] = 1, ["actorValid"] = false, ["itemId"] = 1, ["itemValid"] = false, ["selfSwitchCh"] = "A", ["selfSwitchValid"] = false, ["switch1Id"] = 1, ["switch1Valid"] = false, ["switch2Id"] = 1, ["switch2Valid"] = false, ["variableId"] = 1, ["variableValid"] = false, ["variableValue"] = 0 },
            ["directionFix"] = false, ["image"] = new JsonObject { ["characterIndex"] = 0, ["characterName"] = "", ["direction"] = 2, ["pattern"] = 1, ["tileId"] = 0 },
            ["list"] = new JsonArray(new JsonObject { ["code"] = 201, ["indent"] = 0, ["parameters"] = new JsonArray(0, sourceId, rx, ry, direction, 0) }, new JsonObject { ["code"] = 0, ["indent"] = 0, ["parameters"] = new JsonArray() }),
            ["moveFrequency"] = 3, ["moveRoute"] = new JsonObject { ["list"] = new JsonArray(new JsonObject { ["code"] = 0, ["parameters"] = new JsonArray() }), ["repeat"] = true, ["skippable"] = false, ["wait"] = false },
            ["moveSpeed"] = 3, ["moveType"] = 0, ["priorityType"] = 0, ["stepAnime"] = false, ["through"] = true, ["trigger"] = trigger, ["walkAnime"] = true
        }) };
        var changed = destination.DeepClone().AsObject(); var changedEvents = changed["events"]!.AsArray(); changedEvents.Add(evt.DeepClone());
        var originalBytes = await files.ReadAllBytesAsync(Path.Combine(doc.ProjectPath, MapPath(targetId)));
        if (Hash(originalBytes) != hashes[MapPath(targetId)]) throw new InvalidOperationException("La mappa è cambiata durante la preparazione. Aggiorna il navigatore.");
        var bytes = RpgMakerMapEventAppender.Apply(originalBytes, destination, changed);
        return new(Guid.NewGuid().ToString("N"), targetId, id, evt, bytes, hashes);
    }

    public async Task CommitReturnAsync(MapLinksWorkspaceDocument doc, MapReturnProposal proposal)
    {
        var coordinator = writes ?? new ProjectWriteCoordinator(files); if (writes is null) coordinator.OpenProject(doc.ProjectPath);
        AssertHashes(doc.ProjectPath, proposal.SourceHashes);
        await coordinator.WriteAsync(new() { ProjectRoot = doc.ProjectPath, TargetPath = Path.Combine(doc.ProjectPath, MapPath(proposal.MapId)), Contents = proposal.Contents,
            Operation = ProjectWriteOperation.ReplaceExisting, ExpectedContentHash = proposal.SourceHashes[MapPath(proposal.MapId)], ValidateJson = false,
            // Validate UTF-8 JSON with its optional original BOM, which the append-only serializer preserves.
            Validator = (contents, _) => { Parse(contents.ToArray()); return Task.CompletedTask; },
            BeforeCommitCheck = () => AssertHashes(doc.ProjectPath, proposal.SourceHashes) });
    }
    public async Task RevalidateAsync(MapLinksWorkspaceDocument doc)
    {
        AssertHashes(doc.ProjectPath, doc.SourceHashes);
        var coordinator = writes ?? new ProjectWriteCoordinator(files); if (writes is null) coordinator.OpenProject(doc.ProjectPath);
        await coordinator.RevalidateAsync(doc.ProjectPath, []);
    }
}
