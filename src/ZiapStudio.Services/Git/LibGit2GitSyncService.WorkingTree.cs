using System.Text;
using LibGit2Sharp;
using ZiapStudio.Core.Git;

namespace ZiapStudio.Services.Git;

/// <summary>Operazioni sui singoli file e correzione dell'ultimo commit non pubblicato.</summary>
public sealed partial class LibGit2GitSyncService
{
    public void Stage(string projectRoot, IReadOnlyList<string> paths)
    {
        using var repository = OpenForFiles(projectRoot, paths);
        foreach (var path in paths)
        {
            Commands.Stage(repository, path, new StageOptions { ExplicitPathsOptions = new ExplicitPathsOptions() });
        }
    }

    public void Unstage(string projectRoot, IReadOnlyList<string> paths)
    {
        using var repository = OpenForFiles(projectRoot, paths);
        foreach (var path in paths)
        {
            Commands.Unstage(repository, path, new ExplicitPathsOptions());
        }
    }

    public void Discard(string projectRoot, IReadOnlyList<string> paths, Action<string> removeUntracked)
    {
        ArgumentNullException.ThrowIfNull(removeUntracked);
        using var repository = OpenForFiles(projectRoot, paths);
        foreach (var path in paths)
        {
            var state = repository.RetrieveStatus(path);
            var full = Path.GetFullPath(Path.Combine(repository.Info.WorkingDirectory, path));
            if (state.HasFlag(FileStatus.Conflicted))
                throw new GitOperationException("Il file ha un conflitto: risolvilo prima di annullare le modifiche.");

            if (state.HasFlag(FileStatus.NewInWorkdir))
            {
                if (File.Exists(full)) removeUntracked(full);
                continue;
            }

            // Si torna alla versione preparata (o a quella dell'ultimo commit), con i filtri di Git sugli a capo.
            if (repository.Index[path] is not { } entry) continue;
            var blob = repository.Lookup<Blob>(entry.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            using (var content = blob.GetContentStream(new FilteringOptions(path)))
            using (var file = File.Create(full))
            {
                content.CopyTo(file);
            }

            RefreshIndexEntry(repository, path, blob, entry.Mode);
        }
    }

    /// <summary>
    /// Aggiorna nell'indice le informazioni sul file appena riscritto: con gli a capo di Windows la
    /// dimensione sul disco cambia e libgit2, senza questo, lo darebbe ancora per modificato.
    /// </summary>
    private static void RefreshIndexEntry(Repository repository, string path, Blob blob, Mode mode)
    {
        Commands.Stage(repository, path, new StageOptions { ExplicitPathsOptions = new ExplicitPathsOptions() });
        // Il contenuto preparato non deve cambiare, nemmeno se i filtri lo normalizzerebbero.
        if (repository.Index[path]?.Id != blob.Id)
        {
            repository.Index.Add(blob, path, mode);
            repository.Index.Write();
        }
    }

    public void Ignore(string projectRoot, string path)
    {
        using var repository = OpenForFiles(projectRoot, [path]);
        if (!repository.RetrieveStatus(path).HasFlag(FileStatus.NewInWorkdir))
            throw new GitOperationException(".gitignore vale solo per i file non ancora tracciati da Git.");

        var ignore = Path.Combine(repository.Info.WorkingDirectory, ".gitignore");
        var existing = File.Exists(ignore) ? File.ReadAllText(ignore) : string.Empty;
        var newLine = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var rule = new StringBuilder("/");
        foreach (var character in path.Replace('\\', '/'))
        {
            if (character is '*' or '?' or '[' or ']' or '\\') rule.Append('\\');
            rule.Append(character);
        }

        var prefix = existing.Length == 0 || existing.EndsWith('\n') ? string.Empty : newLine;
        File.AppendAllText(ignore, prefix + rule + newLine);
    }

    public string CommitStaged(string projectRoot, string message, GitIdentity identity)
    {
        if (string.IsNullOrWhiteSpace(message))
            throw new GitOperationException("Scrivi un messaggio di commit.");

        using var repository = Open(projectRoot);
        EnsureCommittable(repository);
        var signature = ToSignature(identity);
        var staged = repository.Head.Tip is { } tip
            ? repository.Diff.Compare<TreeChanges>(tip.Tree, DiffTargets.Index).Count
            : repository.Index.Count;
        if (staged == 0)
            throw new GitOperationException("Nessun file preparato per il commit.");
        return repository.Commit(message.Trim(), signature, signature).Sha;
    }

    public async Task<string> AmendAsync(string projectRoot, string expectedHeadSha, string? message,
        GitIdentity identity, bool includeAll, CancellationToken cancellationToken = default)
    {
        var signature = ToSignature(identity);
        var slug = ResolveSlug(projectRoot, requireTrackedBranch: true);
        var grant = await _broker.RequestAccessAsync(slug, GitAccessLevel.Read, cancellationToken);
        return await Task.Run(() =>
        {
            using var repository = Open(projectRoot);
            var tip = RequireUnpublishedHead(repository, grant, expectedHeadSha);
            EnsureCommittable(repository);
            var originalIndex = repository.Index.WriteToTree();
            var done = false;
            try
            {
                if (includeAll) Commands.Stage(repository, "*");
                var text = string.IsNullOrWhiteSpace(message) ? tip.Message : message.Trim();
                var sha = repository.Commit(text, tip.Author, signature,
                    new CommitOptions { AmendPreviousCommit = true }).Sha;
                done = true;
                return sha;
            }
            catch (EmptyCommitException exception)
            {
                throw new GitOperationException(
                    "Dopo la modifica il commit resterebbe vuoto. Usa \"Annulla ultimo commit\".", exception);
            }
            finally
            {
                if (!done)
                {
                    repository.Index.Replace(originalIndex);
                    repository.Index.Write();
                }
            }
        }, cancellationToken);
    }

    /// <summary>Verifica su tutti i branch di origin che HEAD non sia già pubblicato.</summary>
    private Commit RequireUnpublishedHead(Repository repository, GitAccessGrant grant, string expectedHeadSha)
    {
        // Controlla tutti i branch di origin, anche con clone configurato per un solo branch.
        Commands.Fetch(repository, GetGitHubRemote(repository, out _).Name,
            ["+refs/heads/*:refs/remotes/origin/*"],
            new FetchOptions { CredentialsProvider = Credentials(grant), Prune = true }, null);
        var branch = RequireTrackedBranch(repository);
        var tip = branch.Tip;
        if (tip is null || tip.Sha != expectedHeadSha)
            throw new GitOperationException("L'ultimo commit è cambiato. Aggiorna l'elenco e riprova.");
        if (repository.Info.CurrentOperation != CurrentOperation.None)
            throw new GitOperationException("Completa prima l'operazione Git in corso.");
        if (tip.Parents.Count() > 1)
            throw new GitOperationException("Un commit di unione (merge) non può essere modificato dall'app.");
        if (repository.Branches.Where(b => b.CanonicalName.StartsWith("refs/remotes/origin/", StringComparison.Ordinal) && b.Tip is not null)
            .Any(b => repository.ObjectDatabase.CalculateHistoryDivergence(tip, b.Tip).AheadBy == 0))
            throw new GitOperationException("Il commit è già stato inviato: non può essere modificato. Crea un nuovo commit.");
        return tip;
    }

    private static void EnsureCommittable(Repository repository)
    {
        GitIntegrator.EnsureIndexNotLocked(repository);
        if (repository.Info.IsHeadDetached)
            throw new GitOperationException(
                "Il progetto non è su un branch (HEAD staccato): un commit fatto qui si perderebbe. Torna su main e riprova.");
        if (repository.Index.Conflicts.Any())
            throw new GitOperationException("Risolvi prima i conflitti.");
    }

    private static Repository OpenForFiles(string projectRoot, IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0 || paths.Any(path =>
                string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(':') ||
                path.Split('/', '\\').Any(segment => segment is ".." or "." or "")))
            throw new GitOperationException("Percorso del file non valido.");

        var repository = Open(projectRoot);
        try
        {
            GitIntegrator.EnsureIndexNotLocked(repository);
            return repository;
        }
        catch
        {
            repository.Dispose();
            throw;
        }
    }
}
