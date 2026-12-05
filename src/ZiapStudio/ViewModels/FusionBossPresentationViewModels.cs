using ZiapStudio.Core.Fusion.Bosses;

namespace ZiapStudio.ViewModels;

/// <summary>Che ruolo ha una fase nello scontro: serve a scegliere icona e testo, non logica.</summary>
public enum FusionBossPhaseKind
{
    Active,
    Victory,
    Failure,
    Ending,
}

/// <summary>
/// Tono di una tessera o di un badge. I colori vivaci sono riservati a ciò che richiede
/// attenzione: attacchi, errori, avvisi, esiti positivi; tutto il resto resta neutro.
/// </summary>
public enum FusionBossTone
{
    Neutral,
    Danger,
    Success,
    Caution,
    Accent,
}

/// <summary>Glifi Segoe Fluent Icons usati dal workspace Boss Battle.</summary>
internal static class FusionBossGlyphs
{
    public const string Attack = "";
    public const string Loop = "";
    public const string Gear = "";
    public const string List = "";
    public const string Enter = "";
    public const string Exit = "";
    public const string Flag = "";
    public const string Success = "";
    public const string Error = "";
    public const string Warning = "";
    public const string Info = "";
    public const string Neutral = "";

    public static string ForCategory(string category, FusionBossTimelineStepKind kind)
    {
        switch (category.Trim().ToLowerInvariant())
        {
            case "movimento":
                return "";
            case "combattimento":
                return Attack;
            case "presentazione":
            case "regia":
                return "";
            case "interfaccia":
                return "";
            case "flusso":
                return "";
            case "stato":
                return "";
            case "meccanica":
                return Gear;
            case "tempo":
                return "";
            case "sincronizzazione":
                return "";
        }

        return kind switch
        {
            FusionBossTimelineStepKind.Wait => "",
            FusionBossTimelineStepKind.WaitUntil => "",
            FusionBossTimelineStepKind.Sequence => "",
            FusionBossTimelineStepKind.RepeatSequence => Loop,
            FusionBossTimelineStepKind.Guard => "",
            _ => Neutral,
        };
    }
}

public sealed partial class FusionBossEncounterViewModel
{
    /// <summary>
    /// La fase da mostrare all'apertura: la prima che contiene davvero qualcosa da vedere.
    /// L'ingresso nell'arena è spesso quasi vuoto e farebbe iniziare tutto da una schermata muta.
    /// </summary>
    public FusionBossPhaseViewModel? DefaultPhase =>
        Phases.FirstOrDefault(phase => phase.Kind == FusionBossPhaseKind.Active &&
            phase.Phase.Sequences.Count > 0) ??
        Phases.FirstOrDefault(phase => phase.IsInitial) ??
        Phases.FirstOrDefault();

    public string BossDisplayText => string.IsNullOrWhiteSpace(Encounter.BossId)
        ? string.Empty
        : $"Boss: {Encounter.BossId}";

    public bool HasAuthoredName => !string.IsNullOrWhiteSpace(Encounter.DisplayName) &&
        !Encounter.DisplayName.Equals(Encounter.Id, StringComparison.OrdinalIgnoreCase);
}

public sealed partial class FusionBossPhaseViewModel
{
    private IReadOnlyList<FusionBossTransitionViewModel> _transitionItems = [];

    public bool HasAuthoredName => !string.IsNullOrWhiteSpace(Phase.DisplayName) &&
        !Phase.DisplayName.Equals(Phase.Id, StringComparison.OrdinalIgnoreCase);

    public bool IsDocumented => !string.IsNullOrWhiteSpace(Phase.Summary) ||
        !string.IsNullOrWhiteSpace(Phase.PlayerGoal) ||
        !string.IsNullOrWhiteSpace(Phase.DesignerIntent);

    /// <summary>Il titolo è ricavato dall'ID e nessuna traduzione fissa lo rende leggibile.</summary>
    public bool NeedsName => !HasAuthoredName && !FusionBossLanguage.HasKnownPhaseName(Phase.Id);

    public string NameHint => NeedsName
        ? $"Il nome è ricavato dall'identificativo «{Phase.Id}». Con «Modifica» puoi sceglierne uno più chiaro."
        : string.Empty;

