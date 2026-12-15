using System.Text.Json;
using ZiapStudio.Core.Editing;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Fusion.Combat;

/// <summary>
/// Salvataggio di più file con preflight, copia degli originali, journal persistente, verifica dopo ogni
/// scrittura e rollback condizionato agli hash. Non è atomico: fra la prima e l'ultima scrittura il progetto
/// ha file di due versioni, e il journal serve proprio a tornare indietro anche dopo un'interruzione.
/// </summary>
internal sealed class CombatSaveTransaction(
    CombatDocumentStore store,
    FileSystemService fileSystem,
    ProjectWriteCoordinator coordinator,
    DocumentValidationService validation,
    JsonTextPatchSerializer serializer,
    DocumentSnapshotService snapshots)
{
    private static readonly JsonSerializerOptions JournalOptions = new() { WriteIndented = true };
    private string? _journalHash;

    public async Task<CombatSaveResult> RunAsync(IReadOnlyList<DocumentEditSession> sessions, CancellationToken cancellationToken)
    {
        var files = sessions.Select(session => store.RelativePath(session.SourceSnapshot.SourcePath)).ToArray();
        var operationId = Guid.NewGuid().ToString("N");
        CombatSaveResult Fail(CombatSaveStatus status, string message) => new(status, message) { Files = files, OperationId = operationId };

        // 1. Preflight: nessun file viene toccato finché tutti non sono verificati.
        var plans = new List<(DocumentEditSession Session, string Path, byte[] Original, byte[] Updated)>();
        try
        {
            foreach (var session in sessions)
            {
                var path = session.SourceSnapshot.SourcePath;
                coordinator.EnsureWritable(path);
                var updated = await serializer.SerializeAsync(session, cancellationToken);
                using (JsonDocument.Parse(updated)) { }
                var original = await fileSystem.ReadAllBytesAsync(path, cancellationToken);
                plans.Add((session, path, original, updated));
            }
        }
        catch (ExternalDocumentModificationException exception)
        {
            return Fail(CombatSaveStatus.ExternalModification, exception.Message + " Nessun file è stato scritto.");
        }
        catch (ProjectWriteException exception)
        {
            return Fail(exception.Failure is ProjectWriteFailure.RpgMakerActive or ProjectWriteFailure.RevalidationRequired
                ? CombatSaveStatus.Blocked : CombatSaveStatus.Failed, exception.Message + " Nessun file è stato scritto.");
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return Fail(CombatSaveStatus.Failed, "Preparazione del salvataggio non riuscita: " + exception.Message);
        }

        // 2. Copia degli originali e journal.
        var directory = System.IO.Path.Combine(store.RecoveryRoot, operationId);
        var journal = new CombatJournal { OperationId = operationId, CreatedAt = DateTimeOffset.UtcNow };
        try
        {
            await EnsureIgnoredAsync(cancellationToken);
            for (var index = 0; index < plans.Count; index++)
            {
                var snapshotPath = System.IO.Path.Combine(directory, "original", $"{index}-{System.IO.Path.GetFileName(plans[index].Path)}");
                await WriteNewAsync(snapshotPath, plans[index].Original, validateJson: true, cancellationToken);
                journal.Files.Add(new CombatJournalFile
                {
                    Path = store.RelativePath(plans[index].Path),
                    OriginalHash = CombatDocumentStore.HashOf(plans[index].Original),
                    NewHash = CombatDocumentStore.HashOf(plans[index].Updated),
                    Snapshot = store.RelativePath(snapshotPath),
                });
            }
            await WriteJournalAsync(directory, journal, cancellationToken);
        }
        catch (Exception exception) when (exception is ProjectWriteException or IOException or UnauthorizedAccessException)
        {
            return Fail(CombatSaveStatus.Failed, "Impossibile preparare il recupero: " + exception.Message + " Nessun file di gioco è stato scritto.");
        }

        // 3. Scritture, una alla volta, con verifica.
        var saved = new Dictionary<string, DocumentSourceSnapshot>();
        journal.State = "Writing";
        var current = 0;
        try
        {
            for (var index = 0; index < plans.Count; index++)
            {
                current = index;
                var (_, path, _, updated) = plans[index];
                if (store.Fault is { } fault) await fault.BeforeWriteAsync(index, path);
                journal.Files[index].Status = "Writing";
                await WriteJournalAsync(directory, journal, cancellationToken);
                var written = await coordinator.WriteAsync(new ProjectWriteRequest
                {
                    ProjectRoot = store.ProjectRootPath,
                    TargetPath = path,
                    Operation = ProjectWriteOperation.ReplaceExisting,
                    Contents = updated,
                    ExpectedContentHash = journal.Files[index].OriginalHash,
                }, cancellationToken);
                if (!string.Equals(written.Snapshot.ContentHash, journal.Files[index].NewHash, StringComparison.Ordinal))
                {
                    throw new IOException($"La verifica dopo la scrittura di {System.IO.Path.GetFileName(path)} non coincide.");
                }
                saved[path] = written.Snapshot;
                journal.Files[index].Status = "Written";
                await WriteJournalAsync(directory, journal, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not CombatSaveCrash)
        {
            var external = exception is ProjectWriteException { Failure: ProjectWriteFailure.ExternalModification };
            // Un rifiuto del coordinatore avviene prima dello spostamento del file: quella scrittura non è mai avvenuta.
            if (exception is ProjectWriteException { Failure: not ProjectWriteFailure.AtomicWriteFailed } && journal.Files[current].Status == "Writing")
            {
                journal.Files[current].Status = "Pending";
            }
            var rolled = await RollbackAsync(directory, journal, cancellationToken);
            var prefix = external ? "Un file è cambiato durante il salvataggio. " : "Scrittura non riuscita: " + exception.Message + " ";
            return rolled.Complete
                ? Fail(external ? CombatSaveStatus.ExternalModification : CombatSaveStatus.RolledBack,
                    prefix + "I file già scritti sono stati riportati agli originali; le modifiche restano in memoria.")
                : Fail(CombatSaveStatus.RecoveryRequired,
                    prefix + "Il ripristino non è completo: " + string.Join("; ", rolled.Conflicts) + ". Il journal è conservato.");
        }

        // 4. Esito.
        journal.State = "Completed";
        await WriteJournalAsync(directory, journal, cancellationToken);
        store.NotifySaved(sessions, saved);
        Cleanup(directory);
        return new CombatSaveResult(CombatSaveStatus.Saved, "Salvati " + files.Length + " file.") { Files = files, OperationId = operationId };
    }

    // ---- Rollback e recupero -------------------------------------------------------------------------

    private async Task<CombatRecoveryResult> RollbackAsync(string directory, CombatJournal journal, CancellationToken cancellationToken)
    {
        var restored = new List<string>();
        var conflicts = new List<string>();
        for (var index = journal.Files.Count - 1; index >= 0; index--)
        {
            var file = journal.Files[index];
            if (file.Status is "Pending" or "RolledBack") continue;
            var path = store.Absolute(file.Path);
            if (!fileSystem.FileExists(path))
            {
                file.Status = "Conflict";
                conflicts.Add($"{file.Path} non esiste più");
                continue;
            }
            var live = CombatDocumentStore.HashOf(await fileSystem.ReadAllBytesAsync(path, cancellationToken));
            if (live == file.OriginalHash)
            {
                file.Status = "RolledBack";
                continue;
            }
            if (live != file.NewHash)
            {
                // Non è più come l'ha lasciato Studio: qualcun altro lo ha cambiato, non lo si sovrascrive.
                file.Status = "Conflict";
                conflicts.Add($"{file.Path} è stato modificato da altri dopo la scrittura");
                continue;
            }
            try
            {
                var original = await fileSystem.ReadAllBytesAsync(store.Absolute(file.Snapshot), cancellationToken);
                if (CombatDocumentStore.HashOf(original) != file.OriginalHash) throw new IOException("la copia dell'originale non è integra");
                await coordinator.WriteAsync(new ProjectWriteRequest
                {
                    ProjectRoot = store.ProjectRootPath,
                    TargetPath = path,
                    Operation = ProjectWriteOperation.ReplaceExisting,
                    Contents = original,
                    ExpectedContentHash = file.NewHash,
                }, cancellationToken);
                file.Status = "RolledBack";
                restored.Add(file.Path);
            }
            catch (Exception exception) when (exception is ProjectWriteException or IOException or UnauthorizedAccessException)
            {
                file.Status = "Conflict";
                conflicts.Add($"{file.Path}: {exception.Message}");
            }
        }
        var complete = conflicts.Count == 0;
        journal.State = complete ? "RolledBack" : "RecoveryRequired";
        journal.Note = string.Join("; ", conflicts);
        try { await WriteJournalAsync(directory, journal, cancellationToken); }
        catch (Exception exception) when (exception is ProjectWriteException or IOException) { conflicts.Add("journal non aggiornato: " + exception.Message); complete = false; }
        if (complete) Cleanup(directory);
        return new CombatRecoveryResult(journal.OperationId, complete, restored, conflicts);
    }

    public async Task<CombatRecoveryResult> RecoverAsync(string operationId, CancellationToken cancellationToken)
    {
        var directory = System.IO.Path.Combine(store.RecoveryRoot, operationId);
        var path = System.IO.Path.Combine(directory, "journal.json");
        if (!fileSystem.FileExists(path)) throw new FileNotFoundException("Journal di recupero non trovato.", path);
        var bytes = await fileSystem.ReadAllBytesAsync(path, cancellationToken);
        _journalHash = CombatDocumentStore.HashOf(bytes);
        var journal = JsonSerializer.Deserialize<CombatJournal>(bytes) ?? throw new JsonException("Journal non valido.");
        return await RollbackAsync(directory, journal, cancellationToken);
    }

    // ---- Scritture di servizio (tutte tramite il coordinatore) ---------------------------------------

    private async Task WriteNewAsync(string path, byte[] contents, bool validateJson, CancellationToken cancellationToken) =>
        await coordinator.WriteAsync(new ProjectWriteRequest
        {
            ProjectRoot = store.ProjectRootPath,
            TargetPath = path,
            Operation = ProjectWriteOperation.CreateNew,
            Contents = contents,
            ValidateJson = validateJson,
        }, cancellationToken);

    private async Task WriteJournalAsync(string directory, CombatJournal journal, CancellationToken cancellationToken)
    {
        var path = System.IO.Path.Combine(directory, "journal.json");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(journal, JournalOptions);
        var result = await coordinator.WriteAsync(new ProjectWriteRequest
        {
            ProjectRoot = store.ProjectRootPath,
            TargetPath = path,
            Operation = _journalHash is null && !fileSystem.FileExists(path) ? ProjectWriteOperation.CreateNew : ProjectWriteOperation.ReplaceExisting,
            Contents = bytes,
            ExpectedContentHash = _journalHash is null && !fileSystem.FileExists(path) ? null : _journalHash ?? CombatDocumentStore.HashOf(await fileSystem.ReadAllBytesAsync(path, cancellationToken)),
        }, cancellationToken);
        _journalHash = result.Snapshot.ContentHash;
    }

    /// <summary>Il recupero non deve finire per sbaglio in Git: la cartella si ignora da sola.</summary>
    private async Task EnsureIgnoredAsync(CancellationToken cancellationToken)
    {
        var ignore = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(store.RecoveryRoot)!, ".gitignore");
        if (fileSystem.FileExists(ignore)) return;
        await WriteNewAsync(ignore, "*\n!.gitignore\n"u8.ToArray(), validateJson: false, cancellationToken);
    }

    private void Cleanup(string directory)
    {
        try { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // I file di recupero restano: un'operazione conclusa non li usa più e il prossimo avvio li ignora.
        }
    }
}
