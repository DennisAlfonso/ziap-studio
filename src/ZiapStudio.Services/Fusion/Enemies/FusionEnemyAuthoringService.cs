using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Fusion.Enemies;

/// <summary>
/// Salva il workspace Nemici. I file sono fino a tre (mappa dei prefab, Enemies.json,
/// FusionCombat.json): prima si preparano e si controllano tutti, poi si scrivono nell'ordine
/// in cui un'interruzione fa meno danni, cioè prima ciò a cui gli altri fanno riferimento.
/// </summary>
public sealed class FusionEnemyAuthoringService
{
    private static readonly JsonSerializerOptions CombatOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    /// <summary>Un prefab orfano è innocuo; una voce Fusion che punta a un prefab inesistente no.</summary>
    private static readonly FusionBossDataSource[] SaveOrder =
    [
        FusionBossDataSource.SpawnMap,
        FusionBossDataSource.Enemies,
        FusionBossDataSource.Combat,
    ];

    private readonly ExternalModificationDetector _externalModificationDetector;
    private readonly AtomicJsonFileWriter _writer;
    private readonly DocumentSnapshotService _snapshotService;
    private readonly FileSystemService _fileSystem;

    public FusionEnemyAuthoringService(
        ExternalModificationDetector externalModificationDetector,
        AtomicJsonFileWriter writer,
        DocumentSnapshotService snapshotService,
        FileSystemService? fileSystem = null)
    {
        _externalModificationDetector = externalModificationDetector;
        _writer = writer;
        _snapshotService = snapshotService;
        _fileSystem = fileSystem ?? new FileSystemService();
    }

    /// <summary>
    /// I problemi introdotti dalle modifiche: un difetto già presente nel progetto non blocca
    /// il salvataggio di altro.
    /// </summary>
    public DocumentValidationResult Validate(FusionBossEditSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var issues = new List<DocumentValidationIssue>();
        issues.AddRange(FusionBossCombatValidator.ValidateNewIssues(
            session.OriginalStateOf(FusionBossDataSource.Combat),
            session.OriginalStateOf(FusionBossDataSource.Enemies),
            session.WorkingStateOf(FusionBossDataSource.Combat),
            session.WorkingStateOf(FusionBossDataSource.Enemies)));
        if (session.IsSourceDirty(FusionBossDataSource.SpawnMap))
        {
            try
            {
                RpgMakerMapEventAppender.AppendedEvents(
                    session.OriginalStateOf(FusionBossDataSource.SpawnMap)!,
                    session.WorkingStateOf(FusionBossDataSource.SpawnMap)!);
            }
            catch (InvalidOperationException exception)
            {
                issues.Add(new DocumentValidationIssue
                {
                    Severity = DocumentValidationSeverity.Error,
                    Code = "spawn-map.unsupported-change",
                    Message = exception.Message,
                    Target = "/events",
                });
            }
        }
        if (session.IsSourceDirty(FusionBossDataSource.Enemies))
        {
            try
            {
                FusionBossEnemyChanges.Build(
                    session.OriginalStateOf(FusionBossDataSource.Enemies)!,
                    session.WorkingStateOf(FusionBossDataSource.Enemies)!);
            }
            catch (InvalidOperationException exception)
            {
                issues.Add(new DocumentValidationIssue
                {
                    Severity = DocumentValidationSeverity.Error,
                    Code = "enemies.unsupported-change",
                    Message = exception.Message,
                });
            }
        }
        return new DocumentValidationResult { Issues = issues };
    }

    public async Task<DocumentSaveResult> SaveAsync(
        FusionBossEditSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.IsDirty)
        {
            return new DocumentSaveResult { Status = DocumentSaveStatus.NoChanges };
        }
        var validation = Validate(session);
        if (!validation.CanSave)
        {
            return new DocumentSaveResult
            {
                Status = DocumentSaveStatus.ValidationFailed,
                Validation = validation,
                Message = "Le modifiche contengono errori che impediscono il salvataggio: " +
                    validation.Issues.First(issue => issue.Severity == DocumentValidationSeverity.Error).Message,
            };
        }

        // Fase 1: nessun file viene toccato finché tutti non sono pronti e invariati sul disco.
        var prepared = new List<(FusionBossDataSource Source, DocumentSourceSnapshot Snapshot, byte[] Bytes)>();
        try
        {
            foreach (var source in SaveOrder.Where(session.IsSourceDirty))
            {
                var snapshot = session.SnapshotOf(source)!;
                if (await _externalModificationDetector.HasChangedAsync(snapshot, cancellationToken))
                {
                    return Conflict(validation, snapshot);
                }
                prepared.Add((source, snapshot, await SerializeAsync(session, source, snapshot, cancellationToken)));
            }
        }
        catch (ExternalDocumentModificationException exception)
        {
            return new DocumentSaveResult
            {
                Status = DocumentSaveStatus.ExternalModification,
                Validation = validation,
                Message = exception.Message,
                Exception = exception,
            };
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return new DocumentSaveResult
            {
                Status = DocumentSaveStatus.Failed,
                Validation = validation,
                Message = $"Non riesco a preparare il salvataggio: {exception.Message}",
                Exception = exception,
            };
        }

