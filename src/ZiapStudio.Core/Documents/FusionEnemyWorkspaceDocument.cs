using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Enemies;

namespace ZiapStudio.Core.Documents;

/// <summary>
/// Il workspace Nemici: Enemies.json di RPG Maker unito a FusionCombat.json e ai prefab della
/// mappa di evocazione. Sostituisce la tabella in sola lettura di <c>Database → Nemici</c>.
/// </summary>
public sealed record FusionEnemyWorkspaceDocument : StudioDocument
{
    public string ProjectPath { get; init; } = string.Empty;

    /// <summary>Enemies.json (sempre presente).</summary>
    public JsonNode EnemySourceRoot { get; init; } = new JsonArray();

    public DocumentSourceSnapshot EnemySourceSnapshot { get; init; } = new();

    /// <summary>FusionCombat.json, se il progetto lo usa.</summary>
    public JsonNode? CombatSourceRoot { get; init; }

    public DocumentSourceSnapshot? CombatSourceSnapshot { get; init; }

    /// <summary>La mappa dei prefab (di norma Map021), se è stata individuata.</summary>
    public JsonNode? SpawnMapSourceRoot { get; init; }

    public DocumentSourceSnapshot? SpawnMapSourceSnapshot { get; init; }

    public int SpawnMapId { get; init; }

    public string SpawnMapName { get; init; } = string.Empty;

    public FusionEnemyLookups Lookups { get; init; } = new();

    public FusionEnemyPluginFacts Plugins { get; init; } = new();

    /// <summary>Dove ogni nemico è usato fuori dai tre file modificabili (mappe, scontri, boss).</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<FusionEnemyUsage>> Usages { get; init; } =
        new Dictionary<int, IReadOnlyList<FusionEnemyUsage>>();

    /// <summary>Usi riferiti alla chiave Fusion (ondate, arene, boss).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<FusionEnemyUsage>> EntityUsages { get; init; } =
        new Dictionary<string, IReadOnlyList<FusionEnemyUsage>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Problemi di lettura che non dipendono da un singolo nemico.</summary>
    public IReadOnlyList<FusionEnemyDiagnostic> LoadDiagnostics { get; init; } = [];

    public bool HasCombat => CombatSourceRoot is not null && CombatSourceSnapshot is not null;

    public bool HasSpawnMap => SpawnMapSourceRoot is not null && SpawnMapSourceSnapshot is not null;

    /// <summary>I file da cui parte la sessione di modifica.</summary>
    public IEnumerable<(FusionBossDataSource Source, JsonNode Root, DocumentSourceSnapshot Snapshot)> EditSources()
    {
        yield return (FusionBossDataSource.Enemies, EnemySourceRoot, EnemySourceSnapshot);
        if (HasCombat)
        {
            yield return (FusionBossDataSource.Combat, CombatSourceRoot!, CombatSourceSnapshot!);
        }
        if (HasSpawnMap)
        {
            yield return (FusionBossDataSource.SpawnMap, SpawnMapSourceRoot!, SpawnMapSourceSnapshot!);
        }
    }
}
