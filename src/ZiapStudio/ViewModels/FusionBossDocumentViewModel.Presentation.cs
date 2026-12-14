using System.Text.Json.Nodes;
using ZiapStudio.Core.Fusion.Bosses;

namespace ZiapStudio.ViewModels;

/// <summary>Sezioni principali del workspace, nell'ordine in cui si lavora a uno scontro.</summary>
public enum FusionBossSection
{
    Overview,
    Boss,
    Sequences,
    Arena,
    Checks,
    Advanced,
}

/// <summary>Moduli tecnici raccolti nella sezione Avanzate.</summary>
public enum FusionBossAdvancedModule
{
    ExecutionGraph,
    StepData,
    RuntimeReview,
    WorkspaceData,
}

public enum FusionBossHealth
{
    Healthy,
    Attention,
    Problem,
}

/// <summary>
/// Stato di navigazione da ripristinare quando il documento viene ricaricato dopo un
/// salvataggio: senza, ogni salvataggio riporterebbe l'utente alla Panoramica.
/// </summary>
public sealed record FusionBossViewState(
    FusionBossSection Section,
    FusionBossAdvancedModule AdvancedModule,
    bool IsEditing,
    bool ShowSupportSequences,
    string? EncounterId,
    string? PhaseId,
    string? SequenceId,
    int? StepIndex,
    string? EntityId = null);

public sealed partial class FusionBossDocumentViewModel
{
    private FusionBossSection _activeSection = FusionBossSection.Overview;
    private FusionBossAdvancedModule _activeAdvancedModule = FusionBossAdvancedModule.ExecutionGraph;
    private bool _isEditing;
    private bool _showSupportSequences;
    private string _playtestStatusText = string.Empty;
    private bool _playtestStatusIsError;

    /// <summary>Azione di salvataggio fornita dalla shell (stessa del comando Salva globale).</summary>
    public Func<Task>? SaveHandler { get; set; }

    // ---- Navigazione tra sezioni ---------------------------------------------------------