    public FusionBossPhaseKind Kind
    {
        get
        {
            if (Phase.Transitions.Count > 0 || Phase.Sequences.Count > 0)
            {
                return FusionBossPhaseKind.Active;
            }
            var id = Phase.Id.ToLowerInvariant();
            if (id.Contains("victory") || id.Contains("win") || id.Contains("success"))
            {
                return FusionBossPhaseKind.Victory;
            }
            if (id.Contains("fail") || id.Contains("defeat") || id.Contains("lose") || id.Contains("lost"))
            {
                return FusionBossPhaseKind.Failure;
            }
            // Una fase senza sequenze e senza uscite che non è né vittoria né sconfitta
            // è comunque un punto d'arrivo; l'ingresso nell'arena ha sempre almeno un'uscita.
            return Phase.OnEnterSteps.Count > 0 || Phase.OnExitSteps.Count > 0
                ? FusionBossPhaseKind.Active
                : FusionBossPhaseKind.Ending;
        }
    }

    public bool IsTerminal => Kind != FusionBossPhaseKind.Active;

    public string KindGlyph => Kind switch
    {
        FusionBossPhaseKind.Victory => FusionBossGlyphs.Success,
        FusionBossPhaseKind.Failure => FusionBossGlyphs.Error,
        FusionBossPhaseKind.Ending => FusionBossGlyphs.Flag,
        _ => FusionBossGlyphs.Attack,
    };

    /// <summary>Etichetta mostrata solo per i punti d'arrivo; le fasi attive non ne hanno bisogno.</summary>
    public string KindLabel => Kind switch
    {
        FusionBossPhaseKind.Victory => "Lo scontro finisce con la vittoria",
        FusionBossPhaseKind.Failure => "Lo scontro finisce con la sconfitta",
        FusionBossPhaseKind.Ending => "Lo scontro finisce qui",
        _ => string.Empty,
    };

    public string ShortKindLabel => Kind switch
    {
        FusionBossPhaseKind.Victory => "Vittoria",
        FusionBossPhaseKind.Failure => "Sconfitta",
        FusionBossPhaseKind.Ending => "Fine",
        _ => string.Empty,
    };

    public bool HasKindLabel => IsTerminal;

    public FusionBossTone Tone => Kind switch
    {
        FusionBossPhaseKind.Victory => FusionBossTone.Success,
        FusionBossPhaseKind.Failure => FusionBossTone.Danger,
        _ => FusionBossTone.Neutral,
    };

    public string StartChipText => IsInitial ? "Inizio dello scontro" : string.Empty;

    /// <summary>Sequenze con un racconto (attacchi, schemi, hook): senza gli automatismi.</summary>
    public IReadOnlyList<FusionBossSequenceViewModel> StorySequences => Sequences
        .Where(sequence => !sequence.IsSupport && !sequence.IsHook)
        .ToArray();

    public bool HasStorySequences => StorySequences.Count > 0;

    public FusionBossSequenceViewModel? DefaultSequence =>
        Sequences.FirstOrDefault(sequence => !sequence.IsHook && !sequence.IsSupport) ??
        Sequences.FirstOrDefault(sequence => !sequence.IsHook) ??
        Sequences.FirstOrDefault();

    /// <summary>Riga sotto il nome nei riquadri del grafo.</summary>
    public string NodeSubtitle
    {
        get
        {
            if (IsTerminal)
            {
                return Kind switch
                {
                    FusionBossPhaseKind.Victory => "Il giocatore vince",
                    FusionBossPhaseKind.Failure => "Il giocatore perde",
                    _ => "Fine dello scontro",
                };
            }
            var count = StorySequences.Count;
            return count == 0
                ? Phase.OnEnterSteps.Count > 0 ? "Solo azioni d'ingresso" : "Nessuna sequenza"
                : FusionBossDocumentViewModel.Plural(count, "sequenza", "sequenze");
        }
    }

    public string SummaryDisplayText => Phase.Summary;

    public string PlayerGoalDisplayText => Phase.PlayerGoal;

    public string DesignerIntentDisplayText => Phase.DesignerIntent;

    public bool HasSummary => !string.IsNullOrWhiteSpace(Phase.Summary);

    public bool HasPlayerGoal => !string.IsNullOrWhiteSpace(Phase.PlayerGoal);

    public bool HasDesignerIntent => !string.IsNullOrWhiteSpace(Phase.DesignerIntent);

    public string MissingDescriptionHint => IsDocumented
        ? string.Empty
        : "Nessuna descrizione scritta per questa fase. Attiva «Modifica» per aggiungerne una.";

