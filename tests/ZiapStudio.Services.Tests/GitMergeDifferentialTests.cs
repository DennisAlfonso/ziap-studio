using System.Diagnostics;
using System.Text;
using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>
/// Test differenziale: stesse modifiche casuali di due persone, risolte dal nostro codice e dal `git` ufficiale.
/// Se Git unisce senza conflitti, anche noi dobbiamo ottenere lo stesso identico contenuto (stesso hash dell'albero);
/// se Git trova un conflitto, noi dobbiamo fermarci senza cambiare nulla. I semi sono fissi: ogni fallimento è riproducibile.
/// </summary>
public sealed class GitMergeDifferentialTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly bool GitAvailable = TryGit(Path.GetTempPath(), "--version").Exit == 0;

    /// <summary>40 semi di serie; ZIAP_FUZZ_SEEDS=300 per una passata più lunga.</summary>
    public static IEnumerable<object[]> Seeds() =>
        Enumerable.Range(1, int.TryParse(Environment.GetEnvironmentVariable("ZIAP_FUZZ_SEEDS"), out var n) ? n : 40)
            .Select(i => new object[] { i });

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task OurMerge_MatchesOfficialGit_OnRandomEditsByTwoPeople(int seed)
    {
        if (!GitAvailable)
        {
            return; // senza git installato il confronto non è possibile
        }

        var random = new Random(seed);
        var baseFiles = Enumerable.Range(0, 6)
            .Select(i => ($"data/file{i}.txt", string.Join("\n", Enumerable.Range(0, 40).Select(l => $"f{i} riga {l}")) + "\n"))
            .Append(("bin/pic.bin", "BIN\0" + seed))
            .ToArray();
        using var lab = new GitLab(baseFiles);
        var a = lab.Clone("a");
        var b = lab.Clone("b");
        var log = new StringBuilder($"seed {seed}\n");

        ApplyRandomCommits(lab, a, "A", random, log);
        lab.Push(a);
        ApplyRandomCommits(lab, b, "B", random, log);

        // Oracolo: copia di B su cui lavora il git ufficiale.
        var oracle = Path.Combine(lab.Root, "oracle");
        CopyDirectory(b, oracle);
        var fetch = RunGit(oracle, "fetch", "origin");
        Assert.True(fetch.Exit == 0, $"git fetch origin: exit {fetch.Exit}\nstdout/stderr:\n{fetch.Output}");
        var branch = GitLab.Branch(b);
        var gitMerge = RunGit(oracle, "-c", "user.name=Oracle", "-c", "user.email=o@z.test", "merge", "--no-edit", "origin/" + branch);
        var gitClean = gitMerge.Exit == 0;
        string? oracleTree = gitClean ? RunGit(oracle, "rev-parse", "HEAD^{tree}").Output.Trim() : null;

        var headBefore = GitLab.Head(b);
        Exception? ours = null;
        GitPullOutcome outcome = default;
        try
        {
            outcome = await lab.Sync.PullAsync(b, GitLab.Dev);
        }
        catch (Exception exception)
        {
            ours = exception;
        }

        var context = log + $"git: {(gitClean ? "unione pulita" : "conflitto")}; nostro: {(ours is null ? outcome.ToString() : ours.GetType().Name + " " + ours.Message)}\n{gitMerge.Output}";

        output.WriteLine($"ESITO seed {seed}: git={(gitClean ? "pulito" : "conflitto")} noi={(ours is null ? outcome.ToString() : "fermato")}");
        if (gitClean)
        {
            Assert.True(ours is null, "Git unisce, noi no.\n" + context);
            using var repo = new Repository(b);
            Assert.Equal(oracleTree, repo.Head.Tip.Tree.Sha);
            Assert.True(GitLab.IsClean(b), "progetto non pulito dopo l'unione\n" + context);
            Assert.False(GitLab.HasConflictMarkers(b), context);
            Assert.False(repo.Index.Conflicts.Any(), context);
            // nessuna perdita: lo stato dopo l'unione contiene la storia di entrambi
            Assert.True(repo.ObjectDatabase.FindMergeBase(repo.Head.Tip, repo.Branches["origin/" + branch].Tip)?.Sha == repo.Branches["origin/" + branch].Tip.Sha,
                "la punta del remoto non è antenata del risultato\n" + context);
        }
        else
        {
            var exception = Assert.IsType<GitOperationException>(ours ?? new InvalidOperationException("nessun errore\n" + context));
            Assert.Equal(headBefore, GitLab.Head(b));
            Assert.True(GitLab.IsClean(b), context);
            Assert.False(GitLab.HasConflictMarkers(b), context);
            Assert.False(string.IsNullOrWhiteSpace(exception.Message));
        }
    }

    private static void ApplyRandomCommits(GitLab lab, string repoPath, string who, Random random, StringBuilder log)
    {
        var commits = random.Next(1, 4);
        for (var c = 0; c < commits; c++)
        {
            var ops = random.Next(1, 4);
            var changes = new List<(string, string?)>();
            for (var o = 0; o < ops; o++)
            {
                var file = $"data/file{random.Next(0, 6)}.txt";
                var path = Path.Combine(repoPath, file);
                switch (random.Next(0, 6))
                {
                    case 0 or 1 when File.Exists(path): // modifica una riga
                    {
                        var lines = File.ReadAllText(path).Replace("\r\n", "\n").Split('\n').ToList();
                        var line = random.Next(0, Math.Max(1, lines.Count - 1));
                        lines[line] = $"{who} modifica {random.Next(0, 3)}";
                        changes.Add((file, string.Join("\n", lines)));
                        log.AppendLine($"{who}: modifica {file}:{line}");
                        break;
                    }
                    case 2 when File.Exists(path): // aggiunge righe in coda
                        changes.Add((file, File.ReadAllText(path).Replace("\r\n", "\n") + $"{who} coda {random.Next(0, 2)}\n"));
                        log.AppendLine($"{who}: coda {file}");
                        break;
                    case 3 when File.Exists(path): // cancella il file
                        changes.Add((file, null));
                        log.AppendLine($"{who}: cancella {file}");
                        break;
                    case 4: // nuovo file (anche con lo stesso nome dell'altro)
                    {
                        var name = $"nuovi/n{random.Next(0, 3)}.txt";
                        changes.Add((name, $"{who} nuovo {random.Next(0, 2)}\n"));
                        log.AppendLine($"{who}: nuovo {name}");
                        break;
                    }
                    case 5 when File.Exists(path): // rinomina
                    {
                        var text = File.ReadAllText(path).Replace("\r\n", "\n");
                        var target = $"data/rinominato{random.Next(0, 3)}.txt";
                        changes.Add((file, null));
                        changes.Add((target, text));
                        log.AppendLine($"{who}: rinomina {file} -> {target}");
                        break;
                    }
                    default:
                        log.AppendLine($"{who}: (niente)");
                        break;
                }
            }

            try
            {
                lab.Commit(repoPath, $"{who} {c}", changes.DistinctBy(x => x.Item1, StringComparer.Ordinal).ToArray());
            }
            catch (EmptyCommitException)
            {
                // nessun cambiamento effettivo: va bene, si passa al commit successivo
            }
        }
    }

    private static (int Exit, string Output) TryGit(string dir, params string[] args)
    {
        try
        {
            return RunGit(dir, args);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (-1, "");
        }
    }

    private static (int Exit, string Output) RunGit(string dir, params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
        }

        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)), overwrite: true);
        }
    }
}