    public FusionBossSection ActiveSection
    {
        get => _activeSection;
        set
        {
            if (_activeSection == value)
            {
                return;
            }
            CommitPendingEdits();
            _activeSection = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOverviewActive));
            OnPropertyChanged(nameof(IsBossActive));
            OnPropertyChanged(nameof(IsSequencesActive));
            OnPropertyChanged(nameof(IsArenaActive));
            OnPropertyChanged(nameof(IsChecksActive));
            OnPropertyChanged(nameof(IsAdvancedActive));
            OnPropertyChanged(nameof(ShowFocusBar));
            OnPropertyChanged(nameof(ShowSequencePicker));
        }
    }

    public bool IsOverviewActive => _activeSection == FusionBossSection.Overview;

    public bool IsBossActive => _activeSection == FusionBossSection.Boss;

    public bool IsSequencesActive => _activeSection == FusionBossSection.Sequences;

    public bool IsArenaActive => _activeSection == FusionBossSection.Arena;

    public bool IsChecksActive => _activeSection == FusionBossSection.Checks;

    public bool IsAdvancedActive => _activeSection == FusionBossSection.Advanced;

    /// <summary>Fase e sequenza correnti si scelgono in un solo punto, non in ogni scheda.</summary>
    public bool ShowFocusBar => _activeSection is FusionBossSection.Sequences or
        FusionBossSection.Arena or
        FusionBossSection.Advanced;

    /// <summary>Nella sezione Sequenze l'elenco a sinistra sceglie già la sequenza.</summary>
    public bool ShowSequencePicker => _activeSection is FusionBossSection.Arena or
        FusionBossSection.Advanced;

    public FusionBossAdvancedModule ActiveAdvancedModule
    {
        get => _activeAdvancedModule;
        set
        {
            if (_activeAdvancedModule == value)
            {
                return;
            }
            _activeAdvancedModule = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsExecutionGraphModuleActive));
            OnPropertyChanged(nameof(IsStepDataModuleActive));
            OnPropertyChanged(nameof(IsRuntimeReviewModuleActive));
            OnPropertyChanged(nameof(IsWorkspaceDataModuleActive));
        }
    }

    public bool IsExecutionGraphModuleActive =>
        _activeAdvancedModule == FusionBossAdvancedModule.ExecutionGraph;

    public bool IsStepDataModuleActive => _activeAdvancedModule == FusionBossAdvancedModule.StepData;

    public bool IsRuntimeReviewModuleActive =>
        _activeAdvancedModule == FusionBossAdvancedModule.RuntimeReview;

    public bool IsWorkspaceDataModuleActive =>
        _activeAdvancedModule == FusionBossAdvancedModule.WorkspaceData;

    public void ShowSection(FusionBossSection section) => ActiveSection = section;

    public void ShowAdvancedModule(FusionBossAdvancedModule module)
    {
        ActiveAdvancedModule = module;
        ActiveSection = FusionBossSection.Advanced;
    }

    /// <summary>Apre una sequenza nella sezione Sequenze.</summary>
    public void ShowSequence(FusionBossSequenceViewModel? sequence)
    {
        if (sequence is null)
        {
            return;
        }
        if (sequence.IsSupport)
        {
            ShowSupportSequences = true;
        }
        SelectedSequence = sequence;
        ActiveSection = FusionBossSection.Sequences;
    }

    /// <summary>Sceglie una fase (da grafo, elenco delle transizioni o breadcrumb).</summary>
    public void ShowPhase(FusionBossPhaseViewModel? phase)
    {
        if (phase is not null)
        {
            SelectedPhase = phase;
        }
    }

    // ---- Intestazione e stato di salute --------------------------------------------------

    public string HeaderTitle => SelectedEncounter?.DisplayName ?? "Nessuno scontro disponibile";

    public bool HasEncounters => Encounters.Count > 0;

    public bool HasMultipleEncounters => Encounters.Count > 1;

    public string EncounterSwitcherHint => Encounters.Count > 1
        ? $"Scegli tra {Encounters.Count} scontri"
        : "Questo progetto ha un solo scontro";

    public string PhaseCountLabel => SelectedEncounter is { } encounter
        ? Plural(encounter.Phases.Count, "fase", "fasi")
        : string.Empty;

    public string SequenceCountLabel => SelectedEncounter is { } encounter
        ? Plural(
            encounter.Phases.Sum(phase => phase.Sequences.Count(sequence => !sequence.IsHook)),
            "sequenza",
            "sequenze")
        : string.Empty;

    public string ArenaLabel => SelectedArena is { } arena
        ? $"Arena: {arena.DisplayName}"
        : "Nessuna arena collegata";

    public FusionBossHealth Health => Document.ErrorCount > 0
        ? FusionBossHealth.Problem
        : Document.WarningCount > 0
            ? FusionBossHealth.Attention
            : FusionBossHealth.Healthy;

    public string HealthTitle => Health switch
    {
        FusionBossHealth.Problem => Plural(Document.ErrorCount, "errore", "errori") + " da correggere",
        FusionBossHealth.Attention => Plural(Document.WarningCount, "avviso", "avvisi") + " da controllare",
        _ => "Tutto a posto",
    };

    public string HealthDetail => Health switch
    {
        FusionBossHealth.Healthy => "I dati degli scontri sono coerenti: nessun errore e nessun avviso.",
        FusionBossHealth.Attention => "Niente blocca lo scontro, ma conviene dare un'occhiata ai punti segnalati.",
        _ => "Alcuni dati non sono validi: lo scontro potrebbe non funzionare finché non li correggi.",
    };

    public string HealthGlyph => Health switch
    {
        FusionBossHealth.Problem => "",
        FusionBossHealth.Attention => "",
        _ => "",
    };

    public bool IsHealthy => Health == FusionBossHealth.Healthy;

    public FusionBossTone HealthTone => Health switch
    {
        FusionBossHealth.Problem => FusionBossTone.Danger,
        FusionBossHealth.Attention => FusionBossTone.Caution,
        _ => FusionBossTone.Success,
    };

    public string ChecksTabText
    {
        get
        {
            var count = Document.ErrorCount + Document.WarningCount;
            return count > 0 ? $"Controlli ({count})" : "Controlli";
        }
    }

    // ---- Sequenze: elenco semplice e automatismi -----------------------------------------

    /// <summary>
    /// Le sequenze che raccontano qualcosa (attacchi, schemi, hook di fase). Gli
    /// automatismi senza nome né descrizione compaiono solo su richiesta o in Avanzate.
    /// </summary>
    public IReadOnlyList<FusionBossSequenceViewModel> VisibleSequences => SelectedPhase is null
        ? []
        : SelectedPhase.Sequences
            .Where(sequence => !sequence.IsSupport || ShowSupportSequences)
            .ToArray();

    public int SupportSequenceCount => SelectedPhase?.Sequences.Count(sequence => sequence.IsSupport) ?? 0;

    public bool HasSupportSequences => SupportSequenceCount > 0;

    public string SupportSequenceToggleText => $"Mostra anche gli automatismi ({SupportSequenceCount})";

    public bool ShowSupportSequences
    {
        get => _showSupportSequences;
        set
        {
            if (_showSupportSequences == value)
            {
                return;
            }
            _showSupportSequences = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VisibleSequences));
            if (!value && SelectedSequence is { IsSupport: true } &&
                VisibleSequences.FirstOrDefault() is { } fallback)
            {
                SelectedSequence = fallback;
            }
        }
    }

    public bool HasVisibleSequences => VisibleSequences.Count > 0;

    /// <summary>Una sequenza istantanea non ha niente da mostrare su una linea del tempo.</summary>
    public bool HasMeaningfulTimeline => SelectedSequence is not null && TimelineMaximumFrame > 6;

    public string TimelineAxisUnitText => "Il tempo è espresso in secondi di gioco.";

    public string SelectedSequenceTimelineHint => SelectedSequence is null
        ? string.Empty
        : HasMeaningfulTimeline
            ? "Le barre rosse sono gli attacchi, quelle grigie le attese; le icone sono le azioni. " +
                "Clicca un punto per vedere cosa succede in quel momento: con ← e → ti sposti nel tempo."
            : "Questa sequenza avviene tutta in un istante: non c'è una linea del tempo da mostrare.";

    /// <summary>
    /// Posizione del cursore in secondi: «2,5 s di 12 s». Dopo un'attesa che dipende dal gioco
    /// il momento non è esatto, e lo si dice con «≥».
    /// </summary>
    public string PreviewTimeText
    {
        get
        {
            var current = FusionBossLanguage.FormatSeconds(PreviewFrame);
            var total = FusionBossLanguage.FormatSeconds(TimelineMaximumFrame);
            var isInexact = TimelineFirstInexactFrame is int firstInexactFrame &&
                PreviewFrame >= firstInexactFrame;
            return isInexact ? $"≥ {current} di {total}" : $"{current} di {total}";
        }
    }

    // ---- Modifica ---------------------------------------------------------------------

    /// <summary>
    /// Attiva i campi modificabili. Le modifiche si registrano in memoria man mano che si
    /// scrive e finiscono su disco con Salva (Ctrl+S).
    /// </summary>
    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            var next = value && CanAuthor;
            if (_isEditing == next)
            {
                return;
            }
            if (!next)
            {
                CommitPendingEdits();
            }
            _isEditing = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsReadingOnly));
            OnPropertyChanged(nameof(IsEditingSequence));
        }
    }

    public bool IsReadingOnly => !_isEditing;

    /// <summary>Si sta modificando e la sequenza scelta ha campi propri (non è un hook di fase).</summary>
    public bool IsEditingSequence => _isEditing && CanEditSelectedSequence;

    public string EditToggleTooltip => CanAuthor
        ? "Attiva la modifica di nomi, descrizioni e obiettivi. I dati del boss si cambiano direttamente nella sezione Boss. Le modifiche restano in memoria finché non salvi (Ctrl+S)."
        : "La modifica non è disponibile: FusionEncounters.json non è un JSON valido.";

    public string UnsavedChangesText => EditorIsDirty
        ? "Modifiche non salvate"
        : string.Empty;

    /// <summary>
    /// Registra nella sessione le modifiche digitate ma non ancora applicate. Va chiamato
    /// prima di cambiare selezione o salvare, così nessun testo scritto va perso.
    /// </summary>
    public bool HasPendingEdits => HasPendingPhaseEdits() || HasPendingSequenceEdits() || Combat.HasPendingEdits;

    public bool CommitPendingEdits()
    {
        if (_editSession is null)
        {
            return false;
        }
        var changed = false;
        if (HasPendingPhaseEdits())
        {
            ApplyPhaseEdits();
            changed = true;
        }
        if (HasPendingSequenceEdits())
        {
            ApplySequenceEdits();
            changed = true;
        }
        changed |= Combat.CommitPending();
        return changed;
    }

    private bool HasPendingPhaseEdits() => _editorPhasePointer is { } pointer &&
        (EditorPhaseDisplayName != ReadEditorText(pointer, "displayName") ||
            EditorPhaseSummary != ReadEditorText(pointer, "summary") ||
            EditorPhasePlayerGoal != ReadEditorText(pointer, "playerGoal") ||
            EditorPhaseDesignerIntent != ReadEditorText(pointer, "designerIntent"));

    private bool HasPendingSequenceEdits() => _editorSequencePointer is { } pointer &&
        (EditorSequenceDisplayName != ReadEditorText(pointer, "displayName") ||
            EditorSequenceSummary != ReadEditorText(pointer, "summary") ||
            EditorSequencePlayerGoal != ReadEditorText(pointer, "playerGoal") ||
            EditorSequenceDesignerIntent != ReadEditorText(pointer, "designerIntent"));

    /// <summary>Salva usando lo stesso percorso del comando Salva della shell.</summary>
    public async Task SaveAsync()
    {
        CommitPendingEdits();
        if (SaveHandler is { } handler)
        {
            await handler();
        }
    }

    // ---- Prova in gioco ---------------------------------------------------------------

    public bool CanPlaytest => SelectedArena is not null && SelectedMap is not null;

    public string PlaytestTooltip => CanPlaytest
        ? "Avvia il gioco direttamente in questa arena, con una nuova partita di prova."
        : "Scegli un'arena e una mappa per poter avviare la prova.";

    public string PlaytestStatusText
    {
        get => _playtestStatusText;
        private set => SetProperty(ref _playtestStatusText, value);
    }

    public bool PlaytestStatusIsError => _playtestStatusIsError;

    public bool HasPlaytestStatus => !string.IsNullOrWhiteSpace(_playtestStatusText);

    public void SetPlaytestStatus(string text, bool isError = false)
    {
        _playtestStatusIsError = isError;
        PlaytestStatusText = text;
        OnPropertyChanged(nameof(PlaytestStatusIsError));
        OnPropertyChanged(nameof(HasPlaytestStatus));
    }

    // ---- Arena -------------------------------------------------------------------------------

    /// <summary>Le arene dello scontro scelto; se nessuna è collegata, l'elenco completo.</summary>
    public IReadOnlyList<FusionBossArenaViewModel> EncounterArenas
    {
        get
        {
            if (SelectedEncounter is null)
            {
                return Arenas;
            }
            var matching = Arenas
                .Where(arena => arena.EncounterId.Equals(
                    SelectedEncounter.Id,
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return matching.Length > 0 ? matching : Arenas;
        }
    }

    public bool HasMultipleArenas => EncounterArenas.Count > 1;

    public bool HasArenaMap => SelectedMap is not null;

    // ---- Esito dei playtest registrati ----------------------------------------------------

    private CancellationTokenSource? _traceLoadCancellation;

    /// <summary>
    /// Rilegge i trace dalle partite di prova. Se una lettura è già in corso viene annullata:
    /// vale sempre l'ultima richiesta.
    /// </summary>
    public async Task ReloadRuntimeTracesAsync()
    {
        _traceLoadCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _traceLoadCancellation = cancellation;
        try
        {
            var result = await _runtimeTraceService.LoadAsync(ProjectPath, cancellation.Token);
            if (!cancellation.IsCancellationRequested)
            {
                ApplyRuntimeTraceLoadResult(result);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (!cancellation.IsCancellationRequested)
            {
                ApplyRuntimeTraceLoadResult(new FusionRuntimeTraceLoadResult
                {
                    Errors = [$"Impossibile leggere le prove registrate: {exception.Message}"],
                });
            }
        }
        finally
        {
            if (ReferenceEquals(_traceLoadCancellation, cancellation))
            {
                _traceLoadCancellation = null;
            }
            cancellation.Dispose();
        }
    }

    public bool HasRuntimeTraces => RuntimeTraces.Count > 0;

    public bool HasRuntimeComparison => RuntimeTraceAnalysis is { Attacks.Count: > 0 };

    /// <summary>Solo gli attacchi che non coincidono: è ciò che interessa a chi non indaga i frame.</summary>
    public IReadOnlyList<FusionRuntimeAttackComparisonViewModel> RuntimeProblemComparisons =>
        RuntimeTraceAnalysis is null
            ? []
            : RuntimeTraceAnalysis.Attacks
                .Where(comparison => comparison.Status != FusionRuntimeFidelityStatus.Aligned)
                .OrderBy(comparison => RuntimeStatusSortOrder(comparison.Status))
                .ThenBy(comparison => comparison.ExpectedExecutionFrame)
                .Select(comparison => new FusionRuntimeAttackComparisonViewModel(
                    comparison,
                    SkillNameFor(comparison.SkillId)))
                .ToArray();

    private string? SkillNameFor(int skillId) => Document.AttackGeometries
        .FirstOrDefault(geometry => geometry.SkillId == skillId)?.SkillName;

    public string PlaytestReviewHeadline
    {
        get
        {
            if (!HasRuntimeTraces)
            {
                return "Nessuna prova registrata";
            }
            if (SelectedRuntimeTrace is null)
            {
                return "Scegli una prova registrata";
            }
            if (RuntimeTraceAnalysis is null || RuntimeTraceAnalysis.Events.Count == 0)
            {
                return "Questa sequenza non compare nella prova";
            }
            var attacks = RuntimeTraceAnalysis.Attacks.Count;
            if (attacks == 0)
            {
                return "La sequenza non contiene attacchi da confrontare";
            }
            var problems = attacks - RuntimeAlignedCount;
            return problems == 0
                ? $"Tutti gli attacchi coincidono ({attacks})"
                : $"{problems} su {attacks} attacchi da controllare";
        }
    }

    public string PlaytestReviewDetail
    {
        get
        {
            if (!HasRuntimeTraces)
            {
                return "Usa «Prova in gioco»: quando la partita di prova finisce, qui vedrai se " +
                    "gli attacchi sono partiti quando e dove li hai disegnati.";
            }
            if (SelectedRuntimeTrace is null)
            {
                return "Scegli una prova nella sezione Arena per confrontarla con lo scontro.";
            }
            if (RuntimeTraceAnalysis is null || RuntimeTraceAnalysis.Events.Count == 0)
            {
                return "Prova a scegliere un'altra sequenza, oppure una prova in cui questa sequenza sia partita.";
            }
            return $"Prova del {SelectedRuntimeTrace.StartedText}. Confrontiamo tempi e posizioni " +
                "degli attacchi con quanto previsto dall'anteprima.";
        }
    }

    private void NotifyRuntimeReviewChanged()
    {
        OnPropertyChanged(nameof(HasRuntimeTraces));
        OnPropertyChanged(nameof(HasRuntimeComparison));
        OnPropertyChanged(nameof(RuntimeProblemComparisons));
        OnPropertyChanged(nameof(PlaytestReviewHeadline));
        OnPropertyChanged(nameof(PlaytestReviewDetail));
    }

    // ---- Navigazione da diagnostica e Pre-Flight -------------------------------------------

    private bool TryNavigateToArena(string arenaId)
    {
        var arena = Arenas.FirstOrDefault(candidate =>
            candidate.Id.Equals(arenaId, StringComparison.OrdinalIgnoreCase));
        if (arena is null)
        {
            return false;
        }
        var encounter = Encounters.FirstOrDefault(candidate =>
            candidate.Id.Equals(arena.EncounterId, StringComparison.OrdinalIgnoreCase));
        if (encounter is not null && !ReferenceEquals(SelectedEncounter, encounter))
        {
            SelectedEncounter = encounter;
        }
        SelectedArena = arena;
        ActiveSection = FusionBossSection.Arena;
        return true;
    }

    // ---- Stato di vista da ripristinare dopo il salvataggio ----------------------------------

    public FusionBossViewState CaptureViewState() => new(
        ActiveSection,
        ActiveAdvancedModule,
        IsEditing,
        ShowSupportSequences,
        SelectedEncounter?.Id,
        SelectedPhase?.Id,
        SelectedSequence?.Id,
        SelectedTimelineStep?.Step.Index,
        Combat.SelectedEntityId);

    public void RestoreViewState(FusionBossViewState? state)
    {
        if (state is null)
        {
            return;
        }
        if (state.EncounterId is not null)
        {
            SelectedEncounter = Encounters.FirstOrDefault(encounter =>
                encounter.Id.Equals(state.EncounterId, StringComparison.OrdinalIgnoreCase)) ??
                SelectedEncounter;
        }
        if (state.PhaseId is not null)
        {
            SelectedPhase = Phases.FirstOrDefault(phase =>
                phase.Id.Equals(state.PhaseId, StringComparison.OrdinalIgnoreCase)) ??
                SelectedPhase;
        }
        ShowSupportSequences = state.ShowSupportSequences;
        if (state.SequenceId is not null)
        {
            SelectedSequence = Sequences.FirstOrDefault(sequence =>
                sequence.Id.Equals(state.SequenceId, StringComparison.OrdinalIgnoreCase)) ??
                SelectedSequence;
        }
        if (state.StepIndex is { } stepIndex)
        {
            SelectedTimelineStep = TimelineSteps.FirstOrDefault(step => step.Step.Index == stepIndex) ??
                SelectedTimelineStep;
        }
        Combat.SelectEntity(state.EntityId);
        ActiveAdvancedModule = state.AdvancedModule;
        ActiveSection = state.Section;
        IsEditing = state.IsEditing;
    }

    /// <summary>Apre la sezione Boss sul boss o sul nemico a cui si riferisce un controllo.</summary>
    private bool TryNavigateToCombat(string collection, string recordId)
    {
        FusionBossEncounterViewModel? encounter = null;
        string? entityId = null;
        if (collection.Equals("bosses", StringComparison.OrdinalIgnoreCase))
        {
            encounter = Encounters.FirstOrDefault(candidate =>
                candidate.Encounter.BossId.Equals(recordId, StringComparison.OrdinalIgnoreCase));
        }
        else if (collection.Equals("enemies", StringComparison.OrdinalIgnoreCase))
        {
            var link = Document.EncounterEntities.FirstOrDefault(candidate =>
                candidate.EntityId.Equals(recordId, StringComparison.OrdinalIgnoreCase));
            encounter = link is null
                ? null
                : Encounters.FirstOrDefault(candidate =>
                    candidate.Id.Equals(link.EncounterId, StringComparison.OrdinalIgnoreCase));
            entityId = link?.EntityId;
        }
        if (encounter is null)
        {
            return false;
        }
        if (!ReferenceEquals(SelectedEncounter, encounter))
        {
            SelectedEncounter = encounter;
        }
        Combat.SelectEntity(entityId);
        ActiveSection = FusionBossSection.Boss;
        return true;
    }

    // ---- Notifiche di contesto, chiamate dai setter di selezione -----------------------------

    private void OnEncounterContextChanged()
    {
        OnPropertyChanged(nameof(HeaderTitle));
        OnPropertyChanged(nameof(PhaseCountLabel));
        OnPropertyChanged(nameof(SequenceCountLabel));
        OnPropertyChanged(nameof(HasEncounters));
        OnPropertyChanged(nameof(EncounterArenas));
        OnPropertyChanged(nameof(HasMultipleArenas));
    }

    private void OnPhaseContextChanged()
    {
        OnPropertyChanged(nameof(VisibleSequences));
        OnPropertyChanged(nameof(SupportSequenceCount));
        OnPropertyChanged(nameof(HasSupportSequences));
        OnPropertyChanged(nameof(SupportSequenceToggleText));
        OnPropertyChanged(nameof(HasVisibleSequences));
    }

    private void OnSequenceContextChanged()
    {
        OnPropertyChanged(nameof(HasMeaningfulTimeline));
        OnPropertyChanged(nameof(SelectedSequenceTimelineHint));
    }

    private void OnArenaContextChanged()
    {
        OnPropertyChanged(nameof(ArenaLabel));
        OnPropertyChanged(nameof(CanPlaytest));
        OnPropertyChanged(nameof(PlaytestTooltip));
    }

    private void OnMapContextChanged()
    {
        OnPropertyChanged(nameof(HasArenaMap));
        OnPropertyChanged(nameof(CanPlaytest));
        OnPropertyChanged(nameof(PlaytestTooltip));
        OnPropertyChanged(nameof(HasMeaningfulTimeline));
    }

    // ---- Utilità ----------------------------------------------------------------------------

    internal static string Plural(int count, string singular, string plural) =>
        count == 1 ? $"1 {singular}" : $"{count} {plural}";

    /// <summary>
    /// Scrive un campo di testo solo se serve: un campo mai compilato e lasciato vuoto non
    /// deve comparire come <c>""</c> nel file dei contratti.
    /// </summary>
    private void AddTextChange(
        List<(string Pointer, JsonNode? Value)> changes,
        string pointer,
        string text)
    {
        if (_editSession?.GetValue(pointer) is null && string.IsNullOrEmpty(text))
        {
            return;
        }
        changes.Add((pointer, JsonValue.Create(text)));
    }
}
