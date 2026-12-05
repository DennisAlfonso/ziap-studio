using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Fusion.Bosses;

public sealed class FusionBossAuthoringService
{
    private static readonly JsonSerializerOptions SaveOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    private readonly ExternalModificationDetector _externalModificationDetector;
    private readonly AtomicJsonFileWriter _writer;
    private readonly DocumentSnapshotService _snapshotService;
    private readonly FileSystemService _fileSystem;

    public FusionBossAuthoringService(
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
    /// Controlla tutti i file modificabili: gli scontri per intero, boss e nemici solo per i
    /// problemi introdotti dalle modifiche.
    /// </summary>
    public DocumentValidationResult Validate(FusionBossEditSession session) =>
        Validate(session, onlyDirtySources: false);

    private DocumentValidationResult Validate(FusionBossEditSession session, bool onlyDirtySources)
    {
        ArgumentNullException.ThrowIfNull(session);
        var issues = new List<DocumentValidationIssue>();
        if (!onlyDirtySources || session.IsSourceDirty(FusionBossDataSource.Encounters))
        {
            issues.AddRange(ValidateEncounters(session).Issues);
        }
        if (session.HasSource(FusionBossDataSource.Combat) || session.HasSource(FusionBossDataSource.Enemies))
        {
            var combatDirty = session.IsSourceDirty(FusionBossDataSource.Combat);
            var enemiesDirty = session.IsSourceDirty(FusionBossDataSource.Enemies);
            if (!onlyDirtySources || combatDirty || enemiesDirty)
            {
                issues.AddRange(FusionBossCombatValidator.ValidateNewIssues(
                    session.OriginalStateOf(FusionBossDataSource.Combat),
                    session.OriginalStateOf(FusionBossDataSource.Enemies),
                    session.WorkingStateOf(FusionBossDataSource.Combat),
                    session.WorkingStateOf(FusionBossDataSource.Enemies)));
            }
        }
        return new DocumentValidationResult { Issues = issues };
    }

    private static DocumentValidationResult ValidateEncounters(FusionBossEditSession session)
    {
        var issues = new List<DocumentValidationIssue>();
        if (session.WorkingState is not JsonObject root)
        {
            issues.Add(Error("invalid-root", "FusionEncounters.json deve contenere un oggetto JSON."));
            return new DocumentValidationResult { Issues = issues };
        }
        if (root["encounters"] is not JsonObject encounters)
        {
            issues.Add(Error("missing-encounters", "La collezione encounters è obbligatoria.", "/encounters"));
            return new DocumentValidationResult { Issues = issues };
        }

        foreach (var (encounterId, encounterNode) in encounters)
        {
            var encounterPath = $"/encounters/{Pointer(encounterId)}";
            if (encounterNode is not JsonObject encounter)
            {
                issues.Add(Error("invalid-encounter", $"L'encounter '{encounterId}' non è un oggetto.", encounterPath));
                continue;
            }
            if (!HasText(encounter, "boss"))
            {
                issues.Add(Error("missing-boss", $"L'encounter '{encounterId}' non dichiara il boss.", $"{encounterPath}/boss"));
            }
            if (encounter["phases"] is not JsonObject phases)
            {
                issues.Add(Error("missing-phases", $"L'encounter '{encounterId}' non contiene fasi.", $"{encounterPath}/phases"));
                continue;
            }
            var initialPhase = Text(encounter["initialPhase"]);
            if (string.IsNullOrWhiteSpace(initialPhase) || !phases.ContainsKey(initialPhase))
            {
                issues.Add(Error("invalid-initial-phase", $"La fase iniziale '{initialPhase}' non esiste in '{encounterId}'.", $"{encounterPath}/initialPhase"));
            }
            foreach (var (phaseId, phaseNode) in phases)
            {
                ValidatePhase(encounterId, phaseId, phaseNode, issues);
            }
        }
        return new DocumentValidationResult { Issues = issues };
    }

    /// <summary>
    /// Salva tutti i file modificati. Prima di scrivere il primo si controllano tutti: le modifiche
    /// devono essere valide e nessun file deve essere cambiato sul disco nel frattempo; così un
    /// conflitto o un errore di dati non lascia il progetto a metà.
    /// </summary>
    public async Task<DocumentSaveResult> SaveAsync(
        FusionBossEditSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.IsDirty)
        {
            return new DocumentSaveResult { Status = DocumentSaveStatus.NoChanges };
        }
        var validation = Validate(session, onlyDirtySources: true);
        if (!validation.CanSave)
        {
            return new DocumentSaveResult
            {
                Status = DocumentSaveStatus.ValidationFailed,
                Validation = validation,
                Message = "Le modifiche contengono errori che impediscono il salvataggio.",
            };
        }

        var dirtySources = session.DirtySources;
        var prepared = new List<(FusionBossDataSource Source, DocumentSourceSnapshot Snapshot, byte[] Bytes)>();
        try
        {
            foreach (var source in dirtySources)
            {
                var snapshot = session.SnapshotOf(source)!;
                if (await _externalModificationDetector.HasChangedAsync(snapshot, cancellationToken))
                {
                    return new DocumentSaveResult
                    {
                        Status = DocumentSaveStatus.ExternalModification,
                        Validation = validation,
                        Message = $"{Path.GetFileName(snapshot.SourcePath)} è stato modificato esternamente.",
                    };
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

        var saved = new List<string>();
        foreach (var (source, snapshot, bytes) in prepared)
        {
            var fileName = Path.GetFileName(snapshot.SourcePath);
            try
            {
                await _writer.WriteAsync(snapshot.SourcePath, bytes, snapshot.ContentHash, cancellationToken);
                var savedSnapshot = await _snapshotService.CaptureAsync(snapshot.SourcePath, cancellationToken);
                session.AcceptSavedSnapshot(source, savedSnapshot);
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
                    saved.Count == 0
                        ? "Il salvataggio atomico non è riuscito; le modifiche restano in memoria."
                        : $"Il salvataggio di {fileName} non è riuscito; le modifiche restano in memoria.");
            }
        }
        return new DocumentSaveResult
        {
            Status = DocumentSaveStatus.Saved,
            Validation = validation,
        };
    }

    private async Task<byte[]> SerializeAsync(
        FusionBossEditSession session,
        FusionBossDataSource source,
        DocumentSourceSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        if (source != FusionBossDataSource.Enemies)
        {
            var working = session.WorkingStateOf(source) ??
                throw new InvalidOperationException($"{Path.GetFileName(snapshot.SourcePath)} non è caricato.");
            return Encoding.UTF8.GetBytes(working.ToJsonString(SaveOptions) + Environment.NewLine);
        }

        // Enemies.json è il database di RPG Maker: si cambiano solo i valori toccati, lasciando il
        // resto del testo (una riga per nemico) com'è, così il diff del progetto resta minimo.
        var original = session.OriginalStateOf(source);
        var changed = session.WorkingStateOf(source);
        if (original is null || changed is null)
        {
            throw new InvalidOperationException("Enemies.json non è caricato.");
        }
        var sourceBytes = await _fileSystem.ReadAllBytesAsync(snapshot.SourcePath, cancellationToken);
        if (!string.Equals(
            Convert.ToHexString(SHA256.HashData(sourceBytes)),
            snapshot.ContentHash,
            StringComparison.Ordinal))
        {
            throw new ExternalDocumentModificationException(
                $"{Path.GetFileName(snapshot.SourcePath)} è stato modificato esternamente.");
        }
        return JsonTextPatchSerializer.ApplyChanges(sourceBytes, FusionBossEnemyChanges.Build(original, changed));
    }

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

    private static void ValidatePhase(
        string encounterId,
        string phaseId,
        JsonNode? phaseNode,
        ICollection<DocumentValidationIssue> issues)
    {
        var phasePath = $"/encounters/{Pointer(encounterId)}/phases/{Pointer(phaseId)}";
        if (phaseNode is not JsonObject phase)
        {
            issues.Add(Error("invalid-phase", $"La fase '{phaseId}' non è un oggetto.", phasePath));
            return;
        }
        ValidateStepArray(phase["onEnter"], $"{phasePath}/onEnter", optional: true, issues);
        ValidateStepArray(phase["onExit"], $"{phasePath}/onExit", optional: true, issues);
        if (phase["sequences"] is null)
        {
            return;
        }
        if (phase["sequences"] is not JsonArray sequences)
        {
            issues.Add(Error("invalid-sequences", $"Le sequenze della fase '{phaseId}' devono essere un array.", $"{phasePath}/sequences"));
            return;
        }
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < sequences.Count; index++)
        {
            var sequencePath = $"{phasePath}/sequences/{index}";
            if (sequences[index] is not JsonObject sequence)
            {
                issues.Add(Error("invalid-sequence", $"La sequenza #{index + 1} non è un oggetto.", sequencePath));
                continue;
            }
            var sequenceId = Text(sequence["id"]);
            if (string.IsNullOrWhiteSpace(sequenceId))
            {
                issues.Add(Error("missing-sequence-id", "Ogni sequenza deve avere un ID.", $"{sequencePath}/id"));
            }
            else if (!ids.Add(sequenceId))
            {
                issues.Add(Error("duplicate-sequence-id", $"L'ID sequenza '{sequenceId}' è duplicato nella fase '{phaseId}'.", $"{sequencePath}/id"));
            }
            ValidateStepArray(sequence["steps"], $"{sequencePath}/steps", optional: false, issues);
        }
    }

    private static void ValidateStepArray(
        JsonNode? node,
        string path,
        bool optional,
        ICollection<DocumentValidationIssue> issues)
    {
        if (node is null && optional)
        {
            return;
        }
        if (node is not JsonArray steps)
        {
            issues.Add(Error("invalid-step-array", "Il flusso deve essere un array di step.", path));
            return;
        }
        var preparedAttacks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < steps.Count; index++)
        {
            var stepPath = $"{path}/{index}";
            var step = steps[index];
            if (step is JsonArray action)
            {
                var actionId = action.Count > 0 ? Text(action[0]) : null;
                if (string.IsNullOrWhiteSpace(actionId))
                {
                    issues.Add(Error("invalid-action", "Uno step azione deve iniziare con un ID testuale.", stepPath));
                }
                else if (actionId.Equals("wait", StringComparison.OrdinalIgnoreCase) &&
                    (action.Count < 2 || !TryNonNegativeInteger(action[1])))
                {
                    issues.Add(Error("invalid-wait", "wait richiede un numero intero di frame non negativo.", stepPath));
                }
                else if (actionId.Equals("combat.prepareAttack", StringComparison.OrdinalIgnoreCase))
                {
                    var attackId = action.Count > 1 && action[1] is JsonObject prepareConfig
                        ? Text(prepareConfig["attackId"]) ?? Text(prepareConfig["preparedAttackId"])
                        : null;
                    if (string.IsNullOrWhiteSpace(attackId))
                    {
                        issues.Add(Error("missing-attack-id", "combat.prepareAttack richiede attackId.", stepPath));
                    }
                    else if (!preparedAttacks.TryAdd(attackId, index))
                    {
                        issues.Add(Error("duplicate-prepared-attack", $"L'attacco preparato '{attackId}' è già attivo in questa sequenza.", stepPath));
                    }
                }
                else if (actionId.Equals("combat.commitAttack", StringComparison.OrdinalIgnoreCase) ||
                    actionId.Equals("combat.cancelAttack", StringComparison.OrdinalIgnoreCase))
                {
                    var attackId = action.Count > 1 && action[1] is JsonObject commitConfig
                        ? Text(commitConfig["attackId"]) ?? Text(commitConfig["preparedAttackId"])
                        : null;
                    if (string.IsNullOrWhiteSpace(attackId))
                    {
                        issues.Add(Error("missing-attack-id", $"{actionId} richiede attackId.", stepPath));
                    }
                    else if (!preparedAttacks.Remove(attackId))
                    {
                        issues.Add(Error("unmatched-attack-lifecycle", $"L'attacco '{attackId}' viene risolto senza un prepare precedente.", stepPath));
                    }
                }
                continue;
            }
            if (step is JsonObject control &&
                (control.ContainsKey("waitUntil") ||
                    control.ContainsKey("sequence") ||
                    control.ContainsKey("repeatSequence")))
            {
                continue;
            }
            issues.Add(Error("invalid-step", "Lo step deve essere un'azione o un controllo riconosciuto.", stepPath));
        }
        foreach (var (attackId, prepareIndex) in preparedAttacks)
        {
            issues.Add(Error(
                "unresolved-prepared-attack",
                $"L'attacco preparato '{attackId}' non viene né risolto né annullato.",
                $"{path}/{prepareIndex}"));
        }
    }

    private static bool TryNonNegativeInteger(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<int>(out var result) && result >= 0;

    private static bool HasText(JsonObject value, string property) =>
        !string.IsNullOrWhiteSpace(Text(value[property]));

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Pointer(string value) => FusionBossEditSession.EscapePointerSegment(value);

    private static DocumentValidationIssue Error(string code, string message, string target) => new()
    {
        Severity = DocumentValidationSeverity.Error,
        Code = code,
        Message = message,
        Target = target,
    };

    private static DocumentValidationIssue Error(string code, string message) =>
        Error(code, message, string.Empty);
}
