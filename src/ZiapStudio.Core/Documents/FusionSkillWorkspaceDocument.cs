using ZiapStudio.Core.Fusion.Skills;

namespace ZiapStudio.Core.Documents;

public sealed record FusionSkillWorkspaceDocument : StudioDocument
{
    public string ProjectPath { get; init; } = string.Empty;

    public IReadOnlyList<FusionSkill> Skills { get; init; } = [];

    // Skills.json come database RPG Maker: base della DocumentEditSession dell'editor.
    public RpgMakerDatabaseDocument SkillsDatabase { get; init; } = new();

    public FusionSkillLookups Lookups { get; init; } = new();

    public FusionSkillDataSources Sources { get; init; } = new();

    public IReadOnlyList<FusionSkillClass> Classes { get; init; } = [];

    public IReadOnlyList<FusionSkillDiagnostic> Diagnostics { get; init; } = [];

    public int EmptySlotCount { get; init; }

    public int SectionHeaderCount { get; init; }

    public int CountOf(FusionSkillCategory category) =>
        Skills.Count(skill => skill.Category == category);

    public int YatoCount => Skills.Count(skill => skill.IsYato);

    public int CompleteCount => Skills.Count(skill => skill.Readiness == FusionSkillReadiness.Complete);

    public int DraftCount => Skills.Count(skill => skill.Readiness == FusionSkillReadiness.Draft);

    public int PlaceholderCount => Skills.Count(skill => skill.Readiness == FusionSkillReadiness.Placeholder);

    public int ErrorCount => Diagnostics.Count(diagnostic =>
        diagnostic.Severity == FusionSkillDiagnosticSeverity.Error);

    public int WarningCount => Diagnostics.Count(diagnostic =>
        diagnostic.Severity == FusionSkillDiagnosticSeverity.Warning);
}