    public IReadOnlyList<FusionBossTransitionViewModel> TransitionItems => _transitionItems;

    public bool HasTransitions => _transitionItems.Count > 0;

    public string TransitionsEmptyText => IsTerminal
        ? "Qui lo scontro finisce: non ci sono altre fasi dopo questa."
        : "Nessuna uscita definita: da questa fase non si passa a nessun'altra.";

    public string TechnicalDetailsText
    {
        get
        {
            var lines = new List<string>
            {
                $"ID fase: {Phase.Id}",
                $"Azioni all'ingresso: {Phase.OnEnterSteps.Count}, all'uscita: {Phase.OnExitSteps.Count}",
                $"Sequenze: {Phase.Sequences.Count}, transizioni: {Phase.Transitions.Count}",
                $"Meccaniche: {MechanicsText}",
            };
            foreach (var transition in Phase.Transitions)
            {
                lines.Add($"→ {transition.TargetPhaseId}: {transition.ConditionSummary}");
            }
            return string.Join(Environment.NewLine, lines);
        }
    }

    internal void LinkTransitions(IReadOnlyList<FusionBossPhaseViewModel> phases)
    {
        _transitionItems = Phase.Transitions
            .Select(transition => new FusionBossTransitionViewModel(
                transition,
                phases.FirstOrDefault(candidate => candidate.Id.Equals(
                    transition.TargetPhaseId,
                    StringComparison.OrdinalIgnoreCase))))
            .ToArray();
    }
}

/// <summary>Un'uscita da una fase, scritta come frase: «Quando il boss viene sconfitto → Vittoria».</summary>
public sealed class FusionBossTransitionViewModel
{
    private readonly FusionBossTransitionDefinition _transition;

    public FusionBossTransitionViewModel(
        FusionBossTransitionDefinition transition,
        FusionBossPhaseViewModel? target)
    {
        _transition = transition;
        Target = target;
    }

    public FusionBossPhaseViewModel? Target { get; }

    public string TargetId => _transition.TargetPhaseId;

    public string TargetName => Target?.DisplayName ??
        FusionBossLanguage.PhaseFallbackName(_transition.TargetPhaseId);

    public bool IsMissingTarget => Target is null;

    public string ConditionText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_transition.ConditionDescription))
            {
                return _transition.ConditionDescription;
            }
            return string.IsNullOrWhiteSpace(_transition.ConditionSummary)
                ? "Sempre, appena la fase può terminare"
                : _transition.ConditionSummary;
        }
    }

    public string TechnicalText => _transition.ConditionSummary;

    public string TargetGlyph => Target?.KindGlyph ?? FusionBossGlyphs.Warning;

    public FusionBossTone Tone => Target is null ? FusionBossTone.Caution : Target.Tone;

    public string MissingTargetText => IsMissingTarget
        ? $"La fase «{_transition.TargetPhaseId}» non esiste."
        : string.Empty;
}

