using LibGit2Sharp;
using ZiapStudio.Core.Git;

namespace ZiapStudio.Services.Git;

public sealed partial class LibGit2GitSyncService
{
    public async Task<GitRemoteResetPreview> PreviewRemoteResetAsync(
        string projectRoot, CancellationToken cancellationToken = default)
    {
        var slug = await ValidateResetWorkspaceAsync(projectRoot, cancellationToken);
        var grant = await _broker.RequestAccessAsync(slug, GitAccessLevel.Read, cancellationToken);
        return await Task.Run(() =>
        {
            using var repository = Open(projectRoot);
            FetchResetRemote(repository, grant);
            cancellationToken.ThrowIfCancellationRequested();
            EnsureResetWorkspaceClean(repository);
            var branch = RequireTrackedBranch(repository);
            var local = branch.Tip ?? throw new GitOperationException("Il branch locale non ha commit.");
            var remote = branch.TrackedBranch?.Tip ?? throw new GitOperationException("Il branch remoto non è disponibile.");
            var localCommits = repository.Commits.QueryBy(new CommitFilter
            {
                IncludeReachableFrom = local,
                ExcludeReachableFrom = remote,
                SortBy = CommitSortStrategies.Topological | CommitSortStrategies.Time,
            }).ToList();
            if (localCommits.Count == 0)
                throw new GitOperationException("Non ci sono commit locali da scartare. Usa Scarica (pull) per aggiornare il progetto.");
            EnsureNoResetCollisions(repository, local, remote);
            var incoming = repository.Commits.QueryBy(new CommitFilter
            {
                IncludeReachableFrom = remote, ExcludeReachableFrom = local,
            }).Count();
            return new GitRemoteResetPreview(branch.CanonicalName, local.Sha,
                branch.TrackedBranch!.CanonicalName, remote.Sha, localCommits.Count, incoming,
                localCommits.Take(30).Select(c => new GitCommitSummary(c.Sha, c.MessageShort, c.Author.Name, c.Author.When)).ToList());
        }, cancellationToken);
    }

    public async Task<GitRemoteResetResult> ResetToRemoteAsync(
        string projectRoot, GitRemoteResetPreview preview, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var slug = await ValidateResetWorkspaceAsync(projectRoot, cancellationToken);
        var grant = await _broker.RequestAccessAsync(slug, GitAccessLevel.Read, cancellationToken);
        return await Task.Run(() =>
        {
            using var repository = Open(projectRoot);
            FetchResetRemote(repository, grant);
            cancellationToken.ThrowIfCancellationRequested();
            EnsureResetWorkspaceClean(repository);
            var branch = RequireTrackedBranch(repository);
            var local = branch.Tip;
            var tracked = branch.TrackedBranch;
            var remote = tracked?.Tip;
            if (local is null || remote is null || branch.CanonicalName != preview.LocalBranch ||
                local.Sha != preview.LocalSha || tracked!.CanonicalName != preview.RemoteBranch || remote.Sha != preview.RemoteSha)
                throw new GitOperationException("I commit locali o remoti sono cambiati dopo l'anteprima. Nulla è stato scartato: prepara e conferma di nuovo l'allineamento.");
            if (preview.LocalCommitCount <= 0 || local.Sha == remote.Sha)
                throw new GitOperationException("Nessun commit locale da scartare.");
            EnsureNoResetCollisions(repository, local, remote);
            EnsureResetFilesWritable(repository, local, remote);

            // Il branch conserva l'intera storia locale ed è escluso dal normale push del branch corrente.
            var backupName = $"codex/backup-before-remote-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
            repository.CreateBranch(backupName, local);
            try
            {
                repository.Reset(ResetMode.Hard, remote);
            }
            catch (Exception exception) when (exception is LibGit2SharpException or IOException or UnauthorizedAccessException)
            {
                throw new GitOperationException(
                    $"Allineamento interrotto da Windows o Git. I commit locali sono conservati nel branch {backupName}. " +
                    "Non cancellare la cartella del progetto; chiudi gli altri programmi e aggiorna l'elenco.", exception);
            }
            return new GitRemoteResetResult(backupName, local.Sha, remote.Sha);
        }, cancellationToken);
    }

