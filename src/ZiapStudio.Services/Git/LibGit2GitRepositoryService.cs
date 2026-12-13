using LibGit2Sharp;
using ZiapStudio.Core.Git;

namespace ZiapStudio.Services.Git;

/// <summary>Accesso in sola lettura a un repository Git locale (nessun fetch/push, nessuna rete).</summary>
public sealed class LibGit2GitRepositoryService : IGitRepositoryService
{
    public GitRepositoryStatus GetStatus(string projectRoot)
    {
        var path = Repository.Discover(projectRoot);
        if (path is null)
        {
            return GitRepositoryStatus.NotARepository;
        }

        using var repository = new Repository(path);
        var changes = new List<GitFileChange>();
        var options = new StatusOptions { IncludeUntracked = true, RecurseUntrackedDirs = true };
        foreach (var entry in repository.RetrieveStatus(options))
        {
            AddChanges(changes, entry);
        }

        var branch = repository.Head;
        var origin = repository.Network.Remotes["origin"];
        return new GitRepositoryStatus(
            true,
            repository.Info.IsHeadDetached ? null : branch.FriendlyName,
            branch.Tip?.Sha,
            origin?.Url,
            branch.TrackingDetails.AheadBy ?? 0,
            branch.TrackingDetails.BehindBy ?? 0,
            changes);
    }

    public IReadOnlyList<GitCommitSummary> GetHistory(string projectRoot, int maxCount = 50)
    {
        var path = Repository.Discover(projectRoot);
        if (path is null || maxCount <= 0)
        {
            return Array.Empty<GitCommitSummary>();
        }

        using var repository = new Repository(path);
        if (repository.Info.IsHeadUnborn)
        {
            return Array.Empty<GitCommitSummary>();
        }

        // Topologico + data: i figli prima dei genitori anche per commit creati nello stesso secondo o dopo un'unione.
        var filter = new CommitFilter { SortBy = CommitSortStrategies.Topological | CommitSortStrategies.Time };
        return repository.Commits.QueryBy(filter)
            .Take(Math.Min(maxCount, 500))
            .Select(c => new GitCommitSummary(c.Sha, c.MessageShort, c.Author.Name, c.Author.When))
            .ToList();
    }

    public IReadOnlyList<GitCommitSummary> GetIncomingHistory(string projectRoot, int maxCount = 50)
    {
        var path = Repository.Discover(projectRoot);
        if (path is null || maxCount <= 0) return Array.Empty<GitCommitSummary>();
        using var repository = new Repository(path);
        if (repository.Info.IsHeadUnborn || repository.Info.IsHeadDetached || repository.Head.TrackedBranch?.Tip is not { } remote)
            return Array.Empty<GitCommitSummary>();
        return repository.Commits.QueryBy(new CommitFilter
        {
            IncludeReachableFrom = remote,
            ExcludeReachableFrom = repository.Head.Tip,
            SortBy = CommitSortStrategies.Topological | CommitSortStrategies.Time,
        }).Take(Math.Min(maxCount, 500))
          .Select(c => new GitCommitSummary(c.Sha, c.MessageShort, c.Author.Name, c.Author.When)).ToList();
    }

