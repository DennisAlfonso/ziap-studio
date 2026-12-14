namespace ZiapStudio.Services.Updates;

public static class StudioUpdateCleanup
{
    /// <summary>Retain the latest successful backup and all failed recovery backups; discard temporary payloads.</summary>
    public static void Collect(string installation)
    {
        var root = Path.Combine(installation, StudioUpdateFiles.StateDirectoryName);
        if (!Directory.Exists(root)) return;
        StudioUpdateFiles.RejectLinks(root);
        var completed = new List<(StudioUpdateJob Job, StudioUpdateJournal? Journal)>();
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            try
            {
                if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out _) || !File.Exists(Path.Combine(directory, "job.json"))) continue;
                var job = StudioUpdateTransaction.ReadJob(Path.Combine(directory, "job.json"));
                if (StudioUpdateStartup.HelperIsAlive(job)) continue;
                var journal = StudioUpdateTransaction.ReadJournal(job);
                if (journal?.Phase is "Complete" or "RolledBack" or "BackingUp" ||
                    journal is null && File.Exists(Path.Combine(directory, "cancelled"))) completed.Add((job, journal));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or StudioUpdateException or System.Text.Json.JsonException) { }
        }
        var keepBackup = completed.Where(item => item.Journal?.Phase == "Complete")
            .OrderByDescending(item => File.GetLastWriteTimeUtc(StudioUpdateTransaction.JournalPath(item.Job))).FirstOrDefault().Job?.Id;
        foreach (var (job, journal) in completed)
        {
            try
            {
                var directory = StudioUpdateTransaction.JobDirectory(job);
                foreach (var name in new[] { "stage", "replace", "restore" }) DeleteTree(Path.Combine(directory, name), directory);
                var package = Path.Combine(directory, "package.zip"); StudioUpdateFiles.RejectLinks(package); File.Delete(package);
                if (journal?.Phase == "Complete" && job.Id != keepBackup || journal?.Phase == "BackingUp")
                    DeleteTree(Path.Combine(directory, "backup"), directory);
                var runner = StudioUpdateHost.RunnerDirectory(job);
                DeleteTree(runner, Path.GetDirectoryName(runner)!);
                if (journal is null) DeleteTree(directory, root);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or StudioUpdateException) { }
        }
    }

    private static void DeleteTree(string path, string allowedParent)
    {
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(allowedParent)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new StudioUpdateException("Pulizia aggiornamenti fuori dalla cartella consentita.");
        StudioUpdateFiles.RejectLinks(full);
        if (!Directory.Exists(full)) return;
        foreach (var entry in Directory.EnumerateFileSystemEntries(full))
        {
            StudioUpdateFiles.RejectLinks(entry);
            if (Directory.Exists(entry)) DeleteTree(entry, full);
            else File.Delete(entry);
        }
        Directory.Delete(full);
    }
}
