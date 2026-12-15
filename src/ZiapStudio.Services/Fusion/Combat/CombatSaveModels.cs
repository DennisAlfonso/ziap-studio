namespace ZiapStudio.Services.Fusion.Combat;

public enum CombatSaveStatus
{
    NoChanges,
    Saved,
    ValidationFailed,
    ExternalModification,
    /// <summary>Scrittura non consentita adesso (RPG Maker aperto, rivalidazione richiesta): nulla è stato scritto.</summary>
    Blocked,
    Failed,
    /// <summary>Un file ha fallito: i file già scritti sono stati riportati agli originali.</summary>
    RolledBack,
    /// <summary>Il ripristino non è completo (conflitto o errore): serve il recupero, il journal è rimasto.</summary>
    RecoveryRequired,
}

public sealed record CombatSaveResult(CombatSaveStatus Status, string Message)
{
    public IReadOnlyList<string> Files { get; init; } = [];
    public string OperationId { get; init; } = string.Empty;
    public string? ReportPath { get; init; }
    public bool IsSuccess => Status is CombatSaveStatus.Saved or CombatSaveStatus.NoChanges;
}

/// <summary>Punto d'innesto delle prove: permette di far fallire o interrompere la scrittura di un file.</summary>
public interface ICombatSaveFault
{
    /// <summary>Un'eccezione qualunque fa partire il rollback; <see cref="CombatSaveCrash"/> simula l'interruzione del processo.</summary>
    Task BeforeWriteAsync(int index, string path);
}

/// <summary>Simula la morte del processo a metà salvataggio: non viene gestita, il journal resta com'è.</summary>
public sealed class CombatSaveCrash(string message = "Interruzione simulata.") : Exception(message);

public sealed class CombatJournalFile
{
    public string Path { get; set; } = string.Empty;
    public string OriginalHash { get; set; } = string.Empty;
    public string NewHash { get; set; } = string.Empty;
    public string Snapshot { get; set; } = string.Empty;
    /// <summary>Pending, Writing, Written, RolledBack, Conflict.</summary>
    public string Status { get; set; } = "Pending";
}

public sealed class CombatJournal
{
    public string OperationId { get; set; } = string.Empty;
    /// <summary>Prepared, Writing, Completed, RolledBack, RecoveryRequired.</summary>
    public string State { get; set; } = "Prepared";
    public DateTimeOffset CreatedAt { get; set; }
    public List<CombatJournalFile> Files { get; set; } = [];
    public string Note { get; set; } = string.Empty;
}

public sealed record CombatRecoveryResult(string OperationId, bool Complete, IReadOnlyList<string> Restored, IReadOnlyList<string> Conflicts);