    private Task<string> ValidateResetWorkspaceAsync(string projectRoot, CancellationToken cancellationToken) => Task.Run(() =>
    {
        using var repository = Open(projectRoot);
        GetGitHubRemote(repository, out var slug);
        RequireTrackedBranch(repository);
        EnsureResetWorkspaceClean(repository);
        return slug;
    }, cancellationToken);

    private void FetchResetRemote(Repository repository, GitAccessGrant grant)
    {
        var remote = GetGitHubRemote(repository, out _);
        try
        {
            Commands.Fetch(repository, remote.Name, remote.FetchRefSpecs.Select(r => r.Specification),
                new FetchOptions { CredentialsProvider = Credentials(grant), Prune = true }, null);
        }
        catch (LibGit2SharpException exception)
        {
            throw new GitOperationException("Impossibile verificare il branch remoto. Nessun commit è stato scartato.", exception);
        }
    }

    private static void EnsureResetWorkspaceClean(Repository repository)
    {
        GitIntegrator.EnsureIndexNotLocked(repository);
        if (repository.Info.IsHeadDetached || repository.Info.CurrentOperation != CurrentOperation.None || repository.Index.Conflicts.Any())
            throw new GitOperationException("Torna su un branch e completa prima eventuali operazioni Git in corso. Nulla è stato scartato.");
        if (repository.RetrieveStatus(new StatusOptions { IncludeUntracked = true, RecurseUntrackedDirs = true }).IsDirty)
            throw new GitOperationException("Ci sono file non committati o non tracciati. Salvali in un commit oppure spostali al sicuro prima di usare la versione remota.");
    }

    private static void EnsureNoResetCollisions(Repository repository, Commit local, Commit remote)
    {
        var root = repository.Info.WorkingDirectory;
        foreach (var change in repository.Diff.Compare<TreeChanges>(local.Tree, remote.Tree))
        {
            if (change.Status is not (ChangeKind.Added or ChangeKind.Renamed or ChangeKind.Copied or ChangeKind.TypeChanged)) continue;
            var path = Path.Combine(root, change.Path);
            // Anche i file ignorati da Git meritano protezione dal reset --hard.
            if (repository.Index[change.Path] is null && (File.Exists(path) || Directory.Exists(path)))
                throw new GitOperationException($"Il file in arrivo {change.Path} sostituirebbe un file o una cartella locale. Spostali al sicuro e riprova.");
            var parent = Path.GetDirectoryName(change.Path);
            while (!string.IsNullOrEmpty(parent))
            {
                if (File.Exists(Path.Combine(root, parent)))
                    throw new GitOperationException($"La cartella in arrivo {parent} sostituirebbe un file locale. Spostalo al sicuro e riprova.");
                parent = Path.GetDirectoryName(parent);
            }
        }
    }

    private static void EnsureResetFilesWritable(Repository repository, Commit local, Commit remote)
    {
        foreach (var change in repository.Diff.Compare<TreeChanges>(local.Tree, remote.Tree))
        {
            foreach (var relative in new[] { change.Path, change.OldPath }.Distinct(StringComparer.Ordinal))
            {
                if (relative is null) continue;
                var path = Path.Combine(repository.Info.WorkingDirectory, relative);
                if (!File.Exists(path)) continue;
                if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                    throw new GitOperationException($"Il file {relative} è in sola lettura. Nulla è stato scartato.");
                try
                {
                    using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    throw new GitOperationException($"Chiudi il programma che sta usando {relative}, poi riprova. Nulla è stato scartato.", exception);
                }
            }
        }
    }
}
