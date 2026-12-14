using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Fusion.Appearance;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Localization;

namespace ZiapStudio.Services.Fusion.Appearance;

/// <summary>
/// Reads which skills each weapon attacks with, the way FHD_MeleeComboBridge and FHD_StaffCombat
/// resolve them. Never writes.
/// </summary>
public sealed class CharacterAttackReader(FileSystemService fileSystem)
{
    private const string StaffPlugin = "js/plugins/zenkaiDevPlugins/FHD_StaffCombat.js";

    public async Task<IReadOnlyList<AttackType>> ReadAsync(
        ZiapProject project, IReadOnlyList<AppearanceWeapon> weapons, CancellationToken ct = default)
    {
        var registry = await new RpgMakerPluginRegistryService(fileSystem).LoadAsync(project, ct);
        var bridge = registry.FirstOrDefault(p => RpgMakerPluginRegistryService.PluginNameEquals(p.Name, "FHD_MeleeComboBridge"));
        // Parameter values and defaults of the combo plugin.
        var combo = Ids(bridge?.Parameters.GetValueOrDefault("comboSkillIds"));
        if (combo.Count == 0) combo = [4, 5, 6];
        var heavy = int.TryParse(bridge?.Parameters.GetValueOrDefault("heavySkillId"), out var parsed) ? parsed : 7;

        var staff = await ReadTextAsync(project, StaffPlugin, ct);
        var staffLight = Ids(Regex.Match(staff, @"Staff\.skillIds\s*=\s*Object\.freeze\(\[([\d,\s]+)\]\)").Groups[1].Value);
        _ = int.TryParse(Regex.Match(staff, @"Staff\.heavySkillId\s*=\s*(\d+)").Groups[1].Value, out var staffHeavy);

        var rows = (await ReadArrayAsync(project, "data/Weapons.json", ct))
            .Where(row => Number(row, "id") > 0).ToDictionary(row => Number(row, "id"));
        var attacks = new List<WeaponAttacks>();
        foreach (var weapon in weapons)
        {
            if (!rows.TryGetValue(weapon.Id, out var row)) continue;
            var note = Text(row, "note");
            var primary = (row["traits"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(trait => Number(trait, "code") == 35).Select(trait => Number(trait, "dataId")).LastOrDefault();
            if (primary <= 0) primary = 1;
            if (weapon.Subtype == "staff" && staffLight.Count > 0) attacks.Add(new(weapon, staffLight, staffHeavy));
            else if (weapon.Firearm || Number(row, "wtypeId") != 1) attacks.Add(new(weapon, [primary], 0));
            else
            {
                var light = Ids(Tag(note, "meleeComboSkills"));
                if (light.Count == 0) light = [primary, .. combo];
                var own = int.TryParse(Tag(note, "meleeHeavySkill"), out var tagged) && tagged > 0 ? tagged : heavy;
                attacks.Add(new(weapon, light, own));
            }
        }

        var used = attacks.SelectMany(a => a.Light.Append(a.Heavy)).ToHashSet();
        return AttackInventory.Build(attacks, await SkillsAsync(project, used, ct));
    }

    private async Task<Dictionary<int, AttackSkill>> SkillsAsync(ZiapProject project, HashSet<int> used, CancellationToken ct)
    {
        var resolver = new CompositeLocalizationTextResolver(new LocalizationService([new FusionLocalizationProvider(fileSystem)]));
        var result = new Dictionary<int, AttackSkill>();
        foreach (var row in await ReadArrayAsync(project, "data/Skills.json", ct))
        {
            var id = Number(row, "id");
            if (!used.Contains(id)) continue;
            var name = (await resolver.ResolveAsync(project.Path, Text(row, "name"), cancellationToken: ct)).DisplayText;
            var block = Regex.Match(Text(row, "note"), @"<ABS>([\s\S]*?)</ABS>", RegexOptions.IgnoreCase).Groups[1].Value;
            string? Key(string key) => Regex.Match(block, $@"^\s*{key}\s*:\s*(.+?)\s*$",
                RegexOptions.IgnoreCase | RegexOptions.Multiline) is { Success: true } match ? match.Groups[1].Value : null;
            double? Decimal(string key) => double.TryParse(Key(key), NumberStyles.Float, CultureInfo.InvariantCulture,
                out var value) ? value : null;
            result[id] = new(id, name, Decimal("reloadTime"), (int?)Decimal("actionStartDelay"),
                Math.Max((int)(Decimal("repeatOnUse") ?? 1), 1), (int)(Decimal("repeatDelay") ?? 120));
        }
        return result;
    }

    private static IReadOnlyList<int> Ids(string? text) => Regex.Matches(text ?? "", @"\d+")
        .Select(match => int.Parse(match.Value, CultureInfo.InvariantCulture)).Where(id => id > 0).ToArray();

    private async Task<string> ReadTextAsync(ZiapProject project, string relative, CancellationToken ct)
    {
        var path = Path.Combine(project.Path, relative.Replace('/', Path.DirectorySeparatorChar));
        return fileSystem.FileExists(path) ? await fileSystem.ReadAllTextAsync(path, ct) : "";
    }

    private async Task<IReadOnlyList<JsonObject>> ReadArrayAsync(ZiapProject project, string relative, CancellationToken ct)
    {
        var text = await ReadTextAsync(project, relative, ct);
        return text.Length == 0 ? [] : (JsonNode.Parse(text) as JsonArray)?.OfType<JsonObject>().ToArray() ?? [];
    }

    private static string Tag(string note, string key) =>
        Regex.Match(note, $@"<{key}\s*:\s*([^>]*)>", RegexOptions.IgnoreCase).Groups[1].Value.Trim();

    private static string Text(JsonObject row, string key) =>
        row[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : "";

    private static int Number(JsonObject row, string key) =>
        row[key] is JsonValue value && value.GetValueKind() == JsonValueKind.Number ? value.GetValue<int>() : 0;
}
