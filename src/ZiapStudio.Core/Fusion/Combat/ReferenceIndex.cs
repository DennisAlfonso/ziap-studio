namespace ZiapStudio.Core.Fusion.Combat;

public enum CombatRecordKind
{
    Class,
    Skill,
    State,
    Weapon,
    Enemy,
    Boss,
}

/// <summary>Identità stabile di un record: file e ID numerico, che non cambiano mai.</summary>
public readonly record struct RecordRef(CombatRecordKind Kind, int Id);

public enum CombatRelation
{
    Learns,
    Uses,
    Apply,
    Consume,
    Interact,
}

public sealed record CombatReference(RecordRef From, RecordRef To, CombatRelation Relation, string How);

/// <summary>Chi usa cosa, calcolato dai dati e dal contratto a ogni lettura; mai salvato in un file.</summary>
public sealed class ReferenceIndex
{
    private readonly HashSet<CombatReference> _references = [];

    public IReadOnlyCollection<CombatReference> All => _references;

    public void Add(RecordRef from, RecordRef to, CombatRelation relation, string how)
    {
        if (from.Id > 0 && to.Id > 0) _references.Add(new CombatReference(from, to, relation, how));
    }

    public IReadOnlyList<CombatReference> To(RecordRef target) => _references
        .Where(reference => reference.To == target)
        .OrderBy(reference => reference.From.Kind).ThenBy(reference => reference.From.Id).ThenBy(reference => reference.How, StringComparer.Ordinal)
        .ToArray();

    public IReadOnlyList<CombatReference> From(RecordRef source) => _references
        .Where(reference => reference.From == source)
        .OrderBy(reference => reference.To.Kind).ThenBy(reference => reference.To.Id).ThenBy(reference => reference.How, StringComparer.Ordinal)
        .ToArray();
}
