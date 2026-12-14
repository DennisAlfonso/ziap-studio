using System.Text;
using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Fusion.Appearance;

public enum LayerUse { Unassigned, Body, Weapon, Shield, Always, Ignore }

/// <summary>The situations the game can be in. Which layer appears in each is decided in Studio.</summary>
public static class LayerStates
{
    public const string InHand = "mano";
    public const string Stowed = "riposta";
    /// <summary>The selected weapon while holstered: the one the next draw brings out.</summary>
    public const string ReadyToDraw = "estraibile";
    public const string ShieldRaised = "imbracciato";
    public const string ShieldIdle = "non-usabile";

    public static readonly IReadOnlyList<(string Id, string Label)> Weapon =
        [(InHand, "In mano"), (Stowed, "Riposta"), (ReadyToDraw, "Riposta, da estrarre")];
    public static readonly IReadOnlyList<(string Id, string Label)> Shield =
        [(ShieldRaised, "Imbracciato"), (ShieldIdle, "Non usabile")];
}

/// <summary>
/// When a layer is shown. Empty filters mean "all". Layers sharing a <see cref="Group"/> replace each
/// other, the most specific one winning; a layer without a group is simply added.
/// </summary>
public sealed record LayerRule(LayerUse Use)
{
    public string Name { get; init; } = "";
    public IReadOnlyList<string> When { get; init; } = [];
    public IReadOnlyList<int> Slots { get; init; } = [];
    public IReadOnlyList<string> Subtypes { get; init; } = [];
    public IReadOnlyList<int> Items { get; init; } = [];
    public string Group { get; init; } = "";
    /// <summary>A strap or holster: shown like any layer, but not counted as the weapon's artwork.</summary>
    public bool Accessory { get; init; }

    /// <summary>Uses that end up in the game as a layer sheet.</summary>
    public bool IsDrawn => Use is LayerUse.Weapon or LayerUse.Shield or LayerUse.Always;

