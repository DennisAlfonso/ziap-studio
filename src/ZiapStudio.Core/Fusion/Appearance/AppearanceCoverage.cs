namespace ZiapStudio.Core.Fusion.Appearance;

/// <summary>What one weapon or shield still lacks; <see cref="Generic"/> marks a legendary drawn only generically.</summary>
public sealed record CoverageRow(
    int Id, bool Shield, string Name, string Subtype, IReadOnlyList<string> Missing,
    IReadOnlyList<string> Hand, IReadOnlyList<string> Stowed, bool Generic);

/// <summary>Weapons of one type that still lack each pose.</summary>
public sealed record CoverageType(string Subtype, int Total, int Hand, int Stowed1, int Stowed2);

public sealed record CoverageReport(IReadOnlyList<CoverageType> Types, IReadOnlyList<CoverageRow> Rows);

/// <summary>
/// The drawing checklist. Accessories (straps, holsters) are ignored: seeing one does not mean the
/// weapon itself has been drawn.
/// </summary>
public static class AppearanceCoverage
{
    public const string Hand = "in mano";
    public const string Stowed1 = "riposta I";
    public const string Stowed2 = "riposta II";
    public const string Raised = "imbracciato";
    private const int LegendaryRarity = 3;

    public static CoverageReport Build(
        IReadOnlyList<RuledLayer> layers, IReadOnlyList<AppearanceWeapon> weapons, IReadOnlyList<AppearanceShield> shields)
    {
        var artwork = layers.Where(layer => !layer.Rule.Accessory).ToArray();
        var rows = new List<CoverageRow>();
        foreach (var weapon in weapons.Where(w => w.Subtype.Length > 0))
        {
            var hand = LayerRules.Pick(artwork, weapon, 1, [LayerStates.InHand]);
            var first = LayerRules.Pick(artwork, weapon, 1, [LayerStates.Stowed]);
            var second = LayerRules.Pick(artwork, weapon, 2, [LayerStates.Stowed]);
            var missing = new[] { (Hand, hand.Count), (Stowed1, first.Count), (Stowed2, second.Count) }
                .Where(pose => pose.Count == 0).Select(pose => pose.Item1).ToArray();
            var own = hand.Concat(first).Concat(second).Any(layer => layer.Rule.Items.Contains(weapon.Id));
            rows.Add(new(weapon.Id, false, weapon.Name, weapon.Subtype, missing, Names(hand),
                Names(first.Concat(second)), weapon.Rarity >= LegendaryRarity && !own));
        }
        var types = rows.GroupBy(row => row.Subtype).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new CoverageType(group.Key, group.Count(),
                group.Count(row => row.Missing.Contains(Hand)), group.Count(row => row.Missing.Contains(Stowed1)),
                group.Count(row => row.Missing.Contains(Stowed2)))).ToArray();
        foreach (var shield in shields)
        {
            var raised = artwork.Where(layer => layer.Rule.Use == LayerUse.Shield &&
                layer.Rule.When.Contains(LayerStates.ShieldRaised) &&
                (layer.Rule.Items.Count == 0 || layer.Rule.Items.Contains(shield.Id))).ToArray();
            rows.Add(new(shield.Id, true, shield.Name, "scudo", raised.Length == 0 ? [Raised] : [], Names(raised), [], false));
        }
        return new(types, rows);

        // Drawing ids are "file position|layer name": show the layer name.
        static IReadOnlyList<string> Names(IEnumerable<RuledLayer> shown) =>
            shown.Select(layer => layer.Id[(layer.Id.IndexOf('|') + 1)..]).Distinct().ToArray();
    }
}
