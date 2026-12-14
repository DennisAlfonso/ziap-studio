using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Appearance;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Localization;

namespace ZiapStudio.Services.Fusion.Appearance;

/// <summary>Reads the game's AnimaX parameters, layer sheets and weapons. Never writes.</summary>
public sealed class CharacterAppearanceService(FileSystemService fileSystem)
{
    public const string Profile = "Yato";
    private const string AnimaXFolder = "img/charactersAA";
    private const string VisualsPlugin = "js/plugins/zenkaiDevPlugins/FHD_PlayerEquipmentVisuals.js";

    public bool IsAvailable(ZiapProject project) =>
        fileSystem.FileExists(Full(project, VisualsPlugin)) &&
        fileSystem.FileExists(Full(project, $"{AnimaXFolder}/{Profile}/Move.png"));

    public async Task<CharacterAppearanceDocument> LoadAsync(
        ZiapProject project, DocumentDescriptor descriptor, CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var registry = await new RpgMakerPluginRegistryService(fileSystem).LoadAsync(project, ct);
        var animaX = registry.FirstOrDefault(p => RpgMakerPluginRegistryService.PluginNameEquals(p.Name, "PKD_AnimaX_MZ"));
        if (animaX is not { IsActive: true }) warnings.Add("PKD_AnimaX_MZ non è attivo: nel gioco i layer non compaiono.");

        var pluginSource = await fileSystem.ReadAllTextAsync(Full(project, VisualsPlugin), ct);
        var version = Regex.Match(pluginSource, @"version:\s*""([^""]+)""").Groups[1].Value;
        if (version != CharacterAppearancePlugin.MirroredVersion)
        {
            warnings.Add($"FHD_PlayerEquipmentVisuals è alla versione {version}, l'anteprima segue le regole della " +
                $"{CharacterAppearancePlugin.MirroredVersion}: può differire dal gioco.");
        }

        var profile = Structs(animaX?.Parameters.GetValueOrDefault("xAnimations:structA"))
            .FirstOrDefault(entry => Text(entry, "id") == Profile);
        if (profile is null) warnings.Add($"Il profilo AnimaX {Profile} non è registrato.");
        var move = Struct(Text(Struct(Text(profile, "base:s")), "move:s"));
        var actions = Structs(Text(profile, "actions:structA")).Select(action => Text(action, "name")).ToArray();
        var character = new AppearanceCatalog(
            Profile,
            await Sheet(project, $"{AnimaXFolder}/{Profile}/Move.png", ct),
            Math.Max(Number(move, "frames:i", 5), 1),
            Math.Max(Number(move, "speed:i", 15), 1),
            actions);

        var weapons = await Weapons(project, ct);
        var shields = new List<AppearanceShield>();
        var resolver = Resolver();
        foreach (var row in await Database(project, "Armors", ct))
        {
            var name = Text(row, "name");
            var id = Number(row, "id", 0);
            // Set bonuses are stored as armour in the shield slot without an armour type: not shields.
            if (Number(row, "etypeId", 0) != 2 || Number(row, "atypeId", 0) <= 0 || id <= 0 || string.IsNullOrWhiteSpace(name) || name.StartsWith("--")) continue;
            shields.Add(new(id, (await resolver.ResolveAsync(project.Path, name, cancellationToken: ct)).DisplayText));
        }

        var attacks = await new CharacterAttackReader(fileSystem).ReadAsync(project, weapons, ct);

        return new CharacterAppearanceDocument
        {
            Descriptor = descriptor,
            Catalog = new CharacterAppearanceCatalog
            {
                Character = character, Weapons = weapons, Shields = shields, Warnings = warnings, Attacks = attacks,
            },
        };
    }

    private async Task<IReadOnlyList<AppearanceWeapon>> Weapons(ZiapProject project, CancellationToken ct)
    {
        var resolver = Resolver();
        var result = new List<AppearanceWeapon>();
        foreach (var row in await Database(project, "Weapons", ct))
        {
            var id = Number(row, "id", 0);
            var name = Text(row, "name");
            if (id <= 0 || string.IsNullOrWhiteSpace(name) || name.StartsWith("--")) continue;
            var note = Text(row, "note");
            var subtype = Tag(note, "weaponSubtype").ToLowerInvariant();
            var family = Tag(note, "weaponFamily").ToLowerInvariant();
            if (subtype.Length == 0 && (family == "sword" || family.Length == 0 && Number(row, "wtypeId", 0) == 1)) subtype = "sword";
            var twoHanded = subtype is "axe" or "dual_swords" || int.TryParse(Tag(note, "handedness"), out var hands) && hands >= 2;
            var display = (await resolver.ResolveAsync(project.Path, name, cancellationToken: ct)).DisplayText;
            _ = int.TryParse(Tag(note, "itemRare"), out var rarity);
            result.Add(new(id, display, subtype, twoHanded, family == "firearm" || subtype == "pistol", rarity));
        }
        return result;
    }

    private CompositeLocalizationTextResolver Resolver() =>
        new(new LocalizationService([new FusionLocalizationProvider(fileSystem)]));

    private async Task<IReadOnlyList<JsonObject>> Database(ZiapProject project, string name, CancellationToken ct)
    {
        var path = Full(project, $"data/{name}.json");
        if (!fileSystem.FileExists(path)) return [];
        return (JsonNode.Parse(await fileSystem.ReadAllTextAsync(path, ct)) as JsonArray)?.OfType<JsonObject>().ToArray() ?? [];
    }

    /// <summary>Size from the PNG IHDR; the pixels are decoded by the view.</summary>
    private async Task<AppearanceSheet> Sheet(ZiapProject project, string relative, CancellationToken ct)
    {
        var path = Full(project, relative);
        if (!fileSystem.FileExists(path)) return new(path, relative, false, 0, 0);
        var bytes = await fileSystem.ReadAllBytesAsync(path, ct);
        var png = bytes.Length >= 24 && bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8);
        return new(path, relative, png,
            png ? BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)) : 0,
            png ? BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)) : 0);
    }

    private static string Full(ZiapProject project, string relative) =>
        Path.Combine(project.Path, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string Tag(string note, string key) =>
        Regex.Match(note, $@"<{key}\s*:\s*([^>]*)>", RegexOptions.IgnoreCase).Groups[1].Value.Trim();

    // RPG Maker stores struct parameters as JSON strings nested inside JSON strings.
    private static JsonObject? Struct(string text) =>
        string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text) as JsonObject;

    private static IEnumerable<JsonObject> Structs(string? text) =>
        string.IsNullOrWhiteSpace(text) ? [] :
        (JsonNode.Parse(text) as JsonArray ?? []).Select(node => Struct(node?.GetValue<string>() ?? "")).OfType<JsonObject>();

    private static string Text(JsonObject? row, string key) =>
        row?[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : "";

    private static int Number(JsonObject? row, string key, int fallback) =>
        row?[key] is JsonValue value
            ? value.GetValueKind() == JsonValueKind.Number ? value.GetValue<int>()
                : value.GetValueKind() == JsonValueKind.String && int.TryParse(value.GetValue<string>(), out var parsed) ? parsed : fallback
            : fallback;
}
