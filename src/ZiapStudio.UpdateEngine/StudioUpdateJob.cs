using System.Text.Json;

namespace ZiapStudio.Services.Updates;

public sealed record StudioInstalledFiles(int SchemaVersion, string[] Files);
public sealed record StudioUpdateJob(int SchemaVersion, string Id, string InstallDirectory, int ParentProcessId,
    long ParentStartTimeUtcTicks, string Token, string Rid, StudioSignedManifest Release);
public sealed record StudioUpdateEntry(string Path, bool Existed, bool HasReplacement);
public sealed record StudioUpdateJournal(int SchemaVersion, string Phase, StudioUpdateEntry[] Entries, string? Error = null);

public sealed class StudioUpdateTransaction
{
    private readonly StudioReleaseTrust _trust;
    public StudioUpdateTransaction(StudioReleaseTrust? trust = null) => _trust = trust ?? StudioReleaseTrust.Default;

    public static StudioUpdateJob ReadJob(string jobPath)
    {
        if (new FileInfo(jobPath).Length > 262144) throw new StudioUpdateException("Richiesta di aggiornamento troppo grande.");
        var job = JsonSerializer.Deserialize(File.ReadAllBytes(jobPath), StudioUpdateJsonContext.Default.StudioUpdateJob)
            ?? throw new StudioUpdateException("Richiesta di aggiornamento vuota.");
        var directory = Path.GetDirectoryName(Path.GetFullPath(jobPath))!;
        if (job.SchemaVersion != 1 || !Guid.TryParseExact(job.Id, "N", out _) || job.Token.Length != 64 ||
            !job.Token.All(Uri.IsHexDigit) || !Path.IsPathFullyQualified(job.InstallDirectory) ||
            !string.Equals(directory, JobDirectory(job), StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(jobPath) != "job.json")
            throw new StudioUpdateException("Richiesta di aggiornamento non valida.");
        StudioUpdateFiles.RejectLinks(directory);
        return job;
    }

    public static string JobDirectory(StudioUpdateJob job) => Path.Combine(job.InstallDirectory, StudioUpdateFiles.StateDirectoryName, job.Id);
    public static string JournalPath(StudioUpdateJob job) => Path.Combine(JobDirectory(job), "journal.json");

    public async Task<StudioBuildManifest> PrepareAsync(StudioUpdateJob job, CancellationToken cancellationToken)
    {
        var release = _trust.Verify(job.Release);
        // Updater releases are stable SemVer. Reject a future prerelease requirement conservatively.
        if (release.MinimumUpdaterVersion.Contains('-') || !Version.TryParse(release.MinimumUpdaterVersion.Split('+')[0], out var minimum) || minimum > new Version(StudioUpdateFiles.UpdaterVersion))
            throw new StudioUpdateException("La release richiede un updater più recente. Installa questa versione manualmente.");
        if (OperatingSystem.IsWindows() && Environment.OSVersion.Version.Build < release.MinimumWindowsBuild)
            throw new StudioUpdateException("Questa release richiede una versione di Windows più recente.");
        var package = release.Packages.SingleOrDefault(p => p.Rid == job.Rid) ?? throw new StudioUpdateException("Pacchetto non compatibile con questa installazione.");
        var directory = JobDirectory(job);
        StudioUpdateFiles.RejectLinks(directory);
        var stage = Path.Combine(directory, "stage");
        // A new staging directory prevents pre-existing links and stale files from becoming installed.
        if (Directory.Exists(stage))
            throw new StudioUpdateException("La cartella di preparazione esiste già. Prepara nuovamente l'aggiornamento.");
        await using var zipStream = new FileStream(Path.Combine(directory, "package.zip"), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (zipStream.Length != package.Size || !string.Equals(Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(zipStream, cancellationToken)), package.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new StudioUpdateException("Il pacchetto è stato modificato o non corrisponde alla release firmata.");
        zipStream.Position = 0;
        using var archive = new System.IO.Compression.ZipArchive(zipStream, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count is 0 or > 20000 || archive.Entries.Sum(e => e.Length) > 2L * 1024 * 1024 * 1024)
            throw new StudioUpdateException("Il pacchetto supera i limiti di estrazione.");
        var drive = new DriveInfo(Path.GetPathRoot(job.InstallDirectory)!);
        if (drive.IsReady && drive.AvailableFreeSpace < archive.Entries.Sum(e => e.Length) * 2 + 64L * 1024 * 1024)
            throw new StudioUpdateException("Spazio insufficiente per aggiornamento e backup.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<(System.IO.Compression.ZipArchiveEntry Entry, string Path)>();
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = entry.FullName.Replace('\\', '/');
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new StudioUpdateException("Il pacchetto contiene un collegamento non consentito.");
            var isDirectory = name.EndsWith('/');
            name = StudioUpdateFiles.Relative(name.TrimEnd('/'));
            if (!names.Add(name)) throw new StudioUpdateException("Il pacchetto contiene percorsi duplicati.");
            if (package.ArchiveRoot.Length > 0)
            {
                if (name == package.ArchiveRoot && isDirectory) continue;
                if (!name.StartsWith(package.ArchiveRoot + "/", StringComparison.Ordinal))
                    throw new StudioUpdateException("Il pacchetto contiene file esterni alla cartella applicativa.");
                name = name[(package.ArchiveRoot.Length + 1)..];
            }
            if (!isDirectory) entries.Add((entry, StudioUpdateFiles.Relative(name)));
        }
        foreach (var required in new[] { "ZiapStudio.exe", "ZiapStudio.dll", "ZiapStudio.deps.json", StudioUpdateFiles.CapabilitiesName, "Updater/ZiapStudio.Updater.exe" })
            if (!entries.Any(e => e.Path.Equals(required, StringComparison.Ordinal)))
                throw new StudioUpdateException("Il pacchetto non supporta l'installazione e il riavvio automatici. Estrailo manualmente.");
        Directory.CreateDirectory(stage);
        foreach (var (entry, name) in entries)
        {
            var destination = StudioUpdateFiles.Under(stage, name);
            // Validate destination topology before shutting down Studio, including file/directory conflicts.
            var installed = StudioUpdateFiles.Under(job.InstallDirectory, name);
            if (Directory.Exists(installed)) throw new StudioUpdateException("Un file dell'aggiornamento coincide con una cartella esistente.");
            for (var ancestor = Path.GetDirectoryName(installed); ancestor is not null && !ancestor.Equals(job.InstallDirectory, StringComparison.OrdinalIgnoreCase); ancestor = Path.GetDirectoryName(ancestor))
                if (File.Exists(ancestor)) throw new StudioUpdateException("Una cartella dell'aggiornamento coincide con un file esistente.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using var input = entry.Open();
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[65536];
            int count;
            while ((count = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (output.Length + count > entry.Length) throw new StudioUpdateException("Una voce ZIP supera la dimensione dichiarata.");
                await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
            }
            if (output.Length != entry.Length) throw new StudioUpdateException("Estrazione del pacchetto incompleta.");
        }
        using (var capabilities = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(stage, StudioUpdateFiles.CapabilitiesName), cancellationToken)))
            if (!capabilities.RootElement.TryGetProperty("protocolVersion", out var protocol) || !protocol.TryGetInt32(out var number) || number != 1)
                throw new StudioUpdateException("Protocollo di riavvio non supportato.");
        // Derive the installed inventory from the actual signed ZIP, never from a supplied path list.
        var files = entries.Select(e => e.Path).Where(p => !p.Equals(StudioUpdateFiles.InventoryName, StringComparison.OrdinalIgnoreCase))
            .Append(StudioUpdateFiles.InventoryName).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        StudioUpdateFiles.WriteJson(Path.Combine(stage, StudioUpdateFiles.InventoryName), new StudioInstalledFiles(1, files), StudioUpdateJsonContext.Default.StudioInstalledFiles);
        return release;
    }

    public void Apply(StudioUpdateJob job, Action<string>? afterReplacement = null)
    {
        VerifyPrepared(job);
        var directory = JobDirectory(job);
        var stage = Path.Combine(directory, "stage");
        var next = ReadInventory(Path.Combine(stage, StudioUpdateFiles.InventoryName));
        var oldPath = Path.Combine(job.InstallDirectory, StudioUpdateFiles.InventoryName);
        var previous = File.Exists(oldPath) ? ReadInventory(oldPath) : [];
        var entries = next.Union(previous, StringComparer.OrdinalIgnoreCase).Select(path => new StudioUpdateEntry(path,
            File.Exists(StudioUpdateFiles.Under(job.InstallDirectory, path)), next.Contains(path, StringComparer.OrdinalIgnoreCase))).ToArray();
        foreach (var entry in entries)
            if (Directory.Exists(StudioUpdateFiles.Under(job.InstallDirectory, entry.Path)))
                throw new StudioUpdateException("Un file gestito dall'applicazione coincide con una cartella esistente.");
        var journal = new StudioUpdateJournal(1, "BackingUp", entries);
        WriteJournal(job, journal);
        foreach (var entry in entries.Where(e => e.Existed))
            StudioUpdateFiles.CopyDurable(StudioUpdateFiles.Under(job.InstallDirectory, entry.Path), StudioUpdateFiles.Under(Path.Combine(directory, "backup"), entry.Path));
        // No application file changes until every original is safely backed up and the full plan is durable.
        WriteJournal(job, journal with { Phase = "Applying" });
        try
        {
            foreach (var entry in entries.OrderBy(e => e.Path.Equals("ZiapStudio.exe", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
            {
                var target = StudioUpdateFiles.Under(job.InstallDirectory, entry.Path);
                if (entry.HasReplacement)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    var replacement = StudioUpdateFiles.Under(Path.Combine(directory, "replace"), entry.Path);
                    StudioUpdateFiles.CopyDurable(StudioUpdateFiles.Under(stage, entry.Path), replacement);
                    File.Move(replacement, target, overwrite: true);
                }
                else File.Delete(target);
                afterReplacement?.Invoke(entry.Path);
            }
            WriteJournal(job, journal with { Phase = "AwaitingStartup" });
        }
        catch (Exception e)
        {
            Rollback(job, e.Message);
            throw;
        }
    }

    public void Rollback(StudioUpdateJob job, string reason)
    {
        var journal = ReadJournal(job);
        if (journal is null || journal.Phase is "Complete" or "RolledBack" or "BackingUp") return;
        try
        {
            var failures = new List<Exception>();
            foreach (var entry in journal.Entries)
            {
                try
                {
                    var target = StudioUpdateFiles.Under(job.InstallDirectory, entry.Path);
                    if (entry.Existed)
                    {
                        var temporary = StudioUpdateFiles.Under(Path.Combine(JobDirectory(job), "restore"), entry.Path);
                        StudioUpdateFiles.CopyDurable(StudioUpdateFiles.Under(Path.Combine(JobDirectory(job), "backup"), entry.Path), temporary);
                        File.Move(temporary, target, overwrite: true);
                    }
                    else File.Delete(target);
                }
                catch (Exception e) { failures.Add(e); }
            }
            if (failures.Count > 0) throw new AggregateException("Alcuni file non possono ancora essere ripristinati.", failures);
            WriteJournal(job, journal with { Phase = "RolledBack", Error = reason });
        }
        catch (Exception e)
        {
            WriteJournal(job, journal with { Phase = "RecoveryFailed", Error = reason + "\nRipristino: " + e.Message });
            throw new StudioUpdateException("Ripristino incompleto. Il backup è conservato in " + Path.Combine(JobDirectory(job), "backup"), e);
        }
    }

    public static StudioUpdateJournal? ReadJournal(StudioUpdateJob job)
    {
        var path = JournalPath(job);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new StudioUpdateException("Registro aggiornamento troppo grande.");
        var value = JsonSerializer.Deserialize(File.ReadAllBytes(path), StudioUpdateJsonContext.Default.StudioUpdateJournal);
        if (value is null || value.SchemaVersion != 1 || value.Entries.Length > 40000) throw new StudioUpdateException("Registro aggiornamento non valido.");
        foreach (var entry in value.Entries) StudioUpdateFiles.Relative(entry.Path);
        return value;
    }

    public static void Complete(StudioUpdateJob job)
    {
        var journal = ReadJournal(job) ?? throw new StudioUpdateException("Registro aggiornamento mancante.");
        if (journal.Phase != "AwaitingStartup") throw new StudioUpdateException("L'aggiornamento non attende la conferma di avvio.");
        WriteJournal(job, journal with { Phase = "Complete" });
    }

    private static void WriteJournal(StudioUpdateJob job, StudioUpdateJournal journal) =>
        StudioUpdateFiles.WriteJson(JournalPath(job), journal, StudioUpdateJsonContext.Default.StudioUpdateJournal);

    private void VerifyPrepared(StudioUpdateJob job)
    {
        var release = _trust.Verify(job.Release);
        var package = release.Packages.Single(p => p.Rid == job.Rid);
        using var stream = new FileStream(Path.Combine(JobDirectory(job), "package.zip"), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != package.Size || !string.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)), package.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new StudioUpdateException("Il pacchetto preparato è stato modificato.");
        stream.Position = 0;
        using var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { StudioUpdateFiles.InventoryName };
        var stage = Path.Combine(JobDirectory(job), "stage");
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.EndsWith('/')) continue;
            if (package.ArchiveRoot.Length > 0) name = name[(package.ArchiveRoot.Length + 1)..];
            name = StudioUpdateFiles.Relative(name);
            if (name.Equals(StudioUpdateFiles.InventoryName, StringComparison.OrdinalIgnoreCase)) continue;
            files.Add(name);
            using var original = entry.Open();
            using var staged = File.OpenRead(StudioUpdateFiles.Under(stage, name));
            if (staged.Length != entry.Length || !System.Security.Cryptography.SHA256.HashData(original).AsSpan()
                    .SequenceEqual(System.Security.Cryptography.SHA256.HashData(staged)))
                throw new StudioUpdateException("Un file preparato per l'installazione è stato modificato.");
        }
        if (!files.SetEquals(ReadInventory(Path.Combine(stage, StudioUpdateFiles.InventoryName))))
            throw new StudioUpdateException("L'inventario preparato non corrisponde al pacchetto firmato.");
    }

    private static string[] ReadInventory(string path)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new StudioUpdateException("Inventario applicativo troppo grande.");
        var inventory = JsonSerializer.Deserialize(File.ReadAllBytes(path), StudioUpdateJsonContext.Default.StudioInstalledFiles);
        if (inventory is null || inventory.SchemaVersion != 1 || inventory.Files is null || inventory.Files.Length > 20000)
            throw new StudioUpdateException("Inventario applicativo non valido.");
        return inventory.Files.Select(StudioUpdateFiles.Relative).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
