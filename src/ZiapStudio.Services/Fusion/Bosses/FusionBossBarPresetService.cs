using System.Text.Json;
using ZiapStudio.Core.Fusion.Bosses;

namespace ZiapStudio.Services.Fusion.Bosses;

/// <summary>Catalogo personale condiviso fra tutti i progetti; applicare un preset copia i colori nel boss.</summary>
public sealed class FusionBossBarPresetService(string? settingsPath = null)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public IReadOnlyList<FusionBossBarPreset> Presets { get; private set; } = FusionBossBarDefaults.Presets;
    public string LoadError { get; private set; } = string.Empty;

    public async Task LoadAsync()
    {
        if (settingsPath is null) return;
        try
        {
            if (!File.Exists(settingsPath))
            {
                await SaveAsync(Presets);
                return;
            }
            var catalog = JsonSerializer.Deserialize<Catalog>(await File.ReadAllTextAsync(settingsPath), Options)
                ?? throw new InvalidDataException("Catalogo vuoto.");
            if (catalog.SchemaVersion != 1) throw new InvalidDataException("Versione del catalogo non supportata.");
            Presets = Validate(catalog.Presets);
            LoadError = string.Empty;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            LoadError = $"Impossibile leggere le configurazioni salvate: {error.Message}";
        }
    }

    public async Task SaveAsync(IEnumerable<FusionBossBarPreset> presets)
    {
        var validated = Validate(presets);
        if (settingsPath is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            var temporary = settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new Catalog(1, validated), Options));
                File.Move(temporary, settingsPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
        Presets = validated;
        LoadError = string.Empty;
    }

    private static IReadOnlyList<FusionBossBarPreset> Validate(IEnumerable<FusionBossBarPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(presets);
        var result = new List<FusionBossBarPreset>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var preset in presets)
        {
            if (preset is null || string.IsNullOrWhiteSpace(preset.Id) || !ids.Add(preset.Id) || string.IsNullOrWhiteSpace(preset.Name))
                throw new ArgumentException("Ogni configurazione richiede un nome e un identificatore univoco.");
            if (!FusionBossColor.TryNormalize(preset.Color1, out var first) || !FusionBossColor.TryNormalize(preset.Color2, out var second))
                throw new ArgumentException($"Controlla i colori di «{preset.Name}»: usa il formato #rrggbb.");
            result.Add(preset with { Name = preset.Name.Trim(), Color1 = first, Color2 = second, Note = preset.Note ?? string.Empty });
        }
        if (result.Count == 0) throw new ArgumentException("Mantieni almeno una configurazione nel catalogo.");
        return result.AsReadOnly();
    }

    private sealed record Catalog(int SchemaVersion, IReadOnlyList<FusionBossBarPreset> Presets);
}