    public JsonObject Write(JsonObject row)
    {
        row["use"] = Use.ToString().ToLowerInvariant();
        if (!IsDrawn) return row;
        if (Name.Length > 0) row["name"] = Name;
        if (Use != LayerUse.Always)
        {
            row["when"] = Texts(When);
            row["slots"] = Numbers(Slots);
            row["subtypes"] = Texts(Subtypes);
            row["items"] = Numbers(Items);
            row["group"] = Group;
            if (Accessory) row["accessory"] = true;
        }
        return row;

        // The typed overloads: a generic JsonValue cannot be written without a type resolver.
        static JsonArray Texts(IEnumerable<string> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
        static JsonArray Numbers(IEnumerable<int> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
    }

    public static LayerRule? Read(JsonObject row) =>
        !Enum.TryParse<LayerUse>(Text(row["use"]), ignoreCase: true, out var use) ? null : new(use)
        {
            Name = Text(row["name"]),
            When = List(row["when"], Text),
            Slots = List(row["slots"], Number),
            Subtypes = List(row["subtypes"], Text),
            Items = List(row["items"], Number),
            Group = Text(row["group"]),
            Accessory = row["accessory"] is JsonValue accessory && accessory.TryGetValue<bool>(out var isAccessory) && isAccessory,
        };

    internal static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";
    internal static int Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : 0;
    private static IReadOnlyList<T> List<T>(JsonNode? node, Func<JsonNode?, T> read) =>
        (node as JsonArray ?? []).Select(read).ToArray();
}

/// <summary>A layer with its rule. <see cref="Source"/> and <see cref="Order"/> give the drawing order.</summary>
public sealed record RuledLayer(string Id, int Source, int Order, LayerRule Rule);

public sealed record AppearanceShield(int Id, string Name)
{
    public override string ToString() => $"{Name} · #{Id}";
}

public sealed record LayerComposition(IReadOnlyList<RuledLayer> Layers, IReadOnlyList<string> Notes);

/// <summary>
/// The whole selection logic, mirrored by FHD_PlayerEquipmentVisuals: change both together.
/// </summary>
public static class LayerRules
{
    public static LayerComposition Compose(IReadOnlyList<RuledLayer> layers, AppearanceSelection selection)
    {
        var chosen = new List<RuledLayer>();
        var notes = new List<string>();
        var selectedSlot = selection.SecondSelected ? 2 : 1;
        foreach (var (weapon, slot) in new[] { (selection.First, 1), (selection.Second, 2) })
        {
            if (weapon is null) continue;
            var selected = slot == selectedSlot;
            var inHand = selected && !selection.Holstered;
            string[] states = inHand ? [LayerStates.InHand]
                : selected ? [LayerStates.Stowed, LayerStates.ReadyToDraw]
                : [LayerStates.Stowed];
            var shown = Pick(layers, weapon, slot, states);
            if (shown.Count == 0)
                notes.Add($"{weapon.Name} ({(inHand ? "in mano" : $"riposta, slot {slot}")}): nessun livello, non si vede.");
            chosen.AddRange(shown);
        }

        if (selection.Shield is { } shield)
        {
            var active = selection.Holstered ? null : selection.SecondSelected ? selection.Second : selection.First;
            var usable = !selection.Holstered && active is not ({ TwoHanded: true } or { Firearm: true });
            var shown = PickShield(layers, shield.Id, usable ? LayerStates.ShieldRaised : LayerStates.ShieldIdle);
            if (shown.Count == 0)
                notes.Add($"{shield.Name} ({(usable ? "imbracciato" : "non usabile")}): nessun livello, non si vede.");
            chosen.AddRange(shown);
        }

        chosen.AddRange(layers.Where(layer => layer.Rule.Use == LayerUse.Always));
        return new(chosen.DistinctBy(layer => layer.Id).OrderBy(layer => layer.Source).ThenBy(layer => layer.Order).ToArray(), notes);
    }

    public static IReadOnlyList<RuledLayer> Pick(
        IReadOnlyList<RuledLayer> layers, AppearanceWeapon weapon, int slot, IReadOnlyList<string> states) =>
        Best(layers.Where(layer => layer.Rule.Use == LayerUse.Weapon &&
            layer.Rule.When.Any(states.Contains) &&
            (layer.Rule.Slots.Count == 0 || layer.Rule.Slots.Contains(slot)) &&
            (layer.Rule.Subtypes.Count == 0 || layer.Rule.Subtypes.Contains(weapon.Subtype)) &&
            (layer.Rule.Items.Count == 0 || layer.Rule.Items.Contains(weapon.Id))),
            // Named weapons beat types; "ready to draw" alone beats plain "stowed"; then the slot.
            rule => (rule.Items.Count > 0 ? 8 : 0) + (rule.Subtypes.Count > 0 ? 4 : 0) +
                (!rule.When.Contains(LayerStates.Stowed) && rule.When.Contains(LayerStates.ReadyToDraw) ? 2 : 0) +
                (rule.Slots.Count > 0 ? 1 : 0));

    private static IReadOnlyList<RuledLayer> PickShield(IReadOnlyList<RuledLayer> layers, int shield, string state) =>
        Best(layers.Where(layer => layer.Rule.Use == LayerUse.Shield && layer.Rule.When.Contains(state) &&
            (layer.Rule.Items.Count == 0 || layer.Rule.Items.Contains(shield))),
            rule => rule.Items.Count > 0 ? 8 : 0);

    private static IReadOnlyList<RuledLayer> Best(IEnumerable<RuledLayer> matching, Func<LayerRule, int> score)
    {
        var result = new List<RuledLayer>();
        foreach (var group in matching.GroupBy(layer => layer.Rule.Group, StringComparer.Ordinal))
        {
            if (group.Key.Length == 0) { result.AddRange(group); continue; }
            var best = group.Max(layer => score(layer.Rule));
            result.AddRange(group.Where(layer => score(layer.Rule) == best));
        }
        return result;
    }

    /// <summary>A folder name from free text: lower case, digits, "-" and "_".</summary>
    public static string Slug(string name)
    {
        var text = new StringBuilder();
        foreach (var character in name.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character) || character == '_') text.Append(character);
            else if (char.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            else if (text.Length > 0 && text[^1] != '-') text.Append('-');
        }
        return text.ToString().TrimEnd('-');
    }
}

/// <summary>A layer as the game loads it: <see cref="Id"/> is its folder under Layers.</summary>
public sealed record ExportedLayer(string Id, int Order, bool Below, LayerRule Rule);

/// <summary>
/// The "export" section of the manifest: the only part FHD_PlayerEquipmentVisuals reads.
/// It changes when artwork is exported, never on a plain save.
/// </summary>
public sealed record CharacterLayerExport(IReadOnlyList<ExportedLayer> Layers)
{
    public IReadOnlyList<ExportedAttack> Attacks { get; init; } = [];
    public static CharacterLayerExport Empty { get; } = new([]);

