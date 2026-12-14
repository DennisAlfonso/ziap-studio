using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZiapStudio.Services.Updates;

public sealed record StudioUpdateSettings
{
    public int SchemaVersion { get; init; } = 1;
    public bool CheckAutomatically { get; init; } = true;
    public bool DownloadAutomatically { get; init; }
    public string Channel { get; init; } = "stable";
    public string DownloadDirectory { get; init; } = "";
    public int[] IgnoredBuilds { get; init; } = [];
}

public sealed class StudioUpdateSettingsStore(string path, string defaultDownloadDirectory)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    public StudioUpdateSettings Defaults => new() { DownloadDirectory = defaultDownloadDirectory };

    public async Task<StudioUpdateSettings> LoadAsync()
    {
        try
        {
            if (!File.Exists(path)) return Defaults;
            var value = JsonSerializer.Deserialize(await File.ReadAllTextAsync(path), StudioUpdateSettingsJsonContext.Default.StudioUpdateSettings);
            if (value is null || value.SchemaVersion != 1) return Defaults;
            return value with
            {
                Channel = value.Channel == "preview" ? "preview" : "stable",
                DownloadDirectory = !string.IsNullOrWhiteSpace(value.DownloadDirectory) && Path.IsPathFullyQualified(value.DownloadDirectory) ? value.DownloadDirectory : defaultDownloadDirectory,
                IgnoredBuilds = (value.IgnoredBuilds ?? []).Where(b => b > 0).Distinct().Take(500).ToArray(),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return Defaults; }
    }

    public async Task SaveAsync(StudioUpdateSettings settings)
    {
        await _gate.WaitAsync();
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(settings, StudioUpdateSettingsJsonContext.Default.StudioUpdateSettings));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            finally { _gate.Release(); }
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(StudioUpdateSettings))]
internal sealed partial class StudioUpdateSettingsJsonContext : JsonSerializerContext;