public sealed partial class FusionBossSequenceViewModel
{
    private static readonly HashSet<string> AttackActionIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "combat.cast",
        "combat.castVolley",
        "combat.prepareAttack",
        "alphaAbsMapSkill",
        "alphaAbsSkillBurst",
    };

    public bool IsHook => Sequence.SourceKind != FusionBossTimelineSourceKind.Sequence;

    public bool HasAttack => Steps.Any(step => step.IsAttackAction);

    public bool IsLoop => Steps.Any(step => step.Step.Kind == FusionBossTimelineStepKind.RepeatSequence);

    public bool IsNamed => !string.IsNullOrWhiteSpace(Sequence.DisplayName) &&
        !Sequence.DisplayName.Equals(Sequence.Id, StringComparison.OrdinalIgnoreCase);

    public bool IsDocumented => IsNamed || !string.IsNullOrWhiteSpace(Sequence.Summary);

    /// <summary>
    /// Automatismo interno: non attacca, non è un hook e nessuno gli ha dato un nome o una
    /// descrizione. È il caso dei «flow» che ripetono o sorvegliano altre sequenze.
    /// </summary>
    public bool IsSupport => !IsHook && !HasAttack && !IsDocumented;

    public string KindGlyph
    {
        get
        {
            if (Sequence.SourceKind == FusionBossTimelineSourceKind.PhaseEnter)
            {
                return FusionBossGlyphs.Enter;
            }
            if (Sequence.SourceKind == FusionBossTimelineSourceKind.PhaseExit)
            {
                return FusionBossGlyphs.Exit;
            }
            if (HasAttack)
            {
                return FusionBossGlyphs.Attack;
            }
            return IsLoop ? FusionBossGlyphs.Loop : IsSupport ? FusionBossGlyphs.Gear : FusionBossGlyphs.List;
        }
    }

    public string KindLabel
    {
        get
        {
            if (Sequence.SourceKind == FusionBossTimelineSourceKind.PhaseEnter)
            {
                return "All'ingresso della fase";
            }
            if (Sequence.SourceKind == FusionBossTimelineSourceKind.PhaseExit)
            {
                return "All'uscita dalla fase";
            }
            if (HasAttack)
            {
                return "Con attacchi";
            }
            return IsLoop ? "Si ripete" : IsSupport ? "Automatismo" : "Sequenza";
        }
    }

    public FusionBossTone Tone => HasAttack ? FusionBossTone.Danger : FusionBossTone.Neutral;

    public string StepCountLabel => FusionBossDocumentViewModel.Plural(Steps.Count, "azione", "azioni");

    public string DurationDisplayText => FusionBossLanguage.FormatSequenceDuration(
        Sequence.MinimumDurationFrames,
        Sequence.HasDynamicTiming);

    /// <summary>Riga secondaria dell'elenco: «15 azioni, almeno 5 s».</summary>
    public string MetaText => Sequence.MinimumDurationFrames == 0 && !Sequence.HasDynamicTiming
        ? StepCountLabel
        : $"{StepCountLabel}, {DurationDisplayText}";

    public string SummaryDisplayText => Sequence.Summary;

    public string PlayerGoalDisplayText => Sequence.PlayerGoal;

    public string DesignerIntentDisplayText => Sequence.DesignerIntent;

    public bool HasSummary => !string.IsNullOrWhiteSpace(Sequence.Summary);

    public bool HasPlayerGoal => !string.IsNullOrWhiteSpace(Sequence.PlayerGoal);

    public bool HasDesignerIntent => !string.IsNullOrWhiteSpace(Sequence.DesignerIntent);

    /// <summary>Descrizione breve per l'elenco: la prima frase del riassunto, tagliata.</summary>
    public string Subtitle
    {
        get
        {
            if (!HasSummary)
            {
                return MetaText;
            }
            var text = Sequence.Summary.Trim();
            var end = text.IndexOfAny(['.', '!', '?']);
            if (end > 20)
            {
                text = text[..(end + 1)];
            }
            return text.Length <= 96 ? text : $"{text[..95].TrimEnd()}…";
        }
    }

    public string MissingDescriptionHint => IsDocumented || IsHook
        ? string.Empty
        : "Nessuna descrizione scritta per questa sequenza.";

    public bool NeedsName => !IsHook && !IsNamed;

    public string NameHint => NeedsName
        ? $"Il nome è ricavato dall'identificativo «{Sequence.Id}». Con «Modifica» puoi sceglierne uno più chiaro."
        : string.Empty;

    public string TechnicalDetailsText => string.Join(
        Environment.NewLine,
        $"ID sequenza: {Sequence.Id}",
        $"Ambito: {ScopeText}",
        $"Durata minima: {Sequence.MinimumDurationFrames} frame" +
            (Sequence.HasDynamicTiming ? " (la durata reale dipende dal gioco)" : string.Empty));

    internal static bool IsAttackAction(string technicalId) => AttackActionIds.Contains(technicalId);
}

public sealed partial class FusionBossTimelineStepViewModel
{
    public bool IsAttackAction => HasAttackGeometry ||
        FusionBossSequenceViewModel.IsAttackAction(Step.TechnicalId);

    public string CategoryGlyph => FusionBossGlyphs.ForCategory(Step.Category, Step.Kind);

    public FusionBossTone Tone => IsAttackAction ? FusionBossTone.Danger : FusionBossTone.Neutral;

    /// <summary>Istante d'inizio in secondi: «1,5 s», o «≥ 2 s» se dipende dal gioco.</summary>
    public string StartDisplayText => FusionBossLanguage.FormatStart(
        Step.EarliestStartFrame,
        Step.IsStartExact);

    public string StartHintText => Step.IsStartExact
        ? $"Parte {FusionBossLanguage.FormatSeconds(Step.EarliestStartFrame)} dopo l'inizio della sequenza."
        : $"Parte dopo almeno {FusionBossLanguage.FormatSeconds(Step.EarliestStartFrame)}: " +
            "il momento esatto dipende da ciò che succede nel gioco.";

