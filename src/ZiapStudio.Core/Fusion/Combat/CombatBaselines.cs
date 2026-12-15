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
    /// <summary>Bloccata: le modifiche ai suoi record sono rifiutate. Falso se sbloccata di proposito.</summary>
    public bool Locked { get; init; } = true;
    /// <summary>Il disco differisce dall'impronta approvata (valore cambiato fuori dalla baseline).</summary>
    public bool Misaligned { get; init; }
    /// <summary>Il contratto porta le impronte approvate; senza, il disallineamento non è verificabile.</summary>
    public bool FingerprintsKnown { get; init; }
    /// <summary>Modifiche non salvate in memoria su almeno un record della baseline.</summary>
    public bool UnsavedChanges { get; init; }
    public IReadOnlyList<string> Members { get; init; } = [];
}
