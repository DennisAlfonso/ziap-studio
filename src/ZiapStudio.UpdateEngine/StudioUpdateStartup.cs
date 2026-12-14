using System.Diagnostics;

namespace ZiapStudio.Services.Updates;

/// <summary>The new UI stays disabled until the updater commits its successful startup.</summary>
public sealed class StudioUpdateStartup
{
    private readonly StudioUpdateJob _job;
    private StudioUpdateStartup(StudioUpdateJob job) => _job = job;

    public static StudioUpdateStartup? Read(string[] arguments, string directory, string version, int build)
    {
        var index = Array.IndexOf(arguments, "--ziap-update-job");
        if (index < 0) return null;
        var tokenIndex = Array.IndexOf(arguments, "--ziap-update-token");
        if (index + 1 >= arguments.Length || tokenIndex < 0 || tokenIndex + 1 >= arguments.Length)
            throw new StudioUpdateException("Conferma di avvio aggiornamento incompleta.");
        var job = StudioUpdateTransaction.ReadJob(arguments[index + 1]);
        var release = StudioReleaseTrust.Default.Verify(job.Release);
        if (!string.Equals(Path.GetFullPath(directory), Path.GetFullPath(job.InstallDirectory), StringComparison.OrdinalIgnoreCase) ||
            job.Token != arguments[tokenIndex + 1] || release.Version != version || release.Build != build ||
            StudioUpdateTransaction.ReadJournal(job)?.Phase != "AwaitingStartup")
            throw new StudioUpdateException("La versione avviata non corrisponde all'aggiornamento atteso.");
        return new(job);
    }

    public async Task ConfirmAsync(CancellationToken cancellationToken = default)
    {
        File.WriteAllText(Path.Combine(StudioUpdateTransaction.JobDirectory(_job), "healthy"), _job.Token);
        var until = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < until)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (StudioUpdateTransaction.ReadJournal(_job)?.Phase == "Complete") return;
            await Task.Delay(100, cancellationToken);
        }
        throw new StudioUpdateException("L'updater non ha confermato il completamento. Il backup è stato conservato.");
    }

    public static bool StartRecoveryIfNeeded(string directory)
    {
        var root = Path.Combine(directory, StudioUpdateFiles.StateDirectoryName);
        if (!Directory.Exists(root)) return false;
        StudioUpdateFiles.RejectLinks(root);
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _)) continue;
            StudioUpdateFiles.RejectLinks(folder);
            var path = Path.Combine(folder, "job.json");
            if (!File.Exists(path)) continue;
            var job = StudioUpdateTransaction.ReadJob(path);
            var journal = StudioUpdateTransaction.ReadJournal(job);
            if (journal?.Phase is not ("Applying" or "AwaitingStartup" or "RecoveryFailed")) continue;
            if (HelperIsAlive(job)) throw new StudioUpdateException("Aggiornamento di Studio in corso. Attendi il riavvio automatico.");
            var runner = Path.Combine(StudioUpdateHost.RunnerDirectory(job), "ZiapStudio.Updater.exe");
            if (!File.Exists(runner)) throw new StudioUpdateException("Ripristino necessario. Esegui l'updater conservato con il backup in " + Path.GetDirectoryName(path));
            var start = new ProcessStartInfo(runner) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(runner)! };
            start.ArgumentList.Add("--recover"); start.ArgumentList.Add(path); start.ArgumentList.Add(job.Token);
            using var process = Process.Start(start) ?? throw new StudioUpdateException("Impossibile avviare il ripristino.");
            return true;
        }
        return false;
    }

    public static bool HelperIsAlive(StudioUpdateJob job)
    {
        try
        {
            var values = File.ReadAllText(Path.Combine(StudioUpdateTransaction.JobDirectory(job), "helper.pid")).Split('|');
            using var process = Process.GetProcessById(int.Parse(values[0], System.Globalization.CultureInfo.InvariantCulture));
            return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == long.Parse(values[1], System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is IOException or ArgumentException or FormatException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }
}
