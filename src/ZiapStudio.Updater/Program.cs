using System.Diagnostics;
using System.Runtime.InteropServices;
using ZiapStudio.Services.Updates;

namespace ZiapStudio.Updater;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint window, string text, string caption, uint type);

    [STAThread]
    private static int Main(string[] args)
    {
        try { return RunAsync(args).GetAwaiter().GetResult(); }
        catch (Exception e)
        {
            MessageBox(0, e.Message, "Aggiornamento ZIAP Studio", 0x10);
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 3 || args[0] is not ("--apply" or "--recover"))
            throw new StudioUpdateException("Avvia gli aggiornamenti dalle Impostazioni di ZIAP Studio.");
        var job = StudioUpdateTransaction.ReadJob(args[1]);
        if (args[2] != job.Token) throw new StudioUpdateException("Richiesta di aggiornamento non autorizzata.");
        var root = StudioUpdateTransaction.JobDirectory(job);
        using var jobLock = new FileStream(Path.Combine(root, "helper.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var self = Process.GetCurrentProcess();
        File.WriteAllText(Path.Combine(root, "helper.pid"), $"{self.Id}|{self.StartTime.ToUniversalTime().Ticks}");
        var transaction = new StudioUpdateTransaction();
        var originalExited = false;
        try
        {
            using var installationIntent = new FileStream(StudioUpdateFiles.LockPath(job.InstallDirectory) + ".update",
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (args[0] == "--recover")
            {
                StudioReleaseTrust.Default.Verify(job.Release);
                using var recoveryLease = await StudioUpdateFiles.OpenUpdateLeaseAsync(job.InstallDirectory, TimeSpan.FromSeconds(60), default);
                transaction.Rollback(job, "Installazione interrotta: ripristinata la versione precedente.");
            }
            else
            {
                using var parent = Process.GetProcessById(job.ParentProcessId);
                if (parent.StartTime.ToUniversalTime().Ticks != job.ParentStartTimeUtcTicks)
                    throw new StudioUpdateException("La sessione di Studio da aggiornare non è più disponibile.");
                await transaction.PrepareAsync(job, default);
                if (File.Exists(Path.Combine(root, "cancelled"))) return 0;
                File.WriteAllText(Path.Combine(root, "ready"), job.Token);
                var until = DateTime.UtcNow.AddMinutes(10);
                while (!File.Exists(Path.Combine(root, "armed")))
                {
                    if (File.Exists(Path.Combine(root, "cancelled")) || parent.HasExited || DateTime.UtcNow > until) return 0;
                    await Task.Delay(150);
                }
                if (File.ReadAllText(Path.Combine(root, "armed")) != job.Token || File.Exists(Path.Combine(root, "cancelled"))) return 0;
                using var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                await parent.WaitForExitAsync(closeTimeout.Token);
                originalExited = true;
                if (File.Exists(Path.Combine(root, "cancelled"))) return 0;
                using (var lease = await StudioUpdateFiles.OpenUpdateLeaseAsync(job.InstallDirectory, TimeSpan.FromSeconds(60), default))
                    transaction.Apply(job);

                using var child = StartStudio(job, updated: true);
                try
                {
                    var startupDeadline = DateTime.UtcNow.AddMinutes(2);
                    while (DateTime.UtcNow < startupDeadline && !child.HasExited)
                    {
                        if (File.Exists(Path.Combine(root, "healthy")) && File.ReadAllText(Path.Combine(root, "healthy")) == job.Token)
                        {
                            StudioUpdateTransaction.Complete(job);
                            return 0;
                        }
                        await Task.Delay(150);
                    }
                    throw new StudioUpdateException("La nuova versione non ha completato l'avvio. Verrà ripristinata la precedente.");
                }
                catch
                {
                    // This is only the child just launched by this helper; its UI stays disabled until Complete.
                    if (!child.HasExited) { child.Kill(); await child.WaitForExitAsync(); }
                    throw;
                }
            }
            using var restored = StartStudio(job, updated: false);
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(root, "error.txt"), e.Message);
            var journal = StudioUpdateTransaction.ReadJournal(job);
            if (journal?.Phase is "Applying" or "AwaitingStartup" or "RecoveryFailed")
            {
                using (var lease = await StudioUpdateFiles.OpenUpdateLeaseAsync(job.InstallDirectory, TimeSpan.FromSeconds(30), default))
                    transaction.Rollback(job, e.Message);
                using var restored = StartStudio(job, updated: false);
                return 1;
            }
            if (journal?.Phase == "RolledBack")
            {
                using var restored = StartStudio(job, updated: false);
                return 1;
            }
            // Before ready the parent displays this error and remains open; no modal helper dialog.
            if (!File.Exists(Path.Combine(root, "armed"))) return 1;
            using var unchanged = originalExited ? StartStudio(job, updated: false) : null;
            MessageBox(0, e.Message + "\nLa versione precedente è stata conservata.", "Aggiornamento ZIAP Studio", 0x10);
            return 1;
        }
    }

    private static Process StartStudio(StudioUpdateJob job, bool updated)
    {
        var start = new ProcessStartInfo(Path.Combine(job.InstallDirectory, "ZiapStudio.exe"))
        { UseShellExecute = false, WorkingDirectory = job.InstallDirectory };
        start.ArgumentList.Add(updated ? "--ziap-update-job" : "--ziap-update-result");
        start.ArgumentList.Add(Path.Combine(StudioUpdateTransaction.JobDirectory(job), "job.json"));
        if (updated) { start.ArgumentList.Add("--ziap-update-token"); start.ArgumentList.Add(job.Token); }
        return Process.Start(start) ?? throw new StudioUpdateException("Impossibile riavviare ZIAP Studio.");
    }
}
