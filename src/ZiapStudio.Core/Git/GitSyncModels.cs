namespace ZiapStudio.Core.Git;

public sealed record GitIdentity(string Name, string Email);

/// <summary>Fotografia da confermare prima di sostituire i commit locali con il branch remoto.</summary>
public sealed record GitRemoteResetPreview(
    string LocalBranch,
    string LocalSha,
    string RemoteBranch,
    string RemoteSha,
    int LocalCommitCount,
    int IncomingCommitCount,
    IReadOnlyList<GitCommitSummary> LocalCommits);

public sealed record GitRemoteResetResult(string BackupBranch, string PreviousSha, string CurrentSha);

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

    /// <summary>Fetch di tutti i remoti; restituisce i nomi di quelli che non è stato possibile controllare.</summary>
    Task<IReadOnlyList<string>> FetchAsync(string projectRoot, CancellationToken cancellationToken = default);

    /// <summary>Prepara per il commit i file indicati.</summary>
    void Stage(string projectRoot, IReadOnlyList<string> paths);

    /// <summary>Toglie i file dal prossimo commit senza toccare il disco.</summary>
    void Unstage(string projectRoot, IReadOnlyList<string> paths);

    /// <summary>
    /// Scarta le modifiche non preparate. I file non tracciati vengono passati a removeUntracked,
    /// che decide come eliminarli (in Studio: Cestino di Windows).
    /// </summary>
    void Discard(string projectRoot, IReadOnlyList<string> paths, Action<string> removeUntracked);

    /// <summary>Aggiunge un file non tracciato a .gitignore.</summary>
    void Ignore(string projectRoot, string path);

    /// <summary>Crea un commit con i soli file preparati. Restituisce lo sha.</summary>
    string CommitStaged(string projectRoot, string message, GitIdentity identity);

    /// <summary>
    /// Sostituisce l'ultimo commit, solo se non è ancora pubblicato. message vuoto conserva il messaggio;
    /// includeAll prepara prima tutte le modifiche. Restituisce lo sha.
    /// </summary>
    Task<string> AmendAsync(string projectRoot, string expectedHeadSha, string? message, GitIdentity identity,
        bool includeAll, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetch + integrazione: fast-forward, oppure unione automatica se i branch divergono e non ci sono
    /// conflitti (richiede nessuna modifica locale non committata). Con conflitti non cambia nulla e lancia
    /// GitOperationException con l'elenco dei file.
    /// </summary>
    Task<GitPullOutcome> PullAsync(string projectRoot, GitIdentity identity, CancellationToken cancellationToken = default);

    /// <summary>Fetch + solo fast-forward. Se i branch divergono, non modifica indice, file o HEAD.</summary>
    Task<GitPullOutcome> PullFastForwardAsync(string projectRoot, GitIdentity identity, CancellationToken cancellationToken = default);

    /// <summary>Unisce il branch remoto già scaricato, senza fetch né push.</summary>
    Task<GitPullOutcome> MergeAsync(string projectRoot, GitIdentity identity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifica il remoto e annulla solo l'ultimo commit non pubblicato, conservando indice e file.
    /// expectedHeadSha impedisce di annullare un commit diverso da quello mostrato alla conferma.
    /// </summary>
    Task<string> UndoLastCommitAsync(string projectRoot, string expectedHeadSha, CancellationToken cancellationToken = default);

    /// <summary>Fetch e anteprima dell'allineamento al remoto; richiede file e indice puliti.</summary>
    Task<GitRemoteResetPreview> PreviewRemoteResetAsync(string projectRoot, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dopo conferma, salva i commit locali in un branch di sicurezza e allinea al remoto.
    /// Rifiuta file pendenti e qualsiasi variazione dei branch rispetto all'anteprima. Nessun push.
    /// </summary>
    Task<GitRemoteResetResult> ResetToRemoteAsync(string projectRoot, GitRemoteResetPreview preview, CancellationToken cancellationToken = default);

    /// <summary>Push del branch corrente. Rifiutato se il remote ha commit che non hai.</summary>
    Task PushAsync(string projectRoot, CancellationToken cancellationToken = default);
}
