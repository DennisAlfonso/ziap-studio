using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Services.Fusion.Bosses;

namespace ZiapStudio.ViewModels;

/// <summary>
/// La sezione «Boss»: i dati del boss dello scontro e dei nemici che lo accompagnano. Legge e
/// scrive sulla stessa sessione di modifica del resto del workspace, quindi salva, annulla e
/// ripristina insieme a fasi e sequenze.
/// </summary>
public sealed partial class FusionBossCombatViewModel : INotifyPropertyChanged
{
    private const FusionBossDataSource Combat = FusionBossDataSource.Combat;
    private const FusionBossDataSource Enemies = FusionBossDataSource.Enemies;

    private static readonly IReadOnlyList<FusionBossFieldViewModel> NoFields = [];

    private readonly FusionBossWorkspaceDocument _document;
    private readonly FusionBossEditSession? _session;
    private readonly FusionBossCombatEditor? _editor;
    private string? _encounterId;
    private string? _bossId;
    private IReadOnlyList<FusionBossEntityViewModel> _entities = [];
    private FusionBossEntityViewModel? _selectedEntity;
    private int? _enemyId;
    private string? _recordPointer;
    private IReadOnlyList<FusionBossFieldViewModel> _statFields = NoFields;
    private IReadOnlyList<FusionBossFieldViewModel> _rateFields = NoFields;
    private IReadOnlyList<FusionBossFieldViewModel> _rewardFields = NoFields;
    private IReadOnlyList<FusionBossFieldViewModel> _advancedFields = NoFields;
    private IReadOnlyList<FusionBossFieldViewModel> _bossFields = NoFields;
    private IReadOnlyList<FusionBossFieldViewModel> _bossAdvancedFields = NoFields;
    private FusionBossFieldViewModel? _shieldLabelField;
    private IReadOnlyList<FusionBossBarViewModel> _bars = [];
    private FusionBossBarViewModel? _shieldBar;
    private IReadOnlyList<FusionBossInfoLine> _infoLines = [];
    private string _dropsError = string.Empty;
    private string _bonusesError = string.Empty;
    private string _tagsError = string.Empty;
    private string _barsError = string.Empty;
    private string _newTagText = string.Empty;
    private string _dropsSignature = string.Empty;
    private string _bonusesSignature = string.Empty;
    private int _writing;

