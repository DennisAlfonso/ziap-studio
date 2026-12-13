namespace ZiapStudio.Core.Git;

public enum GitChangeKind
{
    Added,
    Modified,
    Deleted,
    Renamed,
    Untracked,
    Conflicted,
}

public sealed record GitFileChange(string Path, GitChangeKind Kind, bool IsStaged, string? OldPath = null);

/// <summary>Commit del grafo: branch corrente e branch remoto tracciato.</summary>
public sealed record GitGraphCommit(
    string Sha,
    string MessageShort,
    string AuthorName,
    DateTimeOffset AuthoredAt,
    IReadOnlyList<string> Parents,
    IReadOnlyList<string> Refs,
    bool IsHead,
    bool IsIncoming,
    bool IsOutgoing);

/// <summary>Contenuto di un file prima e dopo la modifica; null se il file non esiste da quel lato.</summary>
public sealed record GitFileVersions(byte[]? Before, byte[]? After);

public sealed record GitRepositoryStatus(
    bool IsRepository,
    string? BranchName,
    string? HeadSha,
    string? RemoteUrl,
    int AheadBy,
    int BehindBy,
    IReadOnlyList<GitFileChange> Changes)
{
    public static GitRepositoryStatus NotARepository { get; } =
        new(false, null, null, null, 0, 0, Array.Empty<GitFileChange>());

    public bool IsClean => Changes.Count == 0;
}

public sealed record GitCommitSummary(
    string Sha,
    string MessageShort,
    string AuthorName,
    DateTimeOffset AuthoredAt);

public enum GitAccessLevel
{
    Read,
    Write,
}

/// <summary>
/// Credenziale Git a breve scadenza emessa dal broker myZenkai.
/// Il token non compare mai in ToString/log e non va persistito su disco.
/// </summary>
public sealed class GitAccessGrant
{
    public GitAccessGrant(string token, DateTimeOffset expiresAt, string repository, GitAccessLevel level)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Token Git mancante.", nameof(token));
        }

        Token = token;
        ExpiresAt = expiresAt;
        Repository = repository;
        Level = level;
    }

    public string Token { get; }

    public DateTimeOffset ExpiresAt { get; }

    public string Repository { get; }

    public GitAccessLevel Level { get; }

    public bool IsExpired(DateTimeOffset now, TimeSpan margin) => now + margin >= ExpiresAt;

    public override string ToString() => $"GitAccessGrant({Repository}, {Level}, scade {ExpiresAt:u}, token=***)";
}

public interface IGitRepositoryService
{
    GitRepositoryStatus GetStatus(string projectRoot);

    IReadOnlyList<GitCommitSummary> GetHistory(string projectRoot, int maxCount = 50);

    /// <summary>Commit del branch remoto tracciato che mancano in HEAD; legge solo i dati dell'ultimo fetch.</summary>
    IReadOnlyList<GitCommitSummary> GetIncomingHistory(string projectRoot, int maxCount = 50);

    IReadOnlyList<GitGraphCommit> GetGraph(string projectRoot, int maxCount = 200);

    /// <summary>staged: ultimo commit → versione preparata; altrimenti versione preparata → file sul disco.</summary>
    GitFileVersions GetFileVersions(string projectRoot, GitFileChange change);
}

public interface IGitAccessBroker
{
    Task<GitAccessGrant> RequestAccessAsync(
        string repository,
        GitAccessLevel level,
        CancellationToken cancellationToken = default);
}

public sealed class GitAccessDeniedException : Exception
{
    public GitAccessDeniedException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
