namespace ZiapStudio.Core.Fusion.Appearance;

/// <summary>Timing of an attack skill, from its &lt;ABS&gt; block. Null values are formulas Studio cannot evaluate.</summary>
public sealed record AttackSkill(int Id, string Name, double? PauseSeconds, int? ImpactUpdates, int Repeats, int RepeatDelayMs);

/// <summary>The skills a weapon uses: its light combo in order, and the heavy strike if it has one.</summary>
public sealed record WeaponAttacks(AppearanceWeapon Weapon, IReadOnlyList<int> Light, int Heavy);

/// <summary>A step of a weapon type: "leggero-1", "leggero-2", … "pesante", or "colpo" without a combo.</summary>
public sealed record AttackMove(string Id, string Label, bool Heavy, AttackSkill? Skill, int SkillId, IReadOnlyList<int> Weapons);

public sealed record AttackType(
    string Subtype, int WeaponCount, IReadOnlyList<AttackMove> Moves, IReadOnlyList<AppearanceWeapon> Different);

public static class AttackInventory
{
    /// <summary>
    /// Groups weapons by type. The sequence most weapons share is the type's moves; weapons that use
    /// another one are listed apart, so a single odd tag is visible instead of hidden.
    /// </summary>
    public static IReadOnlyList<AttackType> Build(
        IEnumerable<WeaponAttacks> weapons, IReadOnlyDictionary<int, AttackSkill> skills) =>
        weapons.Where(w => w.Weapon.Subtype.Length > 0).GroupBy(w => w.Weapon.Subtype)
            .OrderBy(group => group.Key, StringComparer.Ordinal).Select(group =>
            {
                var common = group.GroupBy(Sequence).OrderByDescending(g => g.Count())
                    .ThenBy(g => g.Key, StringComparer.Ordinal).First().ToArray();
                var pattern = common[0];
                var ids = common.Select(w => w.Weapon.Id).ToArray();
                var moves = pattern.Light.Select((skill, index) =>
                {
                    var alone = pattern.Light.Count == 1 && pattern.Heavy <= 0;
                    return Move(alone ? "colpo" : $"leggero-{index + 1}", alone ? "Colpo" : $"Leggero {index + 1}", false, skill);
                }).ToList();
                if (pattern.Heavy > 0) moves.Add(Move("pesante", "Pesante", true, pattern.Heavy));
                return new AttackType(group.Key, group.Count(), moves,
                    group.Where(w => Sequence(w) != Sequence(pattern)).Select(w => w.Weapon).ToArray());

                AttackMove Move(string id, string label, bool heavy, int skill) =>
                    new(id, label, heavy, skills.GetValueOrDefault(skill), skill, ids);
            }).ToArray();

    private static string Sequence(WeaponAttacks weapon) => string.Join(",", weapon.Light) + "|" + weapon.Heavy;
}
