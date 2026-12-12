using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Services.Lighting;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Collisions;

public sealed class CollisionRuntimeService(FileSystemService files, ProjectWriteCoordinator coordinator)
{
    public const string DataPath = "data/fusion/collisions.json";
    public const string PluginName = "zenkaiDevPlugins/ZDP_FusionCollisions";
    public const string PluginPath = "js/plugins/" + PluginName + ".js";
    public static byte[] Compile(JsonObject draft, string draftHash)
    {
        CollisionDraftSession.ValidateRoot(draft);
        foreach (var map in draft["maps"]!.AsObject().Select(p => p.Value!.AsObject()))
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(map["sourceMapHash"]!.GetValue<string>(), "^[A-Fa-f0-9]{64}$")) throw new JsonException("Hash della mappa non valido.");
            foreach (var variant in map["variants"]!.AsObject().Select(p => p.Value!.AsObject()))
                foreach (var cell in variant["groundOverrides"]!.AsArray())
                    if (cell!["channels"] is not JsonArray { Count: 1 } channels || channels[0]?.GetValue<string>() != "movement")
                        throw new JsonException("Il bridge supporta sostituzioni del terreno solo per il movimento.");
        }
        return JsonSerializer.SerializeToUtf8Bytes(new JsonObject {
            ["schema"] = "fusion.collisions/v1", ["bridgeVersion"] = "1.2.0", ["draftHash"] = draftHash,
            ["actors"] = draft["actors"]?.DeepClone() ?? new JsonObject(),
            ["maps"] = draft["maps"]!.DeepClone()
        }, new JsonSerializerOptions { WriteIndented = true });
    }
    public async Task InstallAsync(string projectRoot, byte[] pluginSource)
    {
        if (!Encoding.UTF8.GetString(pluginSource).Contains("fusion.collisions/v1", StringComparison.Ordinal)) throw new InvalidOperationException("Sorgente bridge non valida.");
        var registryPath = Path.Combine(projectRoot, "js", "plugins.js");
        var registryBytes = await files.ReadAllBytesAsync(registryPath);
        var source = Encoding.UTF8.GetString(registryBytes);
        var start = source.IndexOf('[', source.IndexOf("var $plugins", StringComparison.Ordinal)); var end = source.LastIndexOf(']');
        if (start < 0 || end < start) throw new JsonException("Registry plugin non valido.");
        var originalArray = Encoding.UTF8.GetBytes(source[start..(end + 1)]);
        var array = JsonNode.Parse(originalArray)!.AsArray();
        bool IsActive(string name) => array.OfType<JsonObject>().Any(p => p["status"]?.GetValue<bool>() == true && (p["name"]?.GetValue<string>() ?? "").EndsWith(name, StringComparison.Ordinal));
        if (!IsActive("Alpha_ABSZ") || !IsActive("Alpha_ABSZ_Ext_GridFreeMovement")) throw new InvalidOperationException("Alpha ABS e Grid Free devono essere attivi.");
        var entries = array.OfType<JsonObject>().Where(p => p["name"]?.GetValue<string>() == PluginName).ToArray();
        if (entries.Length > 1) throw new JsonException("Bridge duplicato nel registry.");
        var entry = entries.SingleOrDefault();
        if (entry is null) array.Add(new JsonObject { ["name"] = PluginName, ["status"] = true, ["description"] = "[ZIAP 1.2.0] Collisioni locali e tileset Pixel-Free", ["parameters"] = new JsonObject() });
        else { array.Remove(entry); entry["status"] = true; entry["description"] = "[ZIAP 1.2.0] Collisioni locali e tileset Pixel-Free"; array.Add(entry); }
        var patched = LightingJsonPatcher.Apply(originalArray, array);
        var nextRegistry = Encoding.UTF8.GetBytes(source[..start] + Encoding.UTF8.GetString(patched) + source[(end + 1)..]);
        // The data exists before the plugin can be enabled. Existing runtime content is never reset.
        var dataPath = Path.Combine(projectRoot, DataPath);
        if (!files.FileExists(dataPath)) await Write(projectRoot, DataPath, JsonSerializer.SerializeToUtf8Bytes(new { schema = "fusion.collisions/v1", bridgeVersion = "1.2.0", maps = new { } }), null, true);
        else if (JsonNode.Parse(await files.ReadAllBytesAsync(dataPath))?["schema"]?.GetValue<string>() != "fusion.collisions/v1") throw new JsonException("Database collisioni esistente non compatibile.");
        var pixelPath=Path.Combine(projectRoot,Tilesets.TilesetWorkspaceService.RuntimePath);
        if(!files.FileExists(pixelPath))
        {
            var system=JsonNode.Parse(await files.ReadAllBytesAsync(Path.Combine(projectRoot,"data/System.json")))!;
            await Write(projectRoot,Tilesets.TilesetWorkspaceService.RuntimePath,JsonSerializer.SerializeToUtf8Bytes(new{schema=Tilesets.TilesetCollisionRules.RuntimeSchema,tileSize=system["tileSize"]?.GetValue<int>()??48,tilesets=new{}}),null,true);
        }
        else Tilesets.TilesetCollisionRules.Validate(JsonNode.Parse(await files.ReadAllBytesAsync(pixelPath))!.AsObject(),JsonNode.Parse(await files.ReadAllBytesAsync(pixelPath))!["tileSize"]!.GetValue<int>(),true);
        var pluginPath = Path.Combine(projectRoot, PluginPath);
        var previous = files.FileExists(pluginPath) ? await files.ReadAllBytesAsync(pluginPath) : null;
        if (previous is null || !previous.SequenceEqual(pluginSource)) await Write(projectRoot, PluginPath, pluginSource, previous is null ? null : Hash(previous), false);
        if (!registryBytes.SequenceEqual(nextRegistry)) await Write(projectRoot, "js/plugins.js", nextRegistry, Hash(registryBytes), false);
    }
    private Task<ProjectWriteResult> Write(string root, string relative, byte[] bytes, string? expectedHash, bool json) => coordinator.WriteAsync(new() {
        ProjectRoot = root, TargetPath = Path.Combine(root, relative), Operation = expectedHash is null ? ProjectWriteOperation.CreateNew : ProjectWriteOperation.ReplaceExisting,
        Contents = bytes, ExpectedContentHash = expectedHash, ValidateJson = json
    });
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
