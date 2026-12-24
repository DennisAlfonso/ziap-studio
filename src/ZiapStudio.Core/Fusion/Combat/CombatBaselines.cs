namespace ZiapStudio.Core.Fusion.Combat;

/// <summary>I record protetti dalle baseline approvate e i motivi per cui il calcolo potrebbe non essere certo.</summary>
public sealed record BaselineScope
{
    public static BaselineScope Unavailable(string message) => new() { Available = false, Message = message };

    public bool Available { get; init; } = true;
    public string Message { get; init; } = string.Empty;
    /// <summary>Chiave «Skills:31» o «States:101» → nomi delle baseline che la proteggono.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Records { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
    /// <summary>Baseline → chiavi dei record che ne fanno parte.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Members { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
    /// <summary>Dipendenze che non si risolvono con certezza: finché ce ne sono, nessuna modifica è autorizzata.</summary>
    public IReadOnlyList<string> Unresolved { get; init; } = [];
}

/// <summary>Stato di una baseline, con le condizioni distinte che l'interfaccia deve poter mostrare.</summary>
public sealed record BaselineStatus
{
    public required string Name { get; init; }
    public required int SkillId { get; init; }
    /// <summary>La protezione è applicata dal servizio di modifica (store); senza, il dato è solo informativo.</summary>
    public bool Enforced { get; init; }
    /// <summary>
    /// D4 rivista: la baseline non blocca nulla da sola. Protetta = il Game Designer ha attivato di proposito la protezione e
    /// le modifiche ai suoi record (e a quelli condivisi) sono rifiutate finché non la disattiva.
    /// </summary>
    public bool Protected { get; init; }
    /// <summary>Nome mostrato, per esempio «Primo bilanciamento — V1.0».</summary>
    public string Label { get; init; } = string.Empty;
    /// <summary>Il disco differisce dall'impronta approvata (valore cambiato fuori dalla baseline).</summary>
    public bool Misaligned { get; init; }
    /// <summary>Il contratto porta le impronte approvate; senza, il disallineamento non è verificabile.</summary>
    public bool FingerprintsKnown { get; init; }
    /// <summary>Modifiche non salvate in memoria su almeno un record della baseline.</summary>
    public bool UnsavedChanges { get; init; }
    /// <summary>Record che la baseline comprende oggi, secondo i dati: sono quelli della protezione facoltativa.</summary>
    public IReadOnlyList<string> Members { get; init; } = [];
    /// <summary>Record approvati insieme alla baseline (dal contratto): non cambiano quando cambiano i dati.</summary>
    public IReadOnlyList<string> HistoricalMembers { get; init; } = [];
}
