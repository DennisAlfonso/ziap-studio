using System.Text.RegularExpressions;
using LibGit2Sharp;
using LibGit2Sharp.Handlers;
using ZiapStudio.Core.Git;

namespace ZiapStudio.Services.Git;

/// <summary>
/// Commit, annullamento locale, fetch, pull, merge e push. Il token del broker viene usato solo
/// verso github.com, vive solo per la durata dell'operazione e non viene scritto nella config.
/// </summary>
public sealed partial class LibGit2GitSyncService : IGitSyncService
{
    private const string RemoteName = "origin";
    private readonly IGitAccessBroker _broker;
    private readonly GitRemoteResolver _remotes;

    public LibGit2GitSyncService(IGitAccessBroker broker)
        : this(broker, GitRemoteResolver.GitHub)
    {
    }

    internal LibGit2GitSyncService(IGitAccessBroker broker, GitRemoteResolver remotes)
    {
        _broker = broker ?? throw new ArgumentNullException(nameof(broker));
        _remotes = remotes ?? throw new ArgumentNullException(nameof(remotes));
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

        GitAccessGrant grant;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            grant = await _broker.RequestAccessAsync(
                $"{match.Groups["owner"].Value}/{name}", GitAccessLevel.Read, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            // Nessun download iniziato: si toglie solo la cartella creata da noi (vuota).
            if (createdByUs)
            {
                TryDeleteDirectory(target);
            }

            throw;
        }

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
                    _remotes.CloneUrl($"{match.Groups["owner"].Value}/{name}"),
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
        GitIntegrator.EnsureIndexNotLocked(repository);
        if (repository.Info.IsHeadDetached)
        {
            throw new GitOperationException(
                "Il progetto non è su un branch (HEAD staccato): un commit fatto qui si perderebbe. Torna su main e riprova.");
        }

        if (repository.Index.Conflicts.Any())
        {
            throw new GitOperationException("Risolvi prima i conflitti.");
        }

        // Tutte le verifiche precedono le modifiche all'indice.
        var signature = ToSignature(identity);
        if (paths is not null && (paths.Count == 0 || paths.Any(path =>
                string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) ||
                path.Split('/', '\\').Any(segment => segment is ".." or "." or "") ||
                path.IndexOfAny(['*', '?', ':']) >= 0)))
        {
            throw new GitOperationException("Seleziona almeno un file con un percorso valido, senza cartelle o caratteri jolly.");
        }