        // Fase 2: scrittura atomica file per file; ognuno ricontrolla l'hash subito prima del commit.
        var saved = new List<string>();
        foreach (var (source, snapshot, bytes) in prepared)
        {
            var fileName = Path.GetFileName(snapshot.SourcePath);
            try
            {
                await _writer.WriteAsync(snapshot.SourcePath, bytes, snapshot.ContentHash, cancellationToken);
                session.AcceptSavedSnapshot(source, await _snapshotService.CaptureAsync(snapshot.SourcePath, cancellationToken));
                saved.Add(fileName);
            }
            catch (ExternalDocumentModificationException exception)
            {
                return Interrupted(DocumentSaveStatus.ExternalModification, validation, exception, saved, exception.Message);
            }
            catch (ProjectWriteException exception)
            {
                return Interrupted(
                    exception.Failure == ProjectWriteFailure.ExternalModification
                        ? DocumentSaveStatus.ExternalModification
                        : DocumentSaveStatus.Failed,
                    validation,
                    exception,
                    saved,
                    exception.Message);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or JsonException)
            {
                return Interrupted(
                    DocumentSaveStatus.Failed,
                    validation,
                    exception,
                    saved,
                    $"Il salvataggio di {fileName} non è riuscito; le modifiche restano in memoria.");
            }
        }
        return new DocumentSaveResult { Status = DocumentSaveStatus.Saved, Validation = validation };
    }

    private async Task<byte[]> SerializeAsync(
        FusionBossEditSession session,
        FusionBossDataSource source,
        DocumentSourceSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var original = session.OriginalStateOf(source);
        var working = session.WorkingStateOf(source);
        if (original is null || working is null)
        {
            throw new InvalidOperationException($"{Path.GetFileName(snapshot.SourcePath)} non è caricato.");
        }
        if (source == FusionBossDataSource.Combat)
        {
            return Encoding.UTF8.GetBytes(working.ToJsonString(CombatOptions) + Environment.NewLine);
        }

        // Enemies.json e la mappa sono file di RPG Maker: si cambia solo ciò che serve, lasciando
        // il resto del testo com'è, così il diff del progetto contiene soltanto le modifiche.
        var sourceBytes = await _fileSystem.ReadAllBytesAsync(snapshot.SourcePath, cancellationToken);
        if (!string.Equals(
            Convert.ToHexString(SHA256.HashData(sourceBytes)),
            snapshot.ContentHash,
            StringComparison.Ordinal))
        {
            throw new ExternalDocumentModificationException(
                $"{Path.GetFileName(snapshot.SourcePath)} è stato modificato esternamente.");
        }
        var bytes = source == FusionBossDataSource.SpawnMap
            ? RpgMakerMapEventAppender.Apply(sourceBytes, original, working)
            : JsonTextPatchSerializer.ApplyChanges(sourceBytes, FusionBossEnemyChanges.Build(original, working));

        // Rete di sicurezza: il testo prodotto, riletto, deve dare esattamente i dati della sessione.
        if (!JsonNode.DeepEquals(JsonNode.Parse(bytes), working))
        {
            throw new InvalidOperationException(
                $"Il file {Path.GetFileName(snapshot.SourcePath)} preparato non corrisponde alle modifiche: salvataggio annullato per non scrivere dati sbagliati.");
        }
        return bytes;
    }

    private static DocumentSaveResult Conflict(DocumentValidationResult validation, DocumentSourceSnapshot snapshot) => new()
    {
        Status = DocumentSaveStatus.ExternalModification,
        Validation = validation,
        Message = $"{Path.GetFileName(snapshot.SourcePath)} è stato modificato fuori da questa pagina (RPG Maker, un altro strumento o un'altra scheda di Studio). Nulla è stato scritto.",
    };

    private static DocumentSaveResult Interrupted(
        DocumentSaveStatus status,
        DocumentValidationResult validation,
        Exception exception,
        IReadOnlyList<string> alreadySaved,
        string message) => new()
    {
        Status = status,
        Validation = validation,
        Exception = exception,
        Message = alreadySaved.Count == 0
            ? message
            : $"{message} Già salvati: {string.Join(", ", alreadySaved)}; il resto è ancora in memoria.",
    };
}
