using ZiapStudio.Core.Fusion.Bosses;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;

namespace ZiapStudio.Core.Documents;

public sealed record FusionBossWorkspaceDocument : StudioDocument
{
    public IReadOnlyList<FusionBossPluginStatus> Plugins { get; init; } = [];

    public IReadOnlyList<FusionBossDatabaseSummary> Databases { get; init; } = [];

    public IReadOnlyList<FusionBossDiagnostic> Diagnostics { get; init; } = [];

    public IReadOnlyList<FusionBossEncounterDefinition> Encounters { get; init; } = [];

    public IReadOnlyList<FusionBossArenaDefinition> Arenas { get; init; } = [];

    public IReadOnlyList<FusionBossAttackGeometry> AttackGeometries { get; init; } = [];

    public string ProjectPath { get; init; } = string.Empty;

    /// <summary>FusionEncounters.json, la base della modifica di fasi e sequenze.</summary>
    public JsonNode? EncounterSourceRoot { get; init; }

    public DocumentSourceSnapshot? EncounterSourceSnapshot { get; init; }

    /// <summary>FusionCombat.json: boss, entità nemiche e ricompense.</summary>
    public JsonNode? CombatSourceRoot { get; init; }

    public DocumentSourceSnapshot? CombatSourceSnapshot { get; init; }

    /// <summary>Enemies.json: le statistiche del database nemici di RPG Maker.</summary>
    public JsonNode? EnemySourceRoot { get; init; }

    public DocumentSourceSnapshot? EnemySourceSnapshot { get; init; }

    /// <summary>Nomi di oggetti, armi, armature e nemici, per mostrare gli ID in modo leggibile.</summary>
    public FusionBossLookups Lookups { get; init; } = FusionBossLookups.Empty;

    /// <summary>Quali nemici partecipano a ciascuno scontro (boss, scudo, nemici evocati).</summary>
    public IReadOnlyList<FusionBossEncounterEntityLink> EncounterEntities { get; init; } = [];

    /// <summary>Si possono modificare boss e nemici solo se FusionCombat.json è disponibile.</summary>
    public bool CanEditCombat => CombatSourceRoot is not null && CombatSourceSnapshot is not null;

    public bool PluginIsActive => Plugins.Any(plugin => plugin.IsActive);

    public int ErrorCount => Diagnostics.Count(diagnostic =>
        diagnostic.Severity == FusionBossDiagnosticSeverity.Error);

    public int WarningCount => Diagnostics.Count(diagnostic =>
        diagnostic.Severity == FusionBossDiagnosticSeverity.Warning);

    public bool IsValid => ErrorCount == 0;

    public int GetRecordCount(string collectionId) => Databases
        .SelectMany(database => database.Collections)
        .Where(collection => collection.Id.Equals(
            collectionId,
            StringComparison.OrdinalIgnoreCase))
        .Sum(collection => collection.RecordIds.Count);
}