        var originalIndex = repository.Index.WriteToTree();
        var selected = paths is null ? null : new HashSet<string>(paths.Select(p => p.Replace('\\', '/')), StringComparer.Ordinal);
        var excluded = selected is null ? [] : repository.Diff.Compare<TreeChanges>(repository.Head.Tip?.Tree, originalIndex)
            .Select(change => change.Path).Where(path => !selected.Contains(path)).ToList();
        Commit? committed = null;
        try
        {
            if (paths is null)
            {
                Commands.Stage(repository, "*");
            }
            else
            {
                // Prepara un indice con solo i file scelti; lo staging escluso sarà ripristinato.
                foreach (var path in excluded)
                {
                    Commands.Unstage(repository, path, new ExplicitPathsOptions());
                }

                foreach (var path in selected!)
                {
                    if (Directory.Exists(Path.Combine(repository.Info.WorkingDirectory, path)))
                        throw new GitOperationException("Seleziona i singoli file, non una cartella.");
                    Commands.Stage(repository, path, new StageOptions { ExplicitPathsOptions = new ExplicitPathsOptions() });
                }
            }

            var staged = repository.Head.Tip is { } tip
                ? repository.Diff.Compare<TreeChanges>(tip.Tree, DiffTargets.Index).Count
                : repository.Index.Count;
            if (staged == 0)
                throw new GitOperationException("Nessuna modifica da committare.");

            committed = repository.Commit(message.Trim(), signature, signature);
            return committed.Sha;
        }
        finally
        {
            if (committed is null)
            {
                repository.Index.Replace(originalIndex);
            }
            else if (selected is not null)
            {
                // Un commit parziale non deve alterare lo staging degli altri file.
                repository.Index.Replace(originalIndex);
                repository.Index.Replace(committed, selected, new ExplicitPathsOptions());
            }
            repository.Index.Write();
        }
    }

    public async Task<IReadOnlyList<string>> FetchAsync(string projectRoot, CancellationToken cancellationToken = default)
    {
        var slug = ResolveSlug(projectRoot, requireTrackedBranch: false);
        var grant = await _broker.RequestAccessAsync(slug, GitAccessLevel.Read, cancellationToken);
        List<(string Name, string? Slug)> others;
        using (var repository = Open(projectRoot))
        {
            others = repository.Network.Remotes.Where(r => r.Name != RemoteName)
                .Select(r => (r.Name, _remotes.SlugFromUrl(r.Url))).ToList();
        }

        await Task.Run(() =>
        {
            using var repository = Open(projectRoot);
            FetchInternal(repository, GetGitHubRemote(repository, out _), grant);
        }, cancellationToken);

        // Gli altri remoti sono facoltativi: il token va solo a GitHub e un errore non annulla il controllo di origin.
        var skipped = new List<string>();
        foreach (var (name, otherSlug) in others)
        {
            if (otherSlug is null) { skipped.Add(name); continue; }
            try
            {
                var otherGrant = await _broker.RequestAccessAsync(otherSlug, GitAccessLevel.Read, cancellationToken);
                await Task.Run(() =>
                {
                    using var repository = Open(projectRoot);
                    FetchInternal(repository, repository.Network.Remotes[name], otherGrant);
                }, cancellationToken);
            }
            catch (Exception exception) when (exception is GitOperationException or GitAccessDeniedException or HttpRequestException)
            {
                skipped.Add(name);
            }
        }

        return skipped;
    }

    public async Task<GitPullOutcome> PullAsync(
        string projectRoot,
        GitIdentity identity,
        CancellationToken cancellationToken = default)
        => await PullFromRemoteAsync(projectRoot, identity, allowMerge: true, cancellationToken);

    public Task<GitPullOutcome> PullFastForwardAsync(
        string projectRoot, GitIdentity identity, CancellationToken cancellationToken = default) =>
        PullFromRemoteAsync(projectRoot, identity, allowMerge: false, cancellationToken);

    private async Task<GitPullOutcome> PullFromRemoteAsync(
        string projectRoot, GitIdentity identity, bool allowMerge, CancellationToken cancellationToken)
    {
        var signature = ToSignature(identity);
        var slug = ResolveSlug(projectRoot, requireTrackedBranch: true);
        var grant = await _broker.RequestAccessAsync(slug, GitAccessLevel.Read, cancellationToken);
        return await Task.Run(() =>
        {
            using var repository = Open(projectRoot);
            FetchInternal(repository, GetGitHubRemote(repository, out _), grant);
            return GitIntegrator.Integrate(repository, signature, allowMerge);
        }, cancellationToken);
    }

    public Task<GitPullOutcome> MergeAsync(
        string projectRoot, GitIdentity identity, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        using var repository = Open(projectRoot);
        RequireTrackedBranch(repository);
        return GitIntegrator.Integrate(repository, ToSignature(identity));
    }, cancellationToken);

    public async Task<string> UndoLastCommitAsync(
        string projectRoot, string expectedHeadSha, CancellationToken cancellationToken = default)
    {
        var slug = ResolveSlug(projectRoot, requireTrackedBranch: true);
        var grant = await _broker.RequestAccessAsync(slug, GitAccessLevel.Read, cancellationToken);
        return await Task.Run(() =>
        {
            using var repository = Open(projectRoot);
            // Controlla tutti i branch di origin, anche con clone configurato per un solo branch.
            Commands.Fetch(repository, GetGitHubRemote(repository, out _).Name,
                ["+refs/heads/*:refs/remotes/origin/*"],
                new FetchOptions { CredentialsProvider = Credentials(grant), Prune = true }, null);
            cancellationToken.ThrowIfCancellationRequested();
            GitIntegrator.EnsureIndexNotLocked(repository);
            var branch = RequireTrackedBranch(repository);
            var tip = branch.Tip;
            if (tip is null || tip.Sha != expectedHeadSha)
                throw new GitOperationException("L'ultimo commit è cambiato. Aggiorna l'elenco e riprova.");
            if (repository.Info.CurrentOperation != CurrentOperation.None || repository.Index.Conflicts.Any())
                throw new GitOperationException("Completa prima l'operazione Git in corso o risolvi i conflitti.");
            if (tip.Parents.Count() != 1)
                throw new GitOperationException("Si può annullare solo un commit normale, successivo al primo commit; i merge richiedono una verifica manuale.");
            if (branch.TrackedBranch?.Tip is not { } remoteTip ||
                repository.ObjectDatabase.FindMergeBase(tip, remoteTip) is null)
                throw new GitOperationException("Impossibile verificare il branch remoto. Nessun commit è stato annullato.");
            if (repository.Branches.Where(b => b.CanonicalName.StartsWith("refs/remotes/origin/", StringComparison.Ordinal) && b.Tip is not null)
                .Any(b => repository.ObjectDatabase.CalculateHistoryDivergence(tip, b.Tip).AheadBy == 0))
                throw new GitOperationException("Il commit è già pubblicato su origin: non può essere cancellato dall'app. Usa un commit di revert per annullarne gli effetti.");

            // Soft reset: nessuna scrittura ai file o all'indice, anche con lavoro pendente.
            repository.Reset(ResetMode.Soft, tip.Parents.Single());
            return tip.Message.TrimEnd();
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
                    "Il remoto ha commit che non hai. Esegui prima Scarica (pull) e, se necessario, Unisci (merge); poi riprova l'invio.");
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

    private string ResolveSlug(string projectRoot, bool requireTrackedBranch)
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
    internal static CredentialsHandler Credentials(GitAccessGrant grant)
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

    private Remote GetGitHubRemote(Repository repository, out string slug)
    {
        var remote = repository.Network.Remotes[RemoteName]
            ?? throw new GitOperationException("Il repository non ha un remote 'origin'.");
        // Mai inviare il token a host diversi da quelli ammessi (in produzione solo github.com).
        slug = _remotes.SlugFromUrl(remote.Url)
            ?? throw new GitOperationException("Il remote 'origin' non è un repository GitHub HTTPS.");
        return remote;
    }

    private static Branch RequireTrackedBranch(Repository repository)
    {
        var head = repository.Head;
        if (!head.IsCurrentRepositoryHead || head.IsRemote)
        {
            throw new GitOperationException("Nessun branch attivo (HEAD detached).");
        }

        if (!head.IsTracking)
            throw new GitOperationException("Il branch corrente non traccia un branch remoto.");
        if (head.RemoteName != RemoteName)
            throw new GitOperationException("Il branch corrente deve tracciare un branch del remote origin.");
        return head;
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

    [GeneratedRegex(@"^(?<owner>[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99})/(?<repo>[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99})\z")]
    private static partial Regex RepositorySlug();
}
