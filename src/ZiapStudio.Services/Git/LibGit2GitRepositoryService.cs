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
        if (state.HasFlag(FileStatus.RenamedInIndex)) changes.Add(new(entry.FilePath, GitChangeKind.Renamed, true));
        if (state.HasFlag(FileStatus.NewInWorkdir)) changes.Add(new(entry.FilePath, GitChangeKind.Untracked, false));
        if (state.HasFlag(FileStatus.ModifiedInWorkdir)) changes.Add(new(entry.FilePath, GitChangeKind.Modified, false));
        if (state.HasFlag(FileStatus.DeletedFromWorkdir)) changes.Add(new(entry.FilePath, GitChangeKind.Deleted, false));
        if (state.HasFlag(FileStatus.RenamedInWorkdir)) changes.Add(new(entry.FilePath, GitChangeKind.Renamed, false));
    }
}
