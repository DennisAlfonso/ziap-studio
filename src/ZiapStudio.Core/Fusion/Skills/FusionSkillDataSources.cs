namespace ZiapStudio.Core.Fusion.Skills;

/// <summary>
/// Testo dei database letti insieme a Skills.json, conservato per ricostruire
/// l'inventario dallo stato di editing senza rileggere il disco.
/// </summary>
public sealed record FusionSkillDataSources
{
    public string? States { get; init; }
    public string? Classes { get; init; }
    public string? System { get; init; }
    public string? Weapons { get; init; }
    public string? Enemies { get; init; }
    public string? Items { get; init; }
}
