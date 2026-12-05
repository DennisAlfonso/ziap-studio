namespace ZiapStudio.Core.Git;

public sealed record GitIdentity(string Name, string Email);

public enum GitTransferPhase
{
    Downloading,
    CheckingOut,
}

/// <summary>Avanzamento di un download Git. Il peso totale non è noto in anticipo: si stima dagli oggetti.</summary>
public sealed record GitTransferProgress(
    GitTransferPhase Phase,
    long ReceivedObjects,
    long TotalObjects,
    long ReceivedBytes,
    long CompletedFiles,
    long TotalFiles);

public enum GitPullOutcome
{
    UpToDate,
    FastForwarded,
    Merged,
}

public sealed class GitOperationException : Exception
{
    public GitOperationException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

public interface IGitSyncService
{
    /// <summary>
    /// Primo download: clona owner/nome in una NUOVA sottocartella di parentDirectory e restituisce il percorso.
    /// Rifiuta cartelle di destinazione già popolate; in caso di errore rimuove solo ciò che ha creato.
    /// </summary>
    Task<string> CloneAsync(
        string repository,
        string parentDirectory,
        IProgress<GitTransferProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>Crea un commit con le modifiche indicate (o tutte se paths è null). Restituisce lo sha.</summary>
    string Commit(string projectRoot, string message, GitIdentity identity, IReadOnlyList<string>? paths = null);

    Task FetchAsync(string projectRoot, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetch + integrazione: fast-forward, oppure unione automatica se i branch divergono e non ci sono
    /// conflitti (richiede nessuna modifica locale non committata). Con conflitti non cambia nulla e lancia
    /// GitOperationException con l'elenco dei file.
    /// </summary>
    Task<GitPullOutcome> PullAsync(string projectRoot, GitIdentity identity, CancellationToken cancellationToken = default);

    /// <summary>Push del branch corrente. Rifiutato se il remote ha commit che non hai.</summary>
    Task PushAsync(string projectRoot, CancellationToken cancellationToken = default);
}
