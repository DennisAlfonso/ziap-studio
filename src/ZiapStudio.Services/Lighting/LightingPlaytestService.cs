using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Lighting;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.Integrations;

namespace ZiapStudio.Services.Lighting;

/// <summary>Hands an in-memory map and state to the existing opt-in NW.js playtest bootstrap. The project is never patched for a test.</summary>
public sealed class LightingPlaytestService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
    public async Task<string> LaunchAsync(LightingWorkspaceDocument workspace, LightingMapSession map, JsonObject snapshot)
    {
        if (snapshot["schemaVersion"]?.GetValue<int>() != 1 || snapshot["mapId"]?.GetValue<int>() != map.MapId)
            throw new InvalidOperationException("Snapshot di confronto non valido.");
        var bridge = Path.Combine(workspace.ProjectPath, "js", "plugins", "zenkaiDevPlugins", "ZDP_ZiapArenaPlaytest.js");
        if (!File.Exists(bridge) || !(await File.ReadAllTextAsync(bridge)).Contains("ZIAP_LIGHTING_PREVIEW_V1", StringComparison.Ordinal))
            throw new InvalidOperationException("Il progetto richiede il bootstrap ZIAP aggiornato per il confronto luci.");
        var registry = new RpgMakerPluginRegistryService(new FileSystemService());
        if (!await registry.IsActiveAsync(new ZiapStudio.Core.Models.ZiapProject { Id = "lighting", Name = "Lighting", ProjectType = "rpgmaker-mz", Path = workspace.ProjectPath }, "ZDP_ZiapArenaPlaytest"))
            throw new InvalidOperationException("Il bootstrap ZDP_ZiapArenaPlaytest deve essere attivo nel progetto.");
        if (Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(workspace.PluginPath))) != workspace.PluginHash ||
            Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(workspace.ProjectPath, "js", "plugins.js")))) != workspace.RegistryHash)
            throw new InvalidOperationException("Plugin o parametri cambiati: riapri Illuminazione prima del confronto.");
        var playtest = new FusionArenaPlaytestService();
        var settings = await playtest.LoadSettingsAsync(workspace.ProjectPath);
        var executable = File.Exists(settings.RuntimeExecutable) ? settings.RuntimeExecutable : playtest.DiscoverRuntimeExecutables().FirstOrDefault();
        if (executable is null) throw new FileNotFoundException("Configura un runtime nw.exe nella finestra di playtest Arena di Studio.");
        var session = playtest.CreateSession("", new FusionArenaPlaytestProfile
        {
            ArenaId = "lighting-preview", Mode = FusionArenaPlaytestLaunchMode.MapOnly, MapId = map.MapId,
            PlayerX = snapshot["playerX"]!.GetValue<int>(), PlayerY = snapshot["playerY"]!.GetValue<int>(), Direction = snapshot["direction"]!.GetValue<int>()
        });
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zenkaiverse", "ZIAP Studio", "lighting-playtest", session.SessionId);
        Directory.CreateDirectory(folder);
        var mapPath = Path.Combine(folder, "map.json");
        var statePath = Path.Combine(folder, "preview.state.json");
        var sessionPath = Path.Combine(folder, "session.json");
        var root = JsonSerializer.SerializeToNode(session, JsonOptions)!.AsObject();
        root["lightingPreview"] = new JsonObject { ["mapPath"] = mapPath, ["statePath"] = statePath, ["outputPath"] = folder, ["freeze"] = snapshot["freeze"]?.DeepClone() ?? JsonValue.Create(true) };
        await File.WriteAllTextAsync(mapPath, map.WorkingState.ToJsonString());
        await File.WriteAllTextAsync(statePath, snapshot.ToJsonString(JsonOptions));
        await File.WriteAllTextAsync(sessionPath, root.ToJsonString(JsonOptions));
        var start = playtest.CreateStartInfo(executable, workspace.ProjectPath, sessionPath);
        start.Environment.Remove(FusionArenaPlaytestService.SessionPayloadEnvironmentVariable);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Avvio del runtime non riuscito.");
        return folder;
    }
}
