using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>Broker finto: registra le richieste e può simulare qualsiasi risposta o errore.</summary>
internal sealed class ScriptedBroker : IGitAccessBroker
{
    public List<(string Repository, GitAccessLevel Level)> Requests { get; } = [];

    public Func<string, GitAccessLevel, Task<GitAccessGrant>>? Handler { get; set; }

    public Task<GitAccessGrant> RequestAccessAsync(
        string repository,
        GitAccessLevel level,
        CancellationToken cancellationToken = default)
    {
        Requests.Add((repository, level));
        return Handler is null
            ? Task.FromResult(new GitAccessGrant("test-token", DateTimeOffset.UtcNow.AddHours(1), repository, level))
            : Handler(repository, level);
    }
}

/// <summary>
/// Laboratorio con un "GitHub" locale (repository bare) e un numero qualsiasi di cloni, per provare i servizi
/// su repository veri. Il resolver di test sostituisce solo la regola sull'host: tutto il resto è codice di produzione.
/// </summary>
internal sealed class GitLab : IDisposable
{
    public static readonly Signature Sig = new("Dev", "dev@zenkaiverse.test", DateTimeOffset.UtcNow);
    public static readonly GitIdentity Dev = new("Dev", "dev@zenkaiverse.test");

    public GitLab(params (string File, string Content)[] seed)
    {
        Root = Path.Combine(Path.GetTempPath(), "ziap-lab-" + Guid.NewGuid().ToString("N"));
        Origin = Path.Combine(Root, "origin.git");
        var seedPath = Path.Combine(Root, "seed");
        Directory.CreateDirectory(seedPath);
        Repository.Init(seedPath);
        using (var repo = new Repository(seedPath))
        {
            foreach (var (file, content) in seed.Length > 0 ? seed : [("README.md", "base\n")])
            {
                WriteFile(seedPath, file, content);
            }

            Commands.Stage(repo, "*");
            repo.Commit("seed", Sig, Sig);
        }

        Repository.Clone(seedPath, Origin, new CloneOptions { IsBare = true });
        Sync = new LibGit2GitSyncService(
            Broker,
            new GitRemoteResolver(
                url => string.Equals(Norm(url), Norm(Origin), StringComparison.OrdinalIgnoreCase) ? "local/proj" : null,
                _ => Origin));
    }

    public string Root { get; }

    public string Origin { get; }

    public ScriptedBroker Broker { get; } = new();

    public LibGit2GitSyncService Sync { get; }

    public string Clone(string name)
    {
        var path = Path.Combine(Root, name);
        Repository.Clone(Origin, path);
        return path;
    }

    /// <summary>Scrive/cancella file (content null = cancella), li mette in staging e crea un commit.</summary>
    public string Commit(string repoPath, string message, params (string File, string? Content)[] changes)
    {
        using var repo = new Repository(repoPath);
        foreach (var (file, content) in changes)
        {
            if (content is null)
            {
                File.Delete(Path.Combine(repoPath, file));
            }
            else
            {
                WriteFile(repoPath, file, content);
            }
        }

        Commands.Stage(repo, "*");
        return repo.Commit(message, Sig, Sig).Sha;
    }

    /// <summary>Push "di servizio" (non passa dal codice sotto test).</summary>
    public void Push(string repoPath)
    {
        using var repo = new Repository(repoPath);
        repo.Network.Push(repo.Network.Remotes["origin"], repo.Head.CanonicalName);
    }

    public void Fetch(string repoPath)
    {
        using var repo = new Repository(repoPath);
        Commands.Fetch(repo, "origin", repo.Network.Remotes["origin"].FetchRefSpecs.Select(r => r.Specification), null, null);
    }

    public string OriginHead()
    {
        using var repo = new Repository(Origin);
        return repo.Head.Tip.Sha;
    }

    public static string Head(string repoPath)
    {
        using var repo = new Repository(repoPath);
        return repo.Head.Tip.Sha;
    }

    public static string Branch(string repoPath)
    {
        using var repo = new Repository(repoPath);
        return repo.Head.FriendlyName;
    }

    public static void WriteFile(string root, string file, string content)
    {
        var full = Path.Combine(root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    /// <summary>Legge normalizzando i fine riga (Git può convertirli con core.autocrlf).</summary>
    public static string Read(string root, string file) =>
        File.ReadAllText(Path.Combine(root, file)).Replace("\r\n", "\n");

    public static bool Exists(string root, string file) => File.Exists(Path.Combine(root, file));

    public static IReadOnlyList<string> Files(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

    public static bool HasConflictMarkers(string root) =>
        Files(root).Any(f =>
        {
            try
            {
                var text = File.ReadAllText(Path.Combine(root, f));
                return text.Contains("<<<<<<< ", StringComparison.Ordinal) && text.Contains(">>>>>>> ", StringComparison.Ordinal);
            }
            catch (IOException)
            {
                return false;
            }
        });

    public static bool IsClean(string repoPath)
    {
        using var repo = new Repository(repoPath);
        return !repo.RetrieveStatus(new StatusOptions { IncludeUntracked = false }).IsDirty &&
               !repo.Index.Conflicts.Any();
    }

    private static string Norm(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
            // pulizia best-effort dei temporanei
        }
    }
}