    public IReadOnlyList<GitGraphCommit> GetGraph(string projectRoot, int maxCount = 200)
    {
        var path = Repository.Discover(projectRoot);
        if (path is null || maxCount <= 0) return Array.Empty<GitGraphCommit>();
        using var repository = new Repository(path);
        if (repository.Info.IsHeadUnborn) return Array.Empty<GitGraphCommit>();
        var head = repository.Head.Tip;
        var remote = repository.Info.IsHeadDetached ? null : repository.Head.TrackedBranch?.Tip;
        var roots = remote is null ? new[] { head } : new[] { head, remote };

        var incoming = remote is null ? [] : Exclusive(repository, remote, head);
        var outgoing = remote is null ? [] : Exclusive(repository, head, remote);
        var refs = repository.Branches
            .Where(b => b.Tip is not null && !b.FriendlyName.EndsWith("/HEAD", StringComparison.Ordinal))
            .GroupBy(b => b.Tip.Sha)
            .ToDictionary(g => g.Key, g => g.Select(b => b.FriendlyName).Order(StringComparer.Ordinal).ToArray());

        return repository.Commits.QueryBy(new CommitFilter
        {
            IncludeReachableFrom = roots,
            SortBy = CommitSortStrategies.Topological | CommitSortStrategies.Time,
        }).Take(Math.Min(maxCount, 500)).Select(c => new GitGraphCommit(
            c.Sha, c.MessageShort, c.Author.Name, c.Author.When,
            c.Parents.Select(p => p.Sha).ToArray(),
            refs.TryGetValue(c.Sha, out var names) ? names : [],
            c.Sha == head.Sha, incoming.Contains(c.Sha), outgoing.Contains(c.Sha))).ToList();
    }

    private static HashSet<string> Exclusive(Repository repository, Commit from, Commit without) =>
        repository.Commits.QueryBy(new CommitFilter { IncludeReachableFrom = from, ExcludeReachableFrom = without })
            .Take(500).Select(c => c.Sha).ToHashSet(StringComparer.Ordinal);

    public GitFileVersions GetFileVersions(string projectRoot, GitFileChange change)
    {
        var path = Repository.Discover(projectRoot)
            ?? throw new GitOperationException("La cartella non è un repository Git.");
        using var repository = new Repository(path);
        var head = repository.Head.Tip;
        byte[]? FromHead(string file) => head?[file]?.Target is Blob blob ? Read(blob) : null;
        byte[]? FromIndex(string file) =>
            repository.Index[file] is { } entry ? Read(repository.Lookup<Blob>(entry.Id)) : null;

        if (change.IsStaged)
            return new GitFileVersions(FromHead(change.OldPath ?? change.Path), FromIndex(change.Path));

        var full = Path.Combine(repository.Info.WorkingDirectory, change.Path);
        return new GitFileVersions(FromIndex(change.Path), File.Exists(full) ? File.ReadAllBytes(full) : null);
    }

    private static byte[] Read(Blob blob)
    {
        using var content = blob.GetContentStream();
        using var copy = new MemoryStream();
        content.CopyTo(copy);
        return copy.ToArray();
    }

    private static void AddChanges(List<GitFileChange> changes, StatusEntry entry)
    {
        var state = entry.State;
        if (state.HasFlag(FileStatus.Conflicted))
        {
            changes.Add(new GitFileChange(entry.FilePath, GitChangeKind.Conflicted, false));
            return;
        }

        if (state.HasFlag(FileStatus.NewInIndex)) changes.Add(new(entry.FilePath, GitChangeKind.Added, true));
        if (state.HasFlag(FileStatus.ModifiedInIndex)) changes.Add(new(entry.FilePath, GitChangeKind.Modified, true));
        if (state.HasFlag(FileStatus.DeletedFromIndex)) changes.Add(new(entry.FilePath, GitChangeKind.Deleted, true));
        if (state.HasFlag(FileStatus.RenamedInIndex)) changes.Add(new(entry.FilePath, GitChangeKind.Renamed, true, entry.HeadToIndexRenameDetails?.OldFilePath));
        if (state.HasFlag(FileStatus.NewInWorkdir)) changes.Add(new(entry.FilePath, GitChangeKind.Untracked, false));
        if (state.HasFlag(FileStatus.ModifiedInWorkdir)) changes.Add(new(entry.FilePath, GitChangeKind.Modified, false));
        if (state.HasFlag(FileStatus.DeletedFromWorkdir)) changes.Add(new(entry.FilePath, GitChangeKind.Deleted, false));
        if (state.HasFlag(FileStatus.RenamedInWorkdir)) changes.Add(new(entry.FilePath, GitChangeKind.Renamed, false));
    }
}