    public string DurationDisplayText
    {
        get
        {
            if (Step.AttackLifecycleStage.Equals("prepare", StringComparison.OrdinalIgnoreCase))
            {
                return "mostra l'avviso, il colpo arriva dopo";
            }
            if (Step.AttackLifecycleStage.Equals("commit", StringComparison.OrdinalIgnoreCase))
            {
                return "il colpo parte subito";
            }
            if (Step.AttackGeometry is { } attack)
            {
                var delay = attack.ExecutionDelayFrames > 0
                    ? $"colpisce dopo {FusionBossLanguage.FormatSeconds(attack.ExecutionDelayFrames)}"
                    : "colpisce subito";
                return attack.RepeatOnUseCount > 1
                    ? $"{delay}, ripetuto {attack.RepeatOnUseCount} volte"
                    : delay;
            }
            if (Step.DurationFrames is { } duration)
            {
                return FusionBossLanguage.FormatSeconds(duration);
            }
            if (Step.TimeoutFrames is { } timeout)
            {
                return $"al massimo {FusionBossLanguage.FormatSeconds(timeout)}";
            }
            return Step.Kind switch
            {
                FusionBossTimelineStepKind.WaitUntil => "finché non succede",
                FusionBossTimelineStepKind.RepeatSequence => "si ripete",
                FusionBossTimelineStepKind.Sequence => "dura quanto la sequenza",
                _ => "istantanea",
            };
        }
    }

    /// <summary>Cosa legge e cosa produce l'azione, con parole al posto dei prefissi tecnici.</summary>
    public string DataFlowDisplayText
    {
        get
        {
            var parts = new List<string>();
            if (Step.Reads.Count > 0)
            {
                parts.Add($"Usa {JoinNatural(Step.Reads.Select(FriendlyToken))}.");
            }
            if (Step.Writes.Count > 0)
            {
                parts.Add($"Produce {JoinNatural(Step.Writes.Select(FriendlyToken))}.");
            }
            return string.Join(" ", parts);
        }
    }

    public string SkillDisplayText => AttackGeometry is { } attack
        ? $"Skill #{attack.SkillId} “{attack.SkillName}”"
        : string.Empty;

    public bool HasSkill => AttackGeometry is not null;

    public string TitleText => Step.ReferencedSequenceId is null
        ? Step.Label
        : $"{Step.Label}: “{Step.ReferencedSequenceId}”";

    private static string FriendlyToken(string token)
    {
        var separator = token.IndexOf(':');
        if (separator < 0)
        {
            return token;
        }
        var name = token[(separator + 1)..];
        return token[..separator] switch
        {
            "bersaglio" => $"il bersaglio “{name}”",
            "attacco" => $"l'attacco preparato “{name}”",
            "risorsa" => $"la risorsa “{name}”",
            "segnale" => $"il segnale “{name}”",
            "meccanica" => $"la meccanica “{name}”",
            "hp" => $"i punti vita di “{name}”",
            "sequenza" => $"la sequenza “{name}”",
            _ => token,
        };
    }

    private static string JoinNatural(IEnumerable<string> items)
    {
        var list = items.ToArray();
        return list.Length switch
        {
            0 => string.Empty,
            1 => list[0],
            2 => $"{list[0]} e {list[1]}",
            _ => $"{string.Join(", ", list[..^1])} e {list[^1]}",
        };
    }
}

public sealed partial class FusionBossDiagnosticViewModel
{
    public bool IsError => Diagnostic.Severity == FusionBossDiagnosticSeverity.Error;

    public bool IsWarning => Diagnostic.Severity == FusionBossDiagnosticSeverity.Warning;

    public string SeverityLabel => Diagnostic.Severity switch
    {
        FusionBossDiagnosticSeverity.Error => "Errore",
        FusionBossDiagnosticSeverity.Warning => "Avviso",
        _ => "Nota",
    };

    public string SeverityGlyph => Diagnostic.Severity switch
    {
        FusionBossDiagnosticSeverity.Error => FusionBossGlyphs.Error,
        FusionBossDiagnosticSeverity.Warning => FusionBossGlyphs.Warning,
        _ => FusionBossGlyphs.Info,
    };

