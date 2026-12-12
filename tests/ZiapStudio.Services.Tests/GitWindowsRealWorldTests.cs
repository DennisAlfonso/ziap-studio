using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>Cose che succedono davvero su Windows: file bloccati, fine riga diversi, percorsi lunghi, nomi particolari.</summary>
public sealed class GitWindowsRealWorldTests : IDisposable
{
    private readonly GitLab _lab = new(
        (".gitattributes", "* text=auto\n"), ("data/Items.json", "[1]\n"), ("a.txt", "uno\ndue\ntre\n"), ("locked.txt", "v1\n"), ("other.txt", "o1\n"));
    private readonly string _a;
    private readonly string _b;

    public GitWindowsRealWorldTests()
    {
        _a = _lab.Clone("a");
        _b = _lab.Clone("b");
    }

    public void Dispose() => _lab.Dispose();

    [Fact]
    public async Task FileHeldOpenByAnotherProgram_PullFailsCleanlyOrCompletes_NeverLeavesAHalfUpdatedProject()
    {
        _lab.Commit(_a, "A", ("locked.txt", "v2\n"), ("other.txt", "o2\n"));
        _lab.Push(_a);
        var head = GitLab.Head(_b);

        string outcome;
        using (new FileStream(Path.Combine(_b, "locked.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            try
            {
                await _lab.Sync.PullAsync(_b, GitLab.Dev);
                outcome = "completato";
            }
            catch (Exception exception)
            {
                outcome = "errore " + exception.GetType().Name;
            }
        }

        // Dopo il rilascio del file, un nuovo tentativo deve portare il progetto allo stato giusto, qualunque cosa sia successa prima.
        try
        {
            await _lab.Sync.PullAsync(_b, GitLab.Dev);
        }
        catch (GitOperationException)
        {
            // Se resta uno stato sporco lo diciamo con un messaggio: va bene purché il retry non perda nulla.
        }

        var settled = GitLab.Head(_b) == GitLab.Head(_a);
        Assert.True(settled, $"dopo il secondo tentativo il progetto non è allineato (primo tentativo: {outcome}, head iniziale {head[..7]})");
        Assert.Equal("v2", GitLab.Read(_b, "locked.txt").Trim());
        Assert.Equal("o2", GitLab.Read(_b, "other.txt").Trim());
        Assert.True(GitLab.IsClean(_b), $"progetto non pulito dopo il retry (primo tentativo: {outcome})");
    }

    [Fact]
    public async Task DifferentLineEndingSettingsBetweenPeople_DoNotCreatePhantomChanges()
    {
        SetAutoCrlf(_a, "false");
        SetAutoCrlf(_b, "true");
        _lab.Commit(_a, "A", ("a.txt", "UNO\ndue\ntre\n"));
        _lab.Push(_a);

        await _lab.Sync.PullAsync(_b, GitLab.Dev);

        using var repo = new Repository(_b);
        Assert.Empty(repo.RetrieveStatus(new StatusOptions { IncludeUntracked = false }).Where(e => e.State != FileStatus.Unaltered));
        Assert.Empty(new LibGit2GitRepositoryService().GetStatus(_b).Changes);
    }

    [Fact]
    public async Task OneEditsWithCrlf_OtherWithLf_MergeStaysClean()
    {
        SetAutoCrlf(_a, "false");
        SetAutoCrlf(_b, "true");
        _lab.Commit(_a, "A", ("a.txt", "UNO\ndue\ntre\n"));
        _lab.Push(_a);
        File.WriteAllText(Path.Combine(_b, "a.txt"), "uno\r\ndue\r\nTRE\r\n"); // l'editor di B usa CRLF
        _lab.Commit(_b, "B");

        await _lab.Sync.PullAsync(_b, GitLab.Dev);

        Assert.Equal("UNO\ndue\nTRE\n", GitLab.Read(_b, "a.txt"));
        Assert.True(GitLab.IsClean(_b));
    }

    [Fact]
    public async Task LongPaths_SyncWhenTheProjectNameIsLong()
    {
        var deep = string.Join('/', Enumerable.Repeat("cartella-molto-lunga", 7)) + "/file.json"; // ~150 caratteri nel repo
        _lab.Commit(_a, "A", (deep, "{}\n"));
        _lab.Push(_a);

        await _lab.Sync.PullAsync(_b, GitLab.Dev);

        Assert.True(GitLab.Exists(_b, deep));
    }

    [Fact]
    public async Task UnicodeAndSpacesInNames_RoundTripThroughPushAndPull()
    {
        _lab.Commit(_a, "A", ("Immagini/Città diruta (v2) — è già.png", "PNG"), ("日本語/ファイル.json", "{}\n"));
        await _lab.Sync.PushAsync(_a);

        await _lab.Sync.PullAsync(_b, GitLab.Dev);

        Assert.True(GitLab.Exists(_b, "Immagini/Città diruta (v2) — è già.png"));
        Assert.True(GitLab.Exists(_b, "日本語/ファイル.json"));
        Assert.True(GitLab.IsClean(_b));
    }

    [Fact]
    public async Task ReadOnlyFileOnDisk_IsUpdatedByThePull()
    {
        File.SetAttributes(Path.Combine(_b, "other.txt"), FileAttributes.ReadOnly);
        _lab.Commit(_a, "A", ("other.txt", "o2\n"));
        _lab.Push(_a);

        try
        {
            await _lab.Sync.PullAsync(_b, GitLab.Dev);
        }
        finally
        {
            File.SetAttributes(Path.Combine(_b, "other.txt"), FileAttributes.Normal);
        }

        Assert.Equal("o2", GitLab.Read(_b, "other.txt").Trim());
    }

    [Fact]
    public async Task FileDeletedByOtherPerson_WhileIHaveItOpenElsewhere_DoesNotCorruptTheRepository()
    {
        _lab.Commit(_a, "A", ("other.txt", null));
        _lab.Push(_a);

        using (new FileStream(Path.Combine(_b, "other.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { await _lab.Sync.PullAsync(_b, GitLab.Dev); } catch (Exception) { }
        }

        // Il repository resta apribile e coerente; il retry a file rilasciato porta tutto in pari.
        await _lab.Sync.PullAsync(_b, GitLab.Dev);
        Assert.False(GitLab.Exists(_b, "other.txt"));
        Assert.True(GitLab.IsClean(_b));
    }

    private static void SetAutoCrlf(string repoPath, string value)
    {
        using var repo = new Repository(repoPath);
        repo.Config.Set("core.autocrlf", value, ConfigurationLevel.Local);
    }
}
