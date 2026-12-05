using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Services.Fusion.Bosses;

namespace ZiapStudio.Services.Tests;

public sealed class FusionBossBarPresetTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ziap-bar-presets", Guid.NewGuid().ToString("N"));
    private string CatalogPath => Path.Combine(_directory, "boss-bars.json");

    [Fact]
    public async Task FirstLoad_CreatesTheFourUniversalConfigurations()
    {
        var service = new FusionBossBarPresetService(CatalogPath);
        await service.LoadAsync();
        Assert.True(File.Exists(CatalogPath));
        Assert.Equal(["Barra 1", "Barra 2", "Barra 3", "Barra scudo"], service.Presets.Select(preset => preset.Name));
        Assert.Equal(["#8f1327", "#a84b0f", "#123e96", "#5f6972"], service.Presets.Select(preset => preset.Color1));
        Assert.All(service.Presets, preset => Assert.NotEmpty(preset.Note));
    }

    [Fact]
    public async Task SavedNamesColorsAndNotes_SurviveANewSession()
    {
        var service = new FusionBossBarPresetService(CatalogPath);
        var preset = new FusionBossBarPreset("custom", "  Prova  ", "ABC", "123456", "Nota\nSeconda riga");
        await service.SaveAsync([preset]);
        var reloaded = new FusionBossBarPresetService(CatalogPath);
        await reloaded.LoadAsync();
        Assert.Equal(preset with { Name = "Prova", Color1 = "#aabbcc", Color2 = "#123456" }, Assert.Single(reloaded.Presets));
    }

    [Fact]
    public async Task InvalidUpdates_LeaveBothTheFileAndCatalogAlone()
    {
        var service = new FusionBossBarPresetService(CatalogPath);
        await service.LoadAsync();
        var original = await File.ReadAllTextAsync(CatalogPath);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync([service.Presets[0] with { Color1 = "wrong" }]));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync([service.Presets[0], service.Presets[0]]));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync([]));
        Assert.Equal(original, await File.ReadAllTextAsync(CatalogPath));
        Assert.Equal(4, service.Presets.Count);
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("{\"schemaVersion\":42,\"presets\":[]}")]
    [InlineData("{\"schemaVersion\":1,\"presets\":null}")]
    public async Task InvalidCatalog_IsReportedAndPreserved(string text)
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(CatalogPath, text);
        var service = new FusionBossBarPresetService(CatalogPath);
        await service.LoadAsync();
        Assert.NotEmpty(service.LoadError);
        Assert.Equal(4, service.Presets.Count);
        Assert.Equal(text, await File.ReadAllTextAsync(CatalogPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