    public IReadOnlyList<RuledLayer> Ruled() =>
        Layers.Select(layer => new RuledLayer(layer.Id, 0, layer.Order, layer.Rule)).ToArray();

    public JsonObject ToJson() => new()
    {
        ["version"] = 2,
        ["layers"] = new JsonArray(Layers.Select(layer => (JsonNode?)layer.Rule.Write(new JsonObject
        {
            ["id"] = layer.Id, ["order"] = layer.Order, ["below"] = layer.Below,
        })).ToArray()),
        ["attacks"] = new JsonArray(Attacks.Select(a => (JsonNode?)a.ToJson()).ToArray()),
    };

    public static CharacterLayerExport Parse(JsonNode? node) => node is not JsonObject root ? Empty : new(
        (root["layers"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(row => (Row: row, Rule: LayerRule.Read(row)))
            .Where(item => item.Rule is not null)
            .Select(item => new ExportedLayer(LayerRule.Text(item.Row["id"]), LayerRule.Number(item.Row["order"]),
                item.Row["below"] is JsonValue below && below.TryGetValue<bool>(out var isBelow) && isBelow, item.Rule!))
            .ToArray())
    {
        Attacks = (root["attacks"] as JsonArray ?? []).OfType<JsonObject>().Select(ExportedAttack.Read).ToArray(),
    };
}

/// <summary>
/// data/FHD_CharacterLayers.json: source files and the rule of each of their layers.
/// Unknown root fields survive a save.
/// </summary>
public sealed class CharacterLayerManifest
{
    public const string RelativePath = "data/FHD_CharacterLayers.json";

    public List<string> Sources { get; } = [];
    /// <summary>Files whose clips are attack animations; their layers are not equipment layers.</summary>
    public List<string> AttackSources { get; } = [];
    public List<AttackAnimation> Animations { get; } = [];
    public SortedDictionary<string, LayerRule> Layers { get; } = new(StringComparer.Ordinal);
    private JsonObject _root = [];

    public CharacterLayerExport Export
    {
        get => CharacterLayerExport.Parse(_root["export"]);
        set => _root["export"] = value.ToJson();
    }

    public static string Key(string source, string layer) => source + "|" + layer;

    public static CharacterLayerManifest Parse(JsonObject root)
    {
        var manifest = new CharacterLayerManifest { _root = root };
        manifest.Sources.AddRange((root["sources"] as JsonArray ?? []).Select(LayerRule.Text).Where(path => path.Length > 0));
        foreach (var row in (root["layers"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (LayerRule.Read(row) is { } rule)
                manifest.Layers[Key(LayerRule.Text(row["source"]), LayerRule.Text(row["layer"]))] = rule;
        }
        manifest.AttackSources.AddRange((root["attackSources"] as JsonArray ?? []).Select(LayerRule.Text).Where(p => p.Length > 0));
        manifest.Animations.AddRange((root["animations"] as JsonArray ?? []).OfType<JsonObject>().Select(AttackAnimation.Read));
        return manifest;
    }

    public JsonObject ToJson()
    {
        var root = (JsonObject)_root.DeepClone();
        root["version"] = 2;
        root["sources"] = new JsonArray(Sources.Select(path => (JsonNode?)JsonValue.Create(path)).ToArray());
        root["layers"] = new JsonArray(Layers.Select(entry =>
        {
            var split = entry.Key.IndexOf('|');
            return (JsonNode?)entry.Value.Write(new JsonObject
            {
                ["source"] = entry.Key[..split], ["layer"] = entry.Key[(split + 1)..],
            });
        }).ToArray());
        root["attackSources"] = new JsonArray(AttackSources.Select(path => (JsonNode?)JsonValue.Create(path)).ToArray());
        root["animations"] = new JsonArray(Animations.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => (JsonNode?)a.ToJson()).ToArray());
        // Version 1 kept weapon aspects here; layers now name their weapons themselves.
        root.Remove("weapons");
        return root;
    }
}