    public FusionBossCombatViewModel(FusionBossWorkspaceDocument document, FusionBossEditSession? session,
        FusionBossBarPresetService? barPresets = null)
    {
        _document = document;
        _session = session;
        BarPresets = barPresets ?? new FusionBossBarPresetService();
        if (session is not null && document.CanEditCombat)
        {
            _editor = new FusionBossCombatEditor(session);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public FusionBossBarPresetService BarPresets { get; }

    public void RefreshBarPresets()
    {
        foreach (var bar in _bars) bar.RefreshPresets();
        _shieldBar?.RefreshPresets();
    }

    // ---- Disponibilità --------------------------------------------------------------------------

    public bool IsAvailable => _editor is not null;

    public string UnavailableText =>
        "I dati di boss e nemici non sono disponibili: FusionCombat.json manca oppure non contiene JSON valido.";

    public bool HasEntities => _entities.Count > 0;

    public string EmptyText => _bossId is null
        ? "Questo scontro non dichiara un boss."
        : $"Il boss «{_bossId}» di questo scontro non ha un nemico collegato in FusionCombat.json.";

    public bool HasStats => _recordPointer is not null;

    public string NoStatsText => _enemyId is null
        ? "Questo nemico non è collegato a un nemico del database di RPG Maker, quindi le statistiche non si possono modificare da qui."
        : $"Il nemico #{_enemyId} non esiste in Enemies.json: le statistiche non sono disponibili.";

    // ---- Nemici dello scontro -------------------------------------------------------------------

    public IReadOnlyList<FusionBossEntityViewModel> Entities => _entities;

    public bool HasSeveralEntities => _entities.Count > 1;

    public string? SelectedEntityId => _selectedEntity?.EntityId;

    public FusionBossEntityViewModel? SelectedEntity
    {
        get => _selectedEntity;
        set
        {
            if (ReferenceEquals(_selectedEntity, value))
            {
                return;
            }
            CommitPending();
            _selectedEntity = value;
            RebuildSelection();
        }
    }

    public void SelectEntity(string? entityId)
    {
        if (entityId is null)
        {
            return;
        }
        var entity = _entities.FirstOrDefault(candidate =>
            candidate.EntityId.Equals(entityId, StringComparison.OrdinalIgnoreCase));
        if (entity is not null)
        {
            SelectedEntity = entity;
        }
    }

    public string SelectedEntityTitle => _selectedEntity?.Name ?? string.Empty;

    public string SelectedEntitySubtitle => _selectedEntity switch
    {
        null => string.Empty,
        { Role: FusionBossEntityRole.Boss } => "Il boss di questo scontro",
        { Role: FusionBossEntityRole.Shield } => "Lo scudo del boss · " + _selectedEntity.Origin,
        _ => "Nemico che entra nello scontro · " + _selectedEntity.Origin,
    };

    public bool IsBossSelected => _bossFields.Count > 0 || _bars.Count > 0;

    // ---- Campi del nemico selezionato -----------------------------------------------------------

    public IReadOnlyList<FusionBossFieldViewModel> StatFields => _statFields;

    public IReadOnlyList<FusionBossFieldViewModel> RateFields => _rateFields;

    public IReadOnlyList<FusionBossFieldViewModel> RewardFields => _rewardFields;

    public IReadOnlyList<FusionBossFieldViewModel> AdvancedFields => _advancedFields;

    public IReadOnlyList<FusionBossInfoLine> InfoLines => _infoLines;

    public ObservableCollection<FusionBossDropViewModel> Drops { get; } = [];

    public bool HasNoDrops => Drops.Count == 0;

    public string DropsError
    {
        get => _dropsError;
        private set => SetField(ref _dropsError, value, nameof(DropsError), nameof(HasDropsError));
    }

    public bool HasDropsError => _dropsError.Length > 0;

    public ObservableCollection<FusionBossBonusViewModel> Bonuses { get; } = [];

    public bool HasNoBonuses => Bonuses.Count == 0;

    public string BonusesError
    {
        get => _bonusesError;
        private set => SetField(ref _bonusesError, value, nameof(BonusesError), nameof(HasBonusesError));
    }

    public bool HasBonusesError => _bonusesError.Length > 0;

    public ObservableCollection<FusionBossTagViewModel> Tags { get; } = [];

    public string TagsError
    {
        get => _tagsError;
        private set => SetField(ref _tagsError, value, nameof(TagsError), nameof(HasTagsError));
    }

    public bool HasTagsError => _tagsError.Length > 0;

    public string NewTagText
    {
        get => _newTagText;
        set => SetField(ref _newTagText, value ?? string.Empty, nameof(NewTagText));
    }

    // ---- Campi del boss (solo se è selezionato il boss) -----------------------------------------

    public IReadOnlyList<FusionBossFieldViewModel> BossFields => _bossFields;

    public IReadOnlyList<FusionBossFieldViewModel> BossAdvancedFields => _bossAdvancedFields;

    public string BossNameNote => _bossFields.Count > 0 && DynamicNameRegex().IsMatch(_bossFields[0].Text)
        ? "Questo nome è un riferimento a un altro database del gioco: il testo vero viene letto al caricamento."
        : string.Empty;

    public bool HasBossNameNote => BossNameNote.Length > 0;

    public bool HasShield => _shieldBar is not null;

    public FusionBossFieldViewModel? ShieldLabelField => _shieldLabelField;

    public FusionBossBarViewModel? ShieldBar => _shieldBar;

    public IReadOnlyList<FusionBossBarViewModel> Bars => _bars;

    public double BarCount
    {
        get => BarCountIndex + 1;
        set
        {
            if (!double.IsFinite(value) || value != Math.Floor(value) || value < 1 || value > FusionBossBarDefaults.MaximumBars)
            {
                BarsError = "Inserisci un numero intero di barre da 1 a 99.";
                return;
            }
            BarCountIndex = (int)value - 1;
        }
    }

    public int BarCountIndex
    {
        get => _editor is null || _bossId is null || !IsBossSelected
            ? 0
            : _editor.ReadBarCount(_bossId) - 1;
        set
        {
            if (_editor is null || _bossId is null || !IsBossSelected)
            {
                return;
            }
            var count = value + 1;
            if (count < 1 || count > FusionBossBarDefaults.MaximumBars || count == _editor.ReadBarCount(_bossId))
            {
                return;
            }
            CommitPending();
            BarsError = _editor.SetBarCount(_bossId, count, BarPresets.Presets) ?? string.Empty;
            RebuildBars();
            OnPropertyChanged(nameof(BarCountIndex));
            OnPropertyChanged(nameof(BarCount));
            OnPropertyChanged(nameof(BarSummaryText));
        }
    }

    public string BarSummaryText
    {
        get
        {
            if (_editor is null || _bossId is null || !IsBossSelected)
            {
                return string.Empty;
            }
            var count = _editor.ReadBarCount(_bossId);
            var health = _enemyId is { } id ? _editor.ReadStat(id, 0) : null;
            if (health is not { } total || total <= 0)
            {
                return count == 1
                    ? "Una sola barra per tutta la vita."
                    : $"La vita è divisa in {count} barre uguali.";
            }
            return count == 1
                ? string.Create(CultureInfo.CurrentCulture, $"Una sola barra per tutta la vita ({total:N0} PS).")
                : string.Create(
                    CultureInfo.CurrentCulture,
                    $"Con {count} barre, ognuna vale circa {total / count:N0} PS. Si parte dalla barra {count} e si termina con la barra 1.");
        }
    }

    public string BarsError
    {
        get => _barsError;
        private set => SetField(ref _barsError, value, nameof(BarsError), nameof(HasBarsError));
    }

    public bool HasBarsError => _barsError.Length > 0;

    // ---- Contesto: quale scontro --------------------------------------------------------------

    public void SetEncounter(FusionBossEncounterViewModel? encounter)
    {
        var previous = _selectedEntity?.EntityId;
        _encounterId = encounter?.Id;
        _bossId = encounter?.Encounter.BossId is { Length: > 0 } bossId ? bossId : null;
        _entities = _editor is null || _encounterId is null
            ? []
            : _document.EncounterEntities
                .Where(link => link.EncounterId.Equals(_encounterId, StringComparison.OrdinalIgnoreCase))
                .Select(link => new FusionBossEntityViewModel(link, () => ReadEntityName(link.EntityId)))
                .ToArray();
        // Cambiando scontro si riparte dal boss; se lo stesso nemico c'è ancora, resta scelto.
        _selectedEntity = _entities.FirstOrDefault(entity =>
                entity.EntityId.Equals(previous, StringComparison.OrdinalIgnoreCase)) ??
            _entities.FirstOrDefault(entity => entity.IsBoss) ??
            _entities.FirstOrDefault();
        OnPropertyChanged(nameof(Entities));
        OnPropertyChanged(nameof(HasEntities));
        OnPropertyChanged(nameof(HasSeveralEntities));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(SelectedEntity));
        RebuildSelection();
    }

    // ---- Registrazione di ciò che si sta scrivendo ----------------------------------------------

    /// <summary>
    /// Registra nella sessione il testo scritto ma non ancora confermato. Va chiamato prima di
    /// cambiare nemico o salvare, così nessun valore digitato va perso.
    /// </summary>
    public bool HasPendingEdits => AllFields.Any(field => field.HasPendingChanges) || _bars.Any(bar => bar.HasPendingChanges) ||
        _shieldBar?.HasPendingChanges == true || Drops.Any(row => row.HasError || !row.IsComplete) || Bonuses.Any(row => row.HasError) || HasBarsError;

    public bool CommitPending()
    {
        if (_editor is null)
        {
            return false;
        }
        var changed = false;
        foreach (var field in AllFields.ToArray())
        {
            changed |= field.Commit();
        }
        foreach (var bar in _bars)
        {
            changed |= bar.CommitTexts();
        }
        changed |= _shieldBar?.CommitTexts() == true;
        changed |= CommitDrops();
        changed |= CommitBonuses();
        return changed;
    }

    /// <summary>Riallinea la sezione alla sessione dopo annulla, ripristina o un'altra modifica.</summary>
    public void Refresh()
    {
        if (_editor is null || _selectedEntity is null)
        {
            return;
        }
        foreach (var entity in _entities)
        {
            entity.Refresh();
        }
        var enemyId = _editor.DatabaseEnemyId(_selectedEntity.EntityId);
        var recordPointer = enemyId is { } id ? _editor.EnemyRecordPointer(id) : null;
        if (enemyId != _enemyId || recordPointer != _recordPointer)
        {
            RebuildSelection();
            return;
        }
        foreach (var field in AllFields.ToArray())
        {
            field.Refresh();
        }
        if (_writing == 0)
        {
            RefreshDrops();
            RefreshBonuses();
            RefreshTags();
        }
        RefreshBars();
        OnPropertyChanged(nameof(SelectedEntityTitle));
        OnPropertyChanged(nameof(BarCountIndex));
        OnPropertyChanged(nameof(BarCount));
        OnPropertyChanged(nameof(BarSummaryText));
        OnPropertyChanged(nameof(BossNameNote));
        OnPropertyChanged(nameof(HasBossNameNote));
    }

    // ---- Costruzione della selezione ------------------------------------------------------------

    private IEnumerable<FusionBossFieldViewModel> AllFields => _statFields
        .Concat(_rateFields)
        .Concat(_rewardFields)
        .Concat(_advancedFields)
        .Concat(_bossFields)
        .Concat(_bossAdvancedFields)
        .Concat(_shieldLabelField is null
            ? Array.Empty<FusionBossFieldViewModel>()
            : new[] { _shieldLabelField });

    private void RebuildSelection()
    {
        var entity = _selectedEntity;
        _enemyId = null;
        _recordPointer = null;
        _statFields = _rateFields = _rewardFields = _advancedFields = NoFields;
        _bossFields = _bossAdvancedFields = NoFields;
        _shieldLabelField = null;
        _shieldBar = null;
        _bars = [];
        _infoLines = [];
        Drops.Clear();
        Bonuses.Clear();
        Tags.Clear();
        _dropsSignature = _bonusesSignature = string.Empty;
        DropsError = BonusesError = TagsError = BarsError = string.Empty;

        if (_editor is not null && entity is not null)
        {
            var entityId = entity.EntityId;
            _enemyId = _editor.DatabaseEnemyId(entityId);
            _recordPointer = _enemyId is { } id ? _editor.EnemyRecordPointer(id) : null;
            if (_recordPointer is not null && _enemyId is { } enemyId)
            {
                _statFields = BuildStatFields(enemyId, _recordPointer);
                _rateFields = BuildRateFields(enemyId, _recordPointer);
            }
            _rewardFields = BuildRewardFields(entityId);
            _advancedFields = BuildAdvancedFields(entityId);
            _infoLines = BuildInfoLines(entityId);
            RebuildDrops(entityId);
            RebuildBonuses(entityId);
            RebuildTags(entityId);

            if (entity.IsBoss && _bossId is not null && _editor.BossExists(_bossId))
            {
                BuildBossParts(_bossId);
            }
        }
        OnPropertyChanged(string.Empty);
    }

    private void BuildBossParts(string bossId)
    {
        var editor = _editor!;
        var pointer = FusionBossCombatEditor.BossPointer(bossId);
        _bossFields =
        [
            TextField(
                "Nome sulla barra del boss",
                Combat,
                $"{pointer}/displayName",
                "Il nome che il giocatore legge sopra la barra di vita. Se vuoto, usa il nome del nemico."),
        ];

        var fields = new List<FusionBossFieldViewModel>();
        if (_session!.GetValue(Combat, $"{pointer}/scaling") is JsonObject)
        {
            fields.Add(ProfileField(bossId));
            fields.Add(TextField(
                "Politica del livello",
                Combat,
                $"{pointer}/scaling/levelPolicy",
                "Come si sceglie il livello del boss rispetto allo scontro.",
                note: InformationalNote));
            fields.Add(IntegerField(
                "Livelli sotto il consigliato",
                Combat,
                $"{pointer}/scaling/minimumDelta",
                -100,
                100,
                "Quanto può scendere il livello rispetto a quello consigliato.",
                InformationalNote));
            fields.Add(IntegerField(
                "Livelli sopra il consigliato",
                Combat,
                $"{pointer}/scaling/maximumDelta",
                -100,
                100,
                "Quanto può salire il livello rispetto a quello consigliato.",
                InformationalNote));
        }
        if (_session.GetValue(Combat, $"{pointer}/presentation") is JsonObject)
        {
            fields.Add(TextField(
                "Musica del boss",
                Combat,
                $"{pointer}/presentation/bossTheme",
                "Il nome del brano della prima parte dello scontro.",
                note: InformationalNote));
            if (_session.GetValue(Combat, $"{pointer}/presentation/phaseTwoTheme") is not null)
            {
                fields.Add(TextField(
                    "Musica della seconda parte",
                    Combat,
                    $"{pointer}/presentation/phaseTwoTheme",
                    "Il brano che parte quando lo scontro cambia ritmo.",
                    note: InformationalNote));
            }
        }
        _bossAdvancedFields = fields;

        if (editor.HasShield(bossId))
        {
            _shieldLabelField = TextField(
                "Nome dello scudo",
                Combat,
                $"{pointer}/shieldBar/label",
                "La scritta accanto alla barra dello scudo.");
            _shieldBar = new FusionBossBarViewModel(
                "Barra scudo",
                "Una barra a parte: non fa parte della vita del boss.",
                () => editor.ReadShieldColors(bossId),
                (first, second) => editor.SetShieldColors(bossId, first, second),
                () => BarPresets.Presets);
        }
        RebuildBars();
    }

    private void RebuildBars()
    {
        if (_editor is null || _bossId is null)
        {
            _bars = [];
            OnPropertyChanged(nameof(Bars));
            return;
        }
        var bossId = _bossId;
        var editor = _editor;
        var count = editor.ReadBarCount(bossId);
        _bars = Enumerable.Range(0, count)
            .Select(level => new { Level = level + 1, Index = count - level - 1 })
            .Select(bar => new FusionBossBarViewModel(
                $"Barra {bar.Level}",
                bar.Level == 1 ? "L'ultima: il boss è quasi sconfitto" : $"Si svuota prima della barra {bar.Level - 1}",
                () => editor.ReadBarColors(bossId, bar.Index),
                (first, second) => editor.SetBarColors(bossId, bar.Index, first, second),
                () => BarPresets.Presets))
            .ToArray();
        OnPropertyChanged(nameof(Bars));
    }

    private void RefreshBars()
    {
        if (_editor is null || _bossId is null || !IsBossSelected)
        {
            return;
        }
        if (_bars.Count != _editor.ReadBarCount(_bossId))
        {
            RebuildBars();
            return;
        }
        foreach (var bar in _bars)
        {
            bar.Refresh();
        }
        _shieldBar?.Refresh();
    }

    // ---- Statistiche e ricompense ---------------------------------------------------------------

    private IReadOnlyList<FusionBossFieldViewModel> BuildStatFields(int enemyId, string record)
    {
        var editor = _editor!;
        return FusionBossStats.All
            .Select(definition => new FusionBossFieldViewModel(
                definition.Label,
                FusionBossFieldKind.Integer,
                read: () => FormatNumber(editor.ReadStat(enemyId, definition.Index)),
                write: text => ParseThen(text, value => editor.SetStat(enemyId, definition.Index, value)),
                isModified: () => IsPointerModified(Enemies, $"{record}/params/{definition.Index}"),
                reset: () => ResetPointers((Enemies, $"{record}/params/{definition.Index}")),
                hint: definition.Hint,
                technicalPath: $"Enemies.json · nemico #{enemyId} · params[{definition.Index}]",
                code: definition.Code))
            .ToArray();
    }

    private IReadOnlyList<FusionBossFieldViewModel> BuildRateFields(int enemyId, string record)
    {
        var editor = _editor!;
        return FusionBossRates.All
            .Select(definition => new FusionBossFieldViewModel(
                definition.Label,
                FusionBossFieldKind.Percent,
                read: () => FormatNumber(editor.ReadRate(enemyId, definition.ExParameterId)),
                write: text => ParseThen(text, value => editor.SetRate(enemyId, definition.ExParameterId, value)),
                isModified: () => IsPointerModified(Enemies, $"{record}/traits"),
                reset: () => ResetPointers((Enemies, $"{record}/traits")),
                hint: definition.Hint,
                unit: "%",
                technicalPath: $"Enemies.json · nemico #{enemyId} · traits (xparam {definition.Code})",
                code: definition.Code))
            .ToArray();
    }

    private IReadOnlyList<FusionBossFieldViewModel> BuildRewardFields(string entityId)
    {
        var editor = _editor!;
        FusionBossFieldViewModel Reward(string label, string property, string hint, Func<string, double, string?> write)
        {
            var tracked = new List<(FusionBossDataSource, string)>
            {
                (Combat, $"{FusionBossCombatEditor.EntityPointer(entityId)}/rewards/{property}"),
            };
            if (_recordPointer is not null)
            {
                tracked.Add((Enemies, $"{_recordPointer}/{property}"));
            }
            return new FusionBossFieldViewModel(
                label,
                FusionBossFieldKind.Integer,
                read: () => FormatNumber(editor.ReadReward(entityId, property)),
                write: text => ParseThen(text, value => write(entityId, value)),
                isModified: () => tracked.Any(pair => IsPointerModified(pair.Item1, pair.Item2)),
                reset: () => ResetPointers(tracked.ToArray()),
                hint: hint,
                technicalPath: $"FusionCombat.json · {entityId} · rewards.{property}",
                note: () => LegacyRewardNote(entityId, property));
        }

        return
        [
            Reward(
                "Esperienza",
                "exp",
                "I Punti Esperienza che il gruppo riceve quando lo sconfigge.",
                editor.SetExperience),
            Reward(
                "Rod",
                "gold",
                "I Rod (la valuta del gioco) che lascia quando viene sconfitto.",
                editor.SetGold),
        ];
    }

    /// <summary>
    /// Esperienza e Rod stanno anche nel database di RPG Maker. Se i due valori sono diversi lo si
    /// dice, perché il gioco ne userà uno solo a seconda di come è impostato il prefab del nemico.
    /// </summary>
    private string LegacyRewardNote(string entityId, string property)
    {
        if (_editor is null || _recordPointer is null)
        {
            return string.Empty;
        }
        var fusion = _editor.ReadReward(entityId, property) ?? 0;
        var database = _editor.ReadNumber(Enemies, $"{_recordPointer}/{property}") ?? 0;
        return database > 0 && Math.Abs(database - fusion) > 0.5
            ? string.Create(
                CultureInfo.CurrentCulture,
                $"Nel database di RPG Maker questo nemico ha {database:N0}: il gioco usa uno dei due valori a seconda del prefab.")
            : string.Empty;
    }

    private IReadOnlyList<FusionBossFieldViewModel> BuildAdvancedFields(string entityId)
    {
        var fields = new List<FusionBossFieldViewModel>
        {
            TextField(
                "Nome in Fusion",
                Combat,
                $"{FusionBossCombatEditor.EntityPointer(entityId)}/name",
                "Il nome interno dell'entità, usato negli strumenti e nei log."),
        };
        if (_recordPointer is not null && _enemyId is { } enemyId)
        {
            fields.Add(TextField(
                "Nome nel database di RPG Maker",
                Enemies,
                $"{_recordPointer}/name",
                $"Il nome del nemico #{enemyId} in Enemies.json."));
            fields.Add(TextField(
                "Note del nemico (tag Alpha ABS)",
                Enemies,
                $"{_recordPointer}/note",
                "Il testo delle note di RPG Maker: qui stanno blocchi come <ABS>, <Level: 1> e <Static Level Parameters>.",
                multiline: true));
        }
        return fields;
    }

    private IReadOnlyList<FusionBossInfoLine> BuildInfoLines(string entityId)
    {
        var lines = new List<FusionBossInfoLine>();
        if (_session?.GetValue(Combat, FusionBossCombatEditor.EntityPointer(entityId)) is not JsonObject entity)
        {
            return lines;
        }
        if (_enemyId is { } enemyId)
        {
            var name = _document.Lookups.Enemies.TryGetValue(enemyId, out var found) ? found : "?";
            lines.Add(new FusionBossInfoLine("Nemico nel database", $"#{enemyId} · {name}"));
        }
        var abs = entity["abs"] as JsonObject;
        var spawn = entity["spawn"] as JsonObject;
        var prefab = FusionBossJson.AsNumber(spawn?["prefabId"]) ?? FusionBossJson.AsNumber(abs?["spawnPrefabId"]);
        if (prefab is { } prefabId)
        {
            var map = FusionBossJson.AsNumber(spawn?["sourceMapId"]);
            var adapter = FusionBossJson.AsString(spawn?["adapter"]) ?? FusionBossJson.AsString(abs?["spawnAdapter"]);
            lines.Add(new FusionBossInfoLine(
                "Prefab di comparsa",
                string.Join(
                    " · ",
                    new[]
                    {
                        $"#{prefabId:0}",
                        map is { } mapId ? $"Map{mapId:000}" : null,
                        adapter,
                    }.Where(part => !string.IsNullOrWhiteSpace(part)))));
        }
        var behavior = new List<string>();
        if (FusionBossJson.AsNumber(abs?["viewRadius"]) is { } view)
        {
            behavior.Add($"raggio di vista {view:0.##}");
        }
        if (FusionBossJson.AsNumber(abs?["returnRadius"]) is { } back)
        {
            behavior.Add($"raggio di ritorno {back:0.##}");
        }
        if (FusionBossJson.AsBool(abs?["aggressive"]) == true)
        {
            behavior.Add("aggressivo");
        }
        if (FusionBossJson.AsBool(abs?["noMoveInBattle"]) == true)
        {
            behavior.Add("fermo in battaglia");
        }
        if (FusionBossJson.AsBool(abs?["noApproach"]) == true)
        {
            behavior.Add("non si avvicina");
        }
        if (behavior.Count > 0)
        {
            lines.Add(new FusionBossInfoLine(
                "Comportamento dichiarato",
                string.Join(" · ", behavior),
                "Solo informativo: i plugin Fusion non lo leggono, conta ciò che è impostato sul prefab."));
        }
        var scaling = entity["scaling"] as JsonObject;
        if (FusionBossJson.AsString(scaling?["profile"]) is { Length: > 0 } profile)
        {
            lines.Add(new FusionBossInfoLine(
                "Profilo di livello del nemico",
                profile,
                InformationalNote()));
        }
        return lines;
    }

    private static string InformationalNote() =>
        "Salvato nel database, ma nessun plugin del progetto lo applica per ora.";

    private FusionBossFieldViewModel ProfileField(string bossId)
    {
        var editor = _editor!;
        var pointer = $"{FusionBossCombatEditor.BossPointer(bossId)}/scaling/profile";
        var choices = (_session!.GetValue(Combat, "/scalingProfiles") as JsonObject)?
            .Select(pair => new FusionBossChoice(pair.Key, DescribeProfile(pair.Key, pair.Value as JsonObject)))
            .ToArray() ?? [];
        return new FusionBossFieldViewModel(
            "Profilo di livello",
            FusionBossFieldKind.Choice,
            read: () => editor.ReadText(Combat, pointer) ?? string.Empty,
            write: value => editor.SetText(Combat, pointer, value),
            isModified: () => IsPointerModified(Combat, pointer),
            reset: () => ResetPointers((Combat, pointer)),
            hint: "Le regole con cui il livello del boss si adatta al gruppo.",
            note: InformationalNote,
            technicalPath: $"FusionCombat.json · {pointer}",
            choices: choices);
    }

    private static string DescribeProfile(string id, JsonObject? profile)
    {
        if (profile is null)
        {
            return id;
        }
        var policy = FusionBossJson.AsString(profile["policy"]);
        var recommended = FusionBossJson.AsNumber(profile["recommendedLevel"]);
        var detail = policy switch
        {
            "recommendedLevel" when recommended is { } level => $"livello consigliato {level:0}",
            "partyAverage" or "partyAverageClamped" => "segue il livello medio del gruppo",
            "fixed" => "livello fisso",
            { Length: > 0 } other => other,
            _ => string.Empty,
        };
        return detail.Length == 0 ? id : $"{id} · {detail}";
    }

    // ---- Elenchi: ricompense, sfere bonus, tag --------------------------------------------------

    private void RebuildDrops(string entityId)
    {
        Drops.Clear();
        foreach (var drop in _editor!.ReadDrops(entityId))
        {
            Drops.Add(new FusionBossDropViewModel(drop, _document.Lookups, OnDropChanged));
        }
        _dropsSignature = DropsSignature(_editor.ReadDrops(entityId));
        OnPropertyChanged(nameof(HasNoDrops));
    }

    private void RefreshDrops()
    {
        if (_editor is null || _selectedEntity is null)
        {
            return;
        }
        if (DropsSignature(_editor.ReadDrops(_selectedEntity.EntityId)) != _dropsSignature)
        {
            RebuildDrops(_selectedEntity.EntityId);
        }
    }

    private static string DropsSignature(IReadOnlyList<FusionBossDrop> drops) =>
        string.Join("|", drops.Select(drop => string.Create(
            CultureInfo.InvariantCulture,
            $"{drop.Type}:{drop.DataId}:{drop.Quantity}:{drop.Chance}")));

    public void AddDrop()
    {
        if (_editor is null)
        {
            return;
        }
        Drops.Add(new FusionBossDropViewModel(
            new FusionBossDrop(FusionBossDropTypes.Item, 0, 1, 0.1),
            _document.Lookups,
            OnDropChanged));
        OnPropertyChanged(nameof(HasNoDrops));
    }

    public void RemoveDrop(FusionBossDropViewModel row)
    {
        Drops.Remove(row);
        OnPropertyChanged(nameof(HasNoDrops));
        CommitDrops();
    }

    private void OnDropChanged(FusionBossDropViewModel row) => CommitDrops();

    private bool CommitDrops()
    {
        if (_editor is null || _selectedEntity is null)
        {
            return false;
        }
        var drops = new List<FusionBossDrop>();
        foreach (var row in Drops)
        {
            if (!row.IsComplete)
            {
                // Una riga appena aggiunta aspetta che si scelga cosa lascia.
                continue;
            }
            if (row.ToDrop() is not { } drop)
            {
                return false;
            }
            drops.Add(drop);
        }
        if (DropsSignature(drops) == _dropsSignature)
        {
            DropsError = string.Empty;
            return false;
        }
        _writing++;
        try
        {
            var error = _editor.SetDrops(_selectedEntity.EntityId, drops);
            DropsError = error ?? string.Empty;
            if (error is null)
            {
                _dropsSignature = DropsSignature(drops);
            }
            return error is null;
        }
        finally
        {
            _writing--;
        }
    }

    private void RebuildBonuses(string entityId)
    {
        Bonuses.Clear();
        var bonuses = _editor!.ReadFlyingBonuses(entityId);
        foreach (var bonus in bonuses)
        {
            Bonuses.Add(new FusionBossBonusViewModel(bonus, OnBonusChanged));
        }
        _bonusesSignature = BonusesSignature(bonuses);
        OnPropertyChanged(nameof(HasNoBonuses));
    }

    private void RefreshBonuses()
    {
        if (_editor is null || _selectedEntity is null)
        {
            return;
        }
        if (BonusesSignature(_editor.ReadFlyingBonuses(_selectedEntity.EntityId)) != _bonusesSignature)
        {
            RebuildBonuses(_selectedEntity.EntityId);
        }
    }

    private static string BonusesSignature(IReadOnlyList<FusionBossFlyingBonus> bonuses) =>
        string.Join("|", bonuses.Select(bonus => string.Create(
            CultureInfo.InvariantCulture,
            $"{bonus.Id}:{bonus.Chance}")));

    public void AddBonus()
    {
        if (_editor is null)
        {
            return;
        }
        Bonuses.Add(new FusionBossBonusViewModel(new FusionBossFlyingBonus(0, 1), OnBonusChanged));
        OnPropertyChanged(nameof(HasNoBonuses));
    }

    public void RemoveBonus(FusionBossBonusViewModel row)
    {
        Bonuses.Remove(row);
        OnPropertyChanged(nameof(HasNoBonuses));
        CommitBonuses();
    }

    private void OnBonusChanged(FusionBossBonusViewModel row) => CommitBonuses();

    private bool CommitBonuses()
    {
        if (_editor is null || _selectedEntity is null)
        {
            return false;
        }
        var bonuses = new List<FusionBossFlyingBonus>();
        foreach (var row in Bonuses)
        {
            if (string.IsNullOrWhiteSpace(row.IdText))
            {
                // Una riga appena aggiunta aspetta il suo ID.
                continue;
            }
            if (row.ToBonus() is not { } bonus)
            {
                return false;
            }
            bonuses.Add(bonus);
        }
        if (BonusesSignature(bonuses) == _bonusesSignature)
        {
            BonusesError = string.Empty;
            return false;
        }
        _writing++;
        try
        {
            var error = _editor.SetFlyingBonuses(_selectedEntity.EntityId, bonuses);
            BonusesError = error ?? string.Empty;
            if (error is null)
            {
                _bonusesSignature = BonusesSignature(bonuses);
            }
            return error is null;
        }
        finally
        {
            _writing--;
        }
    }

    private void RebuildTags(string entityId)
    {
        Tags.Clear();
        foreach (var tag in _editor!.ReadTags(entityId))
        {
            Tags.Add(new FusionBossTagViewModel(tag));
        }
    }

    private void RefreshTags()
    {
        if (_editor is null || _selectedEntity is null)
        {
            return;
        }
        var current = _editor.ReadTags(_selectedEntity.EntityId);
        if (!current.SequenceEqual(Tags.Select(tag => tag.Tag), StringComparer.Ordinal))
        {
            RebuildTags(_selectedEntity.EntityId);
        }
    }

    public void AddTags()
    {
        if (_editor is null || _selectedEntity is null)
        {
            return;
        }
        var additions = NewTagText.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (additions.Length == 0)
        {
            return;
        }
        WriteTags(Tags.Select(tag => tag.Tag).Concat(additions).ToArray(), clearInput: true);
    }

    public void RemoveTag(FusionBossTagViewModel tag) =>
        WriteTags(Tags.Select(existing => existing.Tag).Where(existing => existing != tag.Tag).ToArray(), clearInput: false);

    private void WriteTags(IReadOnlyList<string> tags, bool clearInput)
    {
        _writing++;
        try
        {
            var error = _editor!.SetTags(_selectedEntity!.EntityId, tags);
            TagsError = error ?? string.Empty;
            if (error is null)
            {
                if (clearInput)
                {
                    NewTagText = string.Empty;
                }
                RebuildTags(_selectedEntity.EntityId);
            }
        }
        finally
        {
            _writing--;
        }
    }

    // ---- Campi generici ---------------------------------------------------------------------------

    private FusionBossFieldViewModel TextField(
        string label,
        FusionBossDataSource source,
        string pointer,
        string? hint = null,
        bool multiline = false,
        Func<string>? note = null)
    {
        var editor = _editor!;
        return new FusionBossFieldViewModel(
            label,
            multiline ? FusionBossFieldKind.MultilineText : FusionBossFieldKind.Text,
            read: () => editor.ReadText(source, pointer) ?? string.Empty,
            write: text => editor.SetText(source, pointer, text),
            isModified: () => IsPointerModified(source, pointer),
            reset: () => ResetPointers((source, pointer)),
            hint: hint,
            note: note,
            technicalPath: Describe(source, pointer));
    }

    private FusionBossFieldViewModel IntegerField(
        string label,
        FusionBossDataSource source,
        string pointer,
        long minimum,
        long maximum,
        string? hint = null,
        Func<string>? note = null)
    {
        var editor = _editor!;
        return new FusionBossFieldViewModel(
            label,
            FusionBossFieldKind.Integer,
            read: () => FormatNumber(editor.ReadNumber(source, pointer)),
            write: text => ParseThen(text, value => editor.SetInteger(source, pointer, value, minimum, maximum, label)),
            isModified: () => IsPointerModified(source, pointer),
            reset: () => ResetPointers((source, pointer)),
            hint: hint,
            note: note,
            technicalPath: Describe(source, pointer));
    }

    private static string Describe(FusionBossDataSource source, string pointer) =>
        $"{(source == Enemies ? "Enemies.json" : "FusionCombat.json")} · {pointer}";

    private bool IsPointerModified(FusionBossDataSource source, string pointer) =>
        _session is not null &&
        !JsonNode.DeepEquals(_session.GetValue(source, pointer), _session.GetOriginalValue(source, pointer));

    /// <summary>Riporta alcuni valori a quelli salvati nel progetto, con un solo passo di annulla.</summary>
    private void ResetPointers(params (FusionBossDataSource Source, string Pointer)[] pointers)
    {
        if (_session is null)
        {
            return;
        }
        var restores = new List<(FusionBossDataSource, string, JsonNode?)>();
        var removals = new List<(FusionBossDataSource, string)>();
        foreach (var (source, pointer) in pointers)
        {
            var original = _session.GetOriginalValue(source, pointer);
            if (JsonNode.DeepEquals(original, _session.GetValue(source, pointer)))
            {
                continue;
            }
            if (original is null)
            {
                removals.Add((source, pointer));
            }
            else
            {
                restores.Add((source, pointer, original));
            }
        }
        _writing++;
        try
        {
            if (restores.Count > 0)
            {
                _session.SetValues(restores);
            }
            foreach (var (source, pointer) in removals)
            {
                _session.RemoveValue(source, pointer);
            }
        }
        finally
        {
            _writing--;
        }
    }

    private static string? ParseThen(string text, Func<double, string?> apply) =>
        FusionBossFieldViewModel.TryParseNumber(text, out var value) ? apply(value) : "Inserisci un numero.";

    private static string FormatNumber(double? value) =>
        value is { } number ? number.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;

    private string? ReadEntityName(string entityId) =>
        _editor?.ReadText(Combat, $"{FusionBossCombatEditor.EntityPointer(entityId)}/name");

    [GeneratedRegex(@"^\s*\{.+\}\s*$")]
    private static partial Regex DynamicNameRegex();

    private bool SetField<T>(
        ref T storage,
        T value,
        string propertyName,
        string? dependentPropertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value))
        {
            return false;
        }
        storage = value;
        OnPropertyChanged(propertyName);
        if (dependentPropertyName is not null)
        {
            OnPropertyChanged(dependentPropertyName);
        }
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
