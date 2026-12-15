using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Editing;

/// <summary>Esito di una verifica su una modifica: consentita, oppure negata con il motivo e le baseline coinvolte.</summary>
public sealed record EditDecision(bool Allowed, string Reason, IReadOnlyList<string> Baselines)
{
    public static EditDecision Allow { get; } = new(true, string.Empty, []);

    public static EditDecision Deny(string reason, IReadOnlyList<string>? baselines = null) => new(false, reason, baselines ?? []);
}

/// <summary>
/// Regola applicata dal servizio di modifica a ogni singola modifica, qualunque vista la richieda: non è
/// una convenzione della UI. Una modifica negata non cambia nulla.
/// </summary>
public interface IEditGuard
{
    EditDecision Evaluate(DocumentEditSession session, int recordId, string propertyPath, JsonNode? oldValue, JsonNode? newValue);
}

/// <summary>Raccoglie le modifiche in gesti e decide quando Annulla/Ripeti sono possibili (store condiviso).</summary>
public interface IEditRecorder
{
    void Recorded(DocumentEditSession session, string provenance);

    bool CanUndo(DocumentEditSession session);

    bool CanRedo(DocumentEditSession session);

    bool Undo(DocumentEditSession session);

    bool Redo(DocumentEditSession session);
}

/// <summary>Una modifica già nella cronologia di una sessione, per ripeterla con le stesse verifiche.</summary>
public sealed record EditCommandInfo(int RecordId, string PropertyPath, JsonNode? OldValue, JsonNode? NewValue);
