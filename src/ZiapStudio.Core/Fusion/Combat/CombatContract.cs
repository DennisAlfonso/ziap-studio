using System.Text.Json;

namespace ZiapStudio.Core.Fusion.Combat;

public enum CombatContractStatus
{
    Loaded,
    Missing,
    Incompatible,
    Invalid,
}

public sealed record CombatTag(
    string Name, IReadOnlyList<string> On, string Label, string Group, string Unit, double? Scale, string? Suffix,
    string Provenance, string NextPhase, IReadOnlyList<string> Reader, string? Note);

public sealed record CombatAbsKey(string Name, string Label, string Unit);

/// <param name="ZeroWins">Un numero dichiarato vince anche se è 0: le voci successive della catena non tornano attive.</param>
public sealed record CombatPrecedenceRule(string Id, string Label, IReadOnlyList<string> Chain, JsonElement Default, bool ZeroWins = false);

public sealed record CombatDamageOverride(int SkillId, string Field, IReadOnlyList<string> Uses, string Formula, string Consumer);

public sealed record CombatCodeRule(string Id, string Title, string Text, IReadOnlyList<int>? SkillIds, IReadOnlyList<int>? StateIds, string Consumer);

public sealed record CombatContractLink(int SkillId, int StateId, string Kind, string How);

public sealed record CombatUnresolvedLink(int SkillId, string Note);

public sealed record CombatBaseline(int SkillId, string Name);

/// <summary>Dove sta lo snapshot del «Primo bilanciamento» (righe dei record come furono approvate) e come si chiama.</summary>
/// <summary><c>IgnoredFields</c>: campi di sola presentazione (l'icona) che nel confronto con la baseline non contano.</summary>
public sealed record CombatBaselineSnapshotRef(string File, string Label, IReadOnlyList<string>? IgnoredFields = null);

public sealed record CombatBaselineDependency(int SkillId, string Reason, string Consumer);

/// <summary>Un record protetto da una o più baseline, con l'impronta approvata (SHA-256 della sua riga nel file).</summary>
public sealed record CombatBaselineRecord(string File, int Id, IReadOnlyList<string> Baselines, string Fingerprint);

public sealed record CombatConformanceCase(
    string Id, string Rule, IReadOnlyDictionary<string, string> Skill, IReadOnlyDictionary<string, JsonElement> State, JsonElement Expect);

public sealed record CombatScope(IReadOnlyList<int> ClassIds, IReadOnlyList<int> AbilitySkillIds, IReadOnlyList<int> StateIds);

/// <summary>
/// Il contratto di authoring di Fusion (data/fusion/combat-authoring.json): nomi, unità, precedenze,
/// legami e regole scritte nel codice. Non contiene coefficienti e Studio non lo scrive mai.
/// </summary>
public sealed record CombatContract
{
    public const string SchemaName = "fhd.combat-authoring";
    public const int SupportedSchemaVersion = 1;
    public const string RelativePath = "data/fusion/combat-authoring.json";

    public string Schema { get; init; } = string.Empty;
    public int SchemaVersion { get; init; }
    public string ContractVersion { get; init; } = string.Empty;
    public CombatScope Scope { get; init; } = new([], [], []);
    public IReadOnlyList<CombatTag> Tags { get; init; } = [];
    public IReadOnlyList<CombatAbsKey> AbsKeys { get; init; } = [];
    public IReadOnlyList<CombatPrecedenceRule> Precedence { get; init; } = [];
    public IReadOnlyList<CombatDamageOverride> DamageOverrides { get; init; } = [];
    public IReadOnlyList<CombatCodeRule> CodeRules { get; init; } = [];
    public IReadOnlyList<CombatContractLink> Links { get; init; } = [];
    public IReadOnlyList<CombatUnresolvedLink> UnresolvedLinks { get; init; } = [];
    public IReadOnlyList<CombatBaseline> Baselines { get; init; } = [];
    public IReadOnlyList<CombatBaselineDependency> BaselineDependencies { get; init; } = [];
    public IReadOnlyList<CombatBaselineRecord> BaselineRecords { get; init; } = [];
    public CombatBaselineSnapshotRef? BaselineSnapshot { get; init; }
    /// <summary>Contratto 1.3.0: modelli di combattimento descrittivi. Grezzi: si leggono con <see cref="CombatFormulaCatalog.Parse"/>, che tollera definizioni non valide.</summary>
    public System.Text.Json.JsonElement? Formulas { get; init; }
    public IReadOnlyList<CombatConformanceCase> Conformance { get; init; } = [];

    /// <summary>Il tag dichiarato, anche con il suffisso <c>_&lt;id&gt;</c> dove il contratto lo prevede.</summary>
    public CombatTag? FindTag(string name)
    {
        var exact = Tags.FirstOrDefault(tag => tag.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var cut = name.LastIndexOf('_');
        if (cut <= 0 || !int.TryParse(name.AsSpan(cut + 1), out _)) return null;
        return Tags.FirstOrDefault(tag => tag.Suffix is not null && tag.Name.Equals(name[..cut], StringComparison.OrdinalIgnoreCase));
    }

    public CombatPrecedenceRule? Rule(string id) => Precedence.FirstOrDefault(rule => rule.Id == id);

    public static CombatContractLoad Parse(string? json)
    {
        if (json is null)
        {
            return new(CombatContractStatus.Missing, null,
                $"Manca {RelativePath}: i dati sono mostrati come sono, senza interpretarli.");
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var schema = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schema", out var name) ? name.GetString() : null;
            var version = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var number) &&
                number.TryGetInt32(out var parsed) ? parsed : 0;
            if (schema != SchemaName || version != SupportedSchemaVersion)
            {
                return new(CombatContractStatus.Incompatible, null,
                    $"Contratto non compatibile ({schema ?? "senza schema"}, versione {version}; Studio legge la {SupportedSchemaVersion}): " +
                    "i dati sono mostrati senza interpretarli.");
            }
            var contract = root.Deserialize<CombatContract>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return contract is null || contract.Tags is null || contract.Precedence is null
                ? new(CombatContractStatus.Invalid, null, "Contratto incompleto: i dati sono mostrati senza interpretarli.")
                : new(CombatContractStatus.Loaded, contract, $"Contratto {contract.ContractVersion}");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return new(CombatContractStatus.Invalid, null, $"Contratto illeggibile ({exception.Message}): i dati sono mostrati senza interpretarli.");
        }
    }
}

public sealed record CombatContractLoad(CombatContractStatus Status, CombatContract? Contract, string Message);