    public FusionBossTone Tone => Diagnostic.Severity switch
    {
        FusionBossDiagnosticSeverity.Error => FusionBossTone.Danger,
        FusionBossDiagnosticSeverity.Warning => FusionBossTone.Caution,
        _ => FusionBossTone.Neutral,
    };

    /// <summary>Dove si trova il problema, senza codici: «Arene · testArena».</summary>
    public string WhereText
    {
        get
        {
            var area = Diagnostic.Database switch
            {
                FusionBossDatabaseKind.Combat => "Combattimento",
                FusionBossDatabaseKind.Encounters => "Scontri",
                FusionBossDatabaseKind.Arenas => "Arene",
                FusionBossDatabaseKind.Puzzles => "Puzzle",
                _ => string.Empty,
            };
            var record = Diagnostic.RecordId ?? string.Empty;
            if (area.Length == 0)
            {
                return record;
            }
            return record.Length == 0 ? area : $"{area}: {record}";
        }
    }

    public bool HasWhere => WhereText.Length > 0;

    public bool HasDetails => !string.IsNullOrWhiteSpace(Diagnostic.Details);

    public string DetailsText => Diagnostic.Details ?? string.Empty;

    public string CodeText => Diagnostic.Code;

    public Uri NavigationTarget => Diagnostic.NavigationTarget;

    /// <summary>Il pulsante «Mostra» ha senso solo se il problema punta a un elemento preciso.</summary>
    public bool CanShow => NavigationTarget.AbsolutePath.Trim('/').Length > 0;
}

public sealed partial class FusionRuntimeTraceViewModel
{
    public string StartedText => Trace.StartedAtUtc?.ToLocalTime().ToString("dd/MM 'alle' HH:mm") ??
        "orario sconosciuto";

    /// <summary>Nome per l'elenco delle prove: «04/11 alle 20:26, mappa 074».</summary>
    public string FriendlyName => $"{StartedText}, mappa {Trace.MapId:000}";

    public string FriendlyDetail => $"{Trace.EventCount} eventi registrati, profilo {CaptureProfileText}";
}

public sealed partial class FusionRuntimeAttackComparisonViewModel
{
    public string FriendlyStatusText => Comparison.Status switch
    {
        FusionRuntimeFidelityStatus.Aligned => "In linea",
        FusionRuntimeFidelityStatus.Drift => "Leggero scarto",
        FusionRuntimeFidelityStatus.Divergent => "Non corrisponde",
        _ => "Non rilevato nella prova",
    };

    public string FriendlyStatusGlyph => Comparison.Status switch
    {
        FusionRuntimeFidelityStatus.Aligned => FusionBossGlyphs.Success,
        FusionRuntimeFidelityStatus.Drift => FusionBossGlyphs.Warning,
        FusionRuntimeFidelityStatus.Divergent => FusionBossGlyphs.Error,
        _ => FusionBossGlyphs.Info,
    };

    public FusionBossTone Tone => Comparison.Status switch
    {
        FusionRuntimeFidelityStatus.Aligned => FusionBossTone.Success,
        FusionRuntimeFidelityStatus.Drift => FusionBossTone.Caution,
        FusionRuntimeFidelityStatus.Divergent => FusionBossTone.Danger,
        _ => FusionBossTone.Neutral,
    };

    /// <summary>«Impatto stordente, azione 3»: il nome dell'attacco e dove si trova nella sequenza.</summary>
    public string FriendlyTitle
    {
        get
        {
            var name = string.IsNullOrWhiteSpace(_skillName)
                ? $"Skill #{Comparison.SkillId}"
                : _skillName;
            var cast = Comparison.CastIndex > 0 ? $", lancio {Comparison.CastIndex + 1}" : string.Empty;
            return $"{name}, azione {Comparison.StepIndex + 1}{cast}";
        }
    }

    public string FriendlyStepText => $"Azione {Comparison.StepIndex + 1}";

    /// <summary>Quando doveva partire l'attacco e quando è partito davvero, in secondi.</summary>
    public string FriendlyTimingText
    {
        get
        {
            var expected = FusionBossLanguage.FormatSeconds(Comparison.ExpectedExecutionFrame);
            return Comparison.RuntimeExecutionFrame is { } runtime
                ? $"Previsto a {expected}, avvenuto a {FusionBossLanguage.FormatSeconds(runtime)}"
                : $"Previsto a {expected}, ma non è stato rilevato nella prova";
        }
    }
}
