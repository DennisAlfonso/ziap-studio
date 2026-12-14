using System.Diagnostics;
using System.Security.Cryptography;

namespace ZiapStudio.Services.Updates;

/// <summary>Prepares a self-contained helper outside the installation and waits for its readiness.</summary>
public static class StudioUpdateHost
{
    public static string RunnerDirectory(StudioUpdateJob job) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Zenkaiverse", "ZIAP Studio", "updater-runs", job.Id);

    public static async Task<PreparedStudioUpdate> PrepareAsync(string executable, string packagePath, string rid,
        StudioBuildManifest expected, StudioSignedManifest signed, CancellationToken cancellationToken)
    {
        StudioReleaseTrust.Default.Verify(signed, expected);
        var target = Path.GetDirectoryName(Path.GetFullPath(executable))!;
        StudioUpdateFiles.RejectLinks(target);
        if (Path.GetFileName(executable) != "ZiapStudio.exe" || !File.Exists(executable))
            throw new StudioUpdateException("Avvia ZiapStudio.exe dalla cartella da aggiornare.");
        var source = Path.Combine(target, "Updater");
        if (!File.Exists(Path.Combine(source, "ZiapStudio.Updater.exe")))
            throw new StudioUpdateException("Updater non presente. Installa manualmente il pacchetto completo di Studio.");
        // A durable probe also catches directories where create is allowed but replace/delete is denied.
        var probe = Path.Combine(target, ".ziap-update-probe-" + Guid.NewGuid().ToString("N"));
        try { File.WriteAllText(probe, "1"); File.WriteAllText(probe + ".new", "2"); File.Move(probe + ".new", probe, true); }
        catch (UnauthorizedAccessException e) { throw new StudioUpdateException("La cartella di Studio non è modificabile. Sposta l'app in una cartella scrivibile o riaprila con i permessi necessari.", e); }
        finally { File.Delete(probe); File.Delete(probe + ".new"); }
        using var parent = Process.GetCurrentProcess();
        var job = new StudioUpdateJob(1, Guid.NewGuid().ToString("N"), target, parent.Id, parent.StartTime.ToUniversalTime().Ticks,
            Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), rid, signed);
        var jobDirectory = StudioUpdateTransaction.JobDirectory(job);
        Directory.CreateDirectory(jobDirectory);
        var prepared = new PreparedStudioUpdate(job);
        try
        {
            StudioUpdateFiles.WriteJson(Path.Combine(jobDirectory, "job.json"), job, StudioUpdateJsonContext.Default.StudioUpdateJob);
            await using (var input = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            await using (var output = new FileStream(Path.Combine(jobDirectory, "package.zip"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await input.CopyToAsync(output, cancellationToken);
            var runner = RunnerDirectory(job);
            Directory.CreateDirectory(runner);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                StudioUpdateFiles.RejectLinks(file);
                var destination = StudioUpdateFiles.Under(runner, Path.GetRelativePath(source, file));
                StudioUpdateFiles.CopyDurable(file, destination);
            }
            prepared.Start();
            await prepared.WaitForReadyAsync(cancellationToken);
            return prepared;
        }
        catch { prepared.Dispose(); throw; }
    }
}

public sealed class PreparedStudioUpdate(StudioUpdateJob job) : IDisposable
{
    private Process? _helper;
    private bool _committed;
    public StudioUpdateJob Job => job;
    public string DirectoryPath => StudioUpdateTransaction.JobDirectory(job);

    internal void Start()
    {
        var start = new ProcessStartInfo(Path.Combine(StudioUpdateHost.RunnerDirectory(job), "ZiapStudio.Updater.exe"))
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = StudioUpdateHost.RunnerDirectory(job) };
        start.ArgumentList.Add("--apply");
        start.ArgumentList.Add(Path.Combine(DirectoryPath, "job.json"));
        start.ArgumentList.Add(job.Token);
        _helper = Process.Start(start) ?? throw new StudioUpdateException("Impossibile avviare l'updater.");
    }

    internal async Task WaitForReadyAsync(CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow.AddMinutes(3);
        while (DateTime.UtcNow < until)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = Path.Combine(DirectoryPath, "error.txt");
            if (File.Exists(error)) throw new StudioUpdateException(await File.ReadAllTextAsync(error, cancellationToken));
            if (_helper?.HasExited == true) throw new StudioUpdateException("L'updater si è chiuso prima di completare la preparazione.");
            if (File.Exists(Path.Combine(DirectoryPath, "ready")) && await File.ReadAllTextAsync(Path.Combine(DirectoryPath, "ready"), cancellationToken) == job.Token) return;
            await Task.Delay(150, cancellationToken);
        }
        throw new StudioUpdateException("L'updater non ha completato la preparazione in tempo. Studio rimane aperto.");
    }

    public void CommitShutdown()
    {
        if (_helper?.HasExited != false) throw new StudioUpdateException("L'updater non è più disponibile. Riprova l'installazione.");
        File.WriteAllText(Path.Combine(DirectoryPath, "armed"), job.Token);
        _committed = true;
    }

    public void AbortShutdown()
    {
        _committed = false;
        Dispose();
    }

    public void Dispose()
    {
        if (!_committed)
        {
            File.WriteAllText(Path.Combine(DirectoryPath, "cancelled"), job.Token);
            File.Delete(Path.Combine(DirectoryPath, "armed"));
        }
        _helper?.Dispose();
        _helper = null;
    }
}
