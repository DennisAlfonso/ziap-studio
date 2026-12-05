using System.Text.RegularExpressions;
using LibGit2Sharp;
using LibGit2Sharp.Handlers;
using ZiapStudio.Core.Git;

namespace ZiapStudio.Services.Git;

/// <summary>
/// Commit, fetch, pull (solo fast-forward) e push. Il token del broker viene usato solo
/// verso github.com, vive solo per la durata dell'operazione e non viene scritto nella config.
/// </summary>
public sealed partial class LibGit2GitSyncService : IGitSyncService
{
    private const string RemoteName = "origin";
    private readonly IGitAccessBroker _broker;

    public LibGit2GitSyncService(IGitAccessBroker broker)
    {
        _broker = broker ?? throw new ArgumentNullException(nameof(broker));
    }

    public async Task<string> CloneAsync(
        string repository,
        string parentDirectory,
        IProgress<GitTransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var match = RepositorySlug().Match(repository ?? string.Empty);
        if (!match.Success)
        {
            throw new GitOperationException("Repository non valido (atteso owner/nome).");
        }

        if (string.IsNullOrWhiteSpace(parentDirectory) || !Directory.Exists(parentDirectory))
        {
            throw new GitOperationException("Scegli una cartella di destinazione esistente.");
        }

        var name = match.Groups["repo"].Value;
        var target = Path.Combine(Path.GetFullPath(parentDirectory), name);
        var createdByUs = false;
        if (Directory.Exists(target))
        {
            if (Directory.EnumerateFileSystemEntries(target).Any())
            {
                throw new GitOperationException(
                    $"La cartella \"{name}\" esiste già e non è vuota. Scegli un'altra destinazione.");
            }
        }
        else
        {
            Directory.CreateDirectory(target);
            createdByUs = true;
        }

        var grant = await _broker.RequestAccessAsync(
            $"{match.Groups["owner"].Value}/{name}", GitAccessLevel.Read, cancellationToken);
        try
        {
            await Task.Run(() =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var lastReport = TimeSpan.Zero;
                bool Throttled(bool force)
                {
                    if (!force && clock.Elapsed - lastReport < TimeSpan.FromMilliseconds(150))
                    {
                        return true;
                    }

                    lastReport = clock.Elapsed;
                    return false;
                }

                var options = new CloneOptions();
                options.FetchOptions.CredentialsProvider = Credentials(grant);
                options.FetchOptions.OnTransferProgress = transfer =>
                {
                    if (progress is not null && !Throttled(transfer.ReceivedObjects == transfer.TotalObjects))
                    {
                        progress.Report(new GitTransferProgress(
                            GitTransferPhase.Downloading,
                            transfer.ReceivedObjects,
                            transfer.TotalObjects,
                            transfer.ReceivedBytes,
                            0,
                            0));
                    }

                    return !cancellationToken.IsCancellationRequested;
                };
                options.OnCheckoutProgress = (_, completed, total) =>
                {
                    if (progress is not null && !Throttled(completed == total))
                    {
                        progress.Report(new GitTransferProgress(
                            GitTransferPhase.CheckingOut, 0, 0, 0, completed, total));
                    }
                };
                Repository.Clone(
                    $"https://github.com/{match.Groups["owner"].Value}/{name}.git",
                    target,
                    options);
            }, CancellationToken.None);
            return target;
        }
        catch (Exception exception) when (exception is LibGit2SharpException or OperationCanceledException)
        {
            // La cartella era vuota o creata da noi: ripulirla è sicuro.
            TryDeleteDirectory(target);
            if (!createdByUs)
            {
                Directory.CreateDirectory(target);
            }

            if (exception is OperationCanceledException || cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException("Download annullato.", exception, cancellationToken);
            }

            throw new GitOperationException("Download non riuscito (rete o permessi).", exception);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Pulizia best-effort: l'errore originale resta quello riportato.
        }
    }

    public string Commit(string projectRoot, string message, GitIdentity identity, IReadOnlyList<string>? paths = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            throw new GitOperationException("Scrivi un messaggio di commit.");
        }

        using var repository = Open(projectRoot);
        if (repository.Index.Conflicts.Any())
        {
            throw new GitOperationException("Risolvi prima i conflitti.");
        }

        if (paths is null)
        {
            Commands.Stage(repository, "*");
        }
        else
        {
            // Solo i file scelti entrano nel commit: toglie dall'area di staging quelli già
            // preparati ma non selezionati (es. preparati da un altro strumento).
            var selected = new HashSet<string>(paths.Select(p => p.Replace('\\', '/')), StringComparer.Ordinal);
            var stagedFlags = FileStatus.NewInIndex | FileStatus.ModifiedInIndex |
                              FileStatus.DeletedFromIndex | FileStatus.RenamedInIndex;
            foreach (var entry in repository.RetrieveStatus(new StatusOptions { IncludeUntracked = false }))
            {
                if ((entry.State & stagedFlags) != 0 && !selected.Contains(entry.FilePath.Replace('\\', '/')))
                {
                    Commands.Unstage(repository, entry.FilePath);
                }
            }

            foreach (var path in paths)
            {
                if (Path.IsPathRooted(path) || path.Split('/', '\\').Contains(".."))
                {
                    throw new GitOperationException($"Percorso non valido: {path}");
                }

                Commands.Stage(repository, path);
            }
        }

        var staged = repository.Head.Tip is { } tip
            ? repository.Diff.Compare<TreeChanges>(tip.Tree, DiffTargets.Index).Count
            : repository.Index.Count;
        if (staged == 0)
        {
            throw new GitOperationException("Nessuna modifica da committare.");
        }

        var signature = ToSignature(identity);
        return repository.Commit(message.Trim(), signature, signature).Sha;
    }

    public async Task FetchAsync(string projectRoot, CancellationToken cancellationToken = default)
    {
        var slug = ResolveSlug(projectRoot, requireTrackedBranch: false);
        var grant = await _broker.RequestAccessAsync(slug, GitAccessLevel.Read, cancellationToken);
        await Task.Run(() =>
        {
            using var repository = Open(projectRoot);
            FetchInternal(repository, GetGitHubRemote(repository, out _), grant);
        }, cancellationToken);
    }

    public async Task<GitPullOutcome> PullAsync(
        string projectRoot,
        GitIdentity identity,
        CancellationToken cancellationToken = default)
    {
        var signature = ToSignature(identity);
        var slug = ResolveSlug(projectRoot, requireTrackedBranch: true);
        var grant = await _broker.RequestAccessAsync(slug, GitAccessLevel.Read, cancellationToken);
        return await Task.Run(() =>
        {
            using var repository = Open(projectRoot);
            FetchInternal(repository, GetGitHubRemote(repository, out _), grant);
            return GitIntegrator.Integrate(repository, signature);
        }, cancellationToken);
    }

    public async Task PushAsync(string projectRoot, CancellationToken cancellationToken = default)
    {
        var slug = ResolveSlug(projectRoot, requireTrackedBranch: true);
        var grant = await _broker.RequestAccessAsync(slug, GitAccessLevel.Write, cancellationToken);
        await Task.Run(() =>
        {
            using var repository = Open(projectRoot);
            var remote = GetGitHubRemote(repository, out _);
            FetchInternal(repository, remote, grant);
            var branch = repository.Head;
            if (branch.TrackingDetails.BehindBy > 0)
            {
                throw new GitOperationException(
                    "Il remoto ha commit che non hai. Esegui prima la sincronizzazione.");
            }

            try
            {
                repository.Network.Push(
                    remote,
                    branch.CanonicalName,
                    new PushOptions { CredentialsProvider = Credentials(grant) });
            }
            catch (LibGit2SharpException exception)
            {
                throw new GitOperationException(
                    "Push rifiutato dal server (permessi o protezione del branch).", exception);
            }
        }, cancellationToken);
    }

    private static string ResolveSlug(string projectRoot, bool requireTrackedBranch)
    {
        using var repository = Open(projectRoot);
        GetGitHubRemote(repository, out var slug);
        if (requireTrackedBranch)
        {
            RequireTrackedBranch(repository);
        }

        return slug;
    }

    private static void FetchInternal(Repository repository, Remote remote, GitAccessGrant grant)
    {
        try
        {
            Commands.Fetch(
                repository,
                remote.Name,
                remote.FetchRefSpecs.Select(r => r.Specification),
                new FetchOptions { CredentialsProvider = Credentials(grant) },
                null);
        }
        catch (LibGit2SharpException exception)
        {
            throw new GitOperationException("Fetch non riuscito (rete o permessi).", exception);
        }
    }

    // libgit2 richiama il callback all'infinito se il server rifiuta le credenziali:
    // dopo il primo tentativo si interrompe con un errore chiaro.
    private static CredentialsHandler Credentials(GitAccessGrant grant)
    {
        var attempts = 0;
        return (_, _, _) =>
        {
            if (++attempts > 1)
            {
                throw new GitOperationException(
                    "GitHub ha rifiutato il token. Controlla che l'app sia installata sul repository.");
            }

            return new UsernamePasswordCredentials { Username = "x-access-token", Password = grant.Token };
        };
    }

    private static Remote GetGitHubRemote(Repository repository, out string slug)
    {
        var remote = repository.Network.Remotes[RemoteName]
            ?? throw new GitOperationException("Il repository non ha un remote 'origin'.");
        var match = GitHubUrl().Match(remote.Url);
        if (!match.Success)
        {
            // Mai inviare il token a host diversi da github.com.
            throw new GitOperationException("Il remote 'origin' non è un repository GitHub HTTPS.");
        }

        slug = $"{match.Groups["owner"].Value}/{match.Groups["repo"].Value}";
        return remote;
    }

    private static Branch RequireTrackedBranch(Repository repository)
    {
        var head = repository.Head;
        if (!head.IsCurrentRepositoryHead || head.IsRemote)
        {
            throw new GitOperationException("Nessun branch attivo (HEAD detached).");
        }

        return head.IsTracking
            ? head
            : throw new GitOperationException("Il branch corrente non traccia un branch remoto.");
    }

    private static Repository Open(string projectRoot)
    {
        var path = Repository.Discover(projectRoot)
            ?? throw new GitOperationException("La cartella non è un repository Git.");
        return new Repository(path);
    }

    private static Signature ToSignature(GitIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (string.IsNullOrWhiteSpace(identity.Name) || string.IsNullOrWhiteSpace(identity.Email))
        {
            throw new GitOperationException("Identità myZenkai non disponibile: accedi di nuovo.");
        }

        return new Signature(identity.Name.Trim(), identity.Email.Trim(), DateTimeOffset.Now);
    }

    [GeneratedRegex(@"^(?<owner>[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99})/(?<repo>[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99})$")]
    private static partial Regex RepositorySlug();

    [GeneratedRegex(@"^https://github\.com/(?<owner>[A-Za-z0-9_.-]+)/(?<repo>[A-Za-z0-9_.-]+?)(\.git)?/?$")]
    private static partial Regex GitHubUrl();
}
