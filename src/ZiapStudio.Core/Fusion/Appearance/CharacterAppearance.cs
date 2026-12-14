namespace ZiapStudio.Core.Fusion.Appearance;

/// <summary>A PNG sheet on disk. Size is zero when the file is missing or unreadable.</summary>
public sealed record AppearanceSheet(string FullPath, string RelativePath, bool Exists, int Width, int Height);

public sealed record AppearanceWeapon(int Id, string Name, string Subtype, bool TwoHanded, bool Firearm, int Rarity = 0)
{
    public override string ToString() => $"{Name} · #{Id}";
}

public sealed record AppearanceCatalog(
    string Profile, AppearanceSheet Body, int BodyColumns, int FrameSpeed, IReadOnlyList<string> Actions);

public sealed record CharacterAppearanceCatalog
{
    public required AppearanceCatalog Character { get; init; }
    public IReadOnlyList<AppearanceWeapon> Weapons { get; init; } = [];
    public IReadOnlyList<AppearanceShield> Shields { get; init; } = [];
    public IReadOnlyList<AttackType> Attacks { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>What is equipped: weapons in slot I / II (null = empty), the selected one and the shield.</summary>
public sealed record AppearanceSelection(
    AppearanceWeapon? First, AppearanceWeapon? Second, bool SecondSelected = false, bool Holstered = false,
    AppearanceShield? Shield = null);

public static class CharacterAppearancePlugin
{
    /// <summary><see cref="LayerRules"/> follows this version of FHD_PlayerEquipmentVisuals.</summary>
    public const string MirroredVersion = "0.8.0";
}
