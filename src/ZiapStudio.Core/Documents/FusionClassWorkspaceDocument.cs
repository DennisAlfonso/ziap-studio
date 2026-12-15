using ZiapStudio.Core.Fusion.Combat;

namespace ZiapStudio.Core.Documents;

/// <summary>Istantanea in sola lettura delle classi Fusion, delle loro abilità e degli stati collegati.</summary>
public sealed record FusionClassWorkspaceDocument : StudioDocument
{
    public required string ProjectPath { get; init; }
    public required CombatWorkspace Workspace { get; init; }
}
