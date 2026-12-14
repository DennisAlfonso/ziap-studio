using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Core.Fusion.Enemies;

namespace ZiapStudio.ViewModels;

/// <summary>
/// Il workspace Nemici: elenco di tutti i nemici del progetto e scheda del nemico scelto, con la
/// parte RPG Maker (Enemies.json), la parte Fusion (FusionCombat.json) e il prefab. Tutto passa
/// dalla sessione multi-file: Salva, Annulla e Ripeti valgono per l'intera pagina.
/// </summary>
public sealed class FusionEnemyDocumentViewModel : INotifyPropertyChanged
{
    private const FusionBossDataSource Combat = FusionBossDataSource.Combat;
    private const FusionBossDataSource Enemies = FusionBossDataSource.Enemies;

    public const string FilterAll = "all";
    public const string FilterFusion = "fusion";
    public const string FilterRpgMaker = "rpgmaker";
    public const string FilterBoss = "boss";
    public const string FilterIssues = "issues";
    public const string FilterFree = "free";

    private readonly FusionBossLookups _dropLookups;
    private readonly IReadOnlyList<FusionBossChoice> _skillChoices;
    private IReadOnlyList<FusionEnemyRosterEntry> _roster = [];
    private FusionEnemyRowViewModel? _selectedRow;
    private FusionEnemyRuleViewModel? _selectedRule;
    private FusionBossChoice _selectedFilter;
    private string _searchText = string.Empty;
    private string _newTagText = string.Empty;
    private string _newRuleTagText = string.Empty;
    private string _linkKeyText = string.Empty;
    private string _linkTagsText = "enemy";
    private string _message = string.Empty;
    private bool _isRulesSelected;
    private bool _writingRows;
    private bool _refreshing;

    public FusionEnemyDocumentViewModel(FusionEnemyWorkspaceDocument document, FusionBossEditSession session)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(session);
        Document = document;
        Session = session;
        Editor = new FusionEnemyEditor(session);
        _dropLookups = new FusionBossLookups
        {
            Items = document.Lookups.Items,
            Weapons = document.Lookups.Weapons,
            Armors = document.Lookups.Armors,
        };
        _skillChoices = Choices(document.Lookups.Skills);
        Filters =
        [
            new(FilterAll, "Tutti i nemici"),
            new(FilterFusion, "Collegati a Fusion"),
            new(FilterRpgMaker, "Solo RPG Maker"),
            new(FilterBoss, "Boss"),
            new(FilterIssues, "Con problemi"),
            new(FilterFree, "Slot liberi"),
        ];
        _selectedFilter = Filters[0];
        Session.PropertyChanged += Session_PropertyChanged;
        RebuildRoster();
        SelectedRow = Rows.FirstOrDefault(row => row.Entry.IsEnemy);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public FusionEnemyWorkspaceDocument Document { get; }

    public FusionBossEditSession Session { get; }

    public FusionEnemyEditor Editor { get; }

    /// <summary>Collegato dalla pagina principale: salva il documento con i controlli comuni.</summary>
    public Func<Task>? SaveHandler { get; set; }

    public string ProjectPath => Document.ProjectPath;

    // ---- Elenco ---------------------------------------------------------------------------------

    public ObservableCollection<FusionEnemyRowViewModel> Rows { get; } = [];

    public IReadOnlyList<FusionBossChoice> Filters { get; }

    public FusionBossChoice SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            if (value is null || ReferenceEquals(_selectedFilter, value))
            {
                return;
            }
            _selectedFilter = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value)
            {
                return;
            }
            _searchText = value ?? string.Empty;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public FusionEnemyRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (value is { IsHeader: true } || ReferenceEquals(_selectedRow, value))
            {
                return;
            }
            CommitPendingEdits();
            _selectedRow = value;
            if (value is not null)
            {
                _isRulesSelected = false;
            }
            Message = string.Empty;
            RebuildDetail();
            OnPropertyChanged();
            NotifyMode();
        }
    }

    public string SummaryText
    {
        get
        {
            var enemies = _roster.Count(entry => entry.IsEnemy);
            var linked = _roster.Count(entry => entry.IsEnemy && entry.HasEntity);
            var free = _roster.Count(entry => entry.State == FusionEnemyLinkState.EmptySlot);
            return Document.HasCombat
                ? $"{enemies} nemici · {linked} collegati a Fusion · {free} slot liberi"
                : $"{enemies} nemici · {free} slot liberi";
        }
    }

    public int ErrorCount => _roster.Sum(entry => entry.ErrorCount);

    public int WarningCount => _roster.Sum(entry => entry.WarningCount) + Document.LoadDiagnostics.Count;

    public string HealthText => ErrorCount > 0
        ? (ErrorCount == 1 ? "1 errore" : $"{ErrorCount} errori")
        : WarningCount > 0
            ? (WarningCount == 1 ? "1 avviso" : $"{WarningCount} avvisi")
            : "Tutto a posto";

    public bool HasErrors => ErrorCount > 0;

    public bool HasWarningsOnly => ErrorCount == 0 && WarningCount > 0;

    public bool IsHealthy => ErrorCount == 0 && WarningCount == 0;

    public IReadOnlyList<string> LoadMessages => Document.LoadDiagnostics.Select(item => item.Message).ToArray();

    public bool HasLoadMessages => Document.LoadDiagnostics.Count > 0;

    public bool HasCombat => Document.HasCombat;

    public bool IsDirty => Session.IsDirty;

    /// <summary>Quali file verranno scritti dal prossimo salvataggio.</summary>
    public string DirtyFilesText
    {
        get
        {
            var names = Session.DirtySources
                .Select(source => Session.SnapshotOf(source)?.SourcePath)
                .OfType<string>()
                .Select(Path.GetFileName)
                .ToArray();
            return names.Length == 0 ? string.Empty : $"Da salvare: {string.Join(", ", names)}";
        }
    }

    public string Message
    {
        get => _message;
        private set
        {
            if (_message != value)
            {
                _message = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasMessage));
            }
        }
    }

    public bool HasMessage => _message.Length > 0;

    // ---- Modalità del pannello di dettaglio -----------------------------------------------------

    public bool IsRulesSelected => _isRulesSelected;

    public bool IsEnemySelected => !_isRulesSelected && _selectedRow is { IsEmptySlot: false };

    public bool IsEmptySlotSelected => !_isRulesSelected && _selectedRow is { IsEmptySlot: true };

    public bool IsNothingSelected => !_isRulesSelected && _selectedRow is null;

    /// <summary>Su finestre strette l'elenco e il dettaglio si alternano: true = si sta guardando il dettaglio.</summary>
    public bool HasDetail => _isRulesSelected || _selectedRow is not null;

    public void ShowRules()
    {
        if (!HasCombat)
        {
            return;
        }
        CommitPendingEdits();
        _isRulesSelected = true;
        _selectedRow = null;
        OnPropertyChanged(nameof(SelectedRow));
        RebuildRules();
        NotifyMode();
    }

    public void BackToList()
    {
        CommitPendingEdits();
        _isRulesSelected = false;
        _selectedRow = null;
        OnPropertyChanged(nameof(SelectedRow));
        RebuildDetail();
        NotifyMode();
    }

    // ---- Scheda del nemico ----------------------------------------------------------------------

    public string Title => _selectedRow?.Name ?? string.Empty;

    public string Subtitle
    {
        get
        {
            if (_selectedRow is not { } row)
            {
                return string.Empty;
            }
            var parts = new List<string> { $"Nemico {row.IdText} di RPG Maker" };
            if (row.Entry.Group.Length > 0)
            {
                parts.Add(row.Entry.Group);
            }
            return string.Join(" · ", parts);
        }
    }

    public string StateLabel => _selectedRow?.Entry.StateLabel ?? string.Empty;

    public string EntityKeyText => _selectedRow?.Entry.EntityId ?? string.Empty;

    public bool HasEntity => _selectedRow?.Entry.HasEntity == true;

    public bool CanLink => HasCombat && IsEnemySelected && !HasEntity;

    public bool IsBoss => _selectedRow?.Entry.IsBoss == true;

    public string BossText => _selectedRow is { Entry.IsBoss: true } row
        ? $"È il boss di: {string.Join(", ", row.Entry.BossIds)}. Barre di vita, scudo e fasi si modificano in Fusion Boss Battle."
        : string.Empty;

    public IReadOnlyList<FusionBossFieldViewModel> IdentityFields { get; private set; } = [];

    public IReadOnlyList<FusionBossFieldViewModel> StatFields { get; private set; } = [];

    public IReadOnlyList<FusionBossFieldViewModel> BehaviorFields { get; private set; } = [];

    public IReadOnlyList<FusionBossFieldViewModel> AdvancedBehaviorFields { get; private set; } = [];

    public IReadOnlyList<FusionBossFieldViewModel> FusionFields { get; private set; } = [];

    public IReadOnlyList<FusionBossFieldViewModel> NoteFields { get; private set; } = [];

    public ObservableCollection<FusionEnemyActionViewModel> Actions { get; } = [];

    public ObservableCollection<FusionBossTagViewModel> Tags { get; } = [];

    public FusionEnemyRewardBlockViewModel? Rewards { get; private set; }

    public bool HasRewards => Rewards is not null;

    /// <summary>Le ricompense che arrivano dalle regole condivise, in parole.</summary>
    public IReadOnlyList<FusionBossInfoLine> InheritedRewards { get; private set; } = [];

    public bool HasInheritedRewards => InheritedRewards.Count > 0;

    public IReadOnlyList<FusionEnemyDiagnosticLine> Diagnostics { get; private set; } = [];

    public bool HasDiagnostics => Diagnostics.Count > 0;

    public IReadOnlyList<FusionBossInfoLine> Usages { get; private set; } = [];

    public bool HasUsages => Usages.Count > 0;

    public string UsageSummary => Usages.Count == 0
        ? "Non risulta usato in nessuna mappa, scontro o boss."
        : string.Empty;

    public IReadOnlyList<FusionBossInfoLine> PrefabLines { get; private set; } = [];

    public string ActionError { get; private set; } = string.Empty;

    public bool HasActionError => ActionError.Length > 0;

    public string TagError { get; private set; } = string.Empty;

    public bool HasTagError => TagError.Length > 0;

    public string NewTagText
    {
        get => _newTagText;
        set
        {
            if (_newTagText != value)
            {
                _newTagText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

    public string LinkKeyText
    {
        get => _linkKeyText;
        set
        {
            if (_linkKeyText != value)
            {
                _linkKeyText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

    public string LinkTagsText
    {
        get => _linkTagsText;
        set
        {
            if (_linkTagsText != value)
            {
                _linkTagsText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

    public string LinkError { get; private set; } = string.Empty;

    public bool HasLinkError => LinkError.Length > 0;

    public void AddAction()
    {
        Actions.Add(new FusionEnemyActionViewModel(new FusionEnemyAction(0, 5), _skillChoices, WriteActions));
    }

    public void RemoveAction(FusionEnemyActionViewModel row)
    {
        if (Actions.Remove(row))
        {
            WriteActions();
        }
    }

    public void AddTags()
    {
        if (_selectedRow is not { Entry.HasEntity: true } row)
        {
            return;
        }
        var added = SplitTags(_newTagText);
        if (added.Count == 0)
        {
            return;
        }
        var tags = Tags.Select(tag => tag.Tag).Concat(added).ToArray();
        SetTagError(Editor.Bosses.SetTags(row.Entry.EntityId, tags));
        if (!HasTagError)
        {
            NewTagText = string.Empty;
        }
    }

    public void RemoveTag(FusionBossTagViewModel tag)
    {
        if (_selectedRow is { Entry.HasEntity: true } row)
        {
            SetTagError(Editor.Bosses.SetTags(
                row.Entry.EntityId,
                Tags.Where(item => !ReferenceEquals(item, tag)).Select(item => item.Tag).ToArray()));
        }
    }

    /// <summary>Collega a Fusion un nemico che esiste solo in RPG Maker.</summary>
    public void LinkToFusion()
    {
        if (_selectedRow is not { } row)
        {
            return;
        }
        var enemyId = row.Entry.EnemyId;
        LinkError = Editor.LinkToFusion(enemyId, _linkKeyText.Trim(), SplitTags(_linkTagsText), row.Entry.Prefab) ?? string.Empty;
        OnPropertyChanged(nameof(LinkError));
        OnPropertyChanged(nameof(HasLinkError));
        if (!HasLinkError)
        {
            Select(enemyId);
        }
    }

    // ---- Regole condivise -----------------------------------------------------------------------

    public ObservableCollection<FusionEnemyRuleViewModel> Rules { get; } = [];

    public FusionEnemyRuleViewModel? SelectedRule
    {
        get => _selectedRule;
        set
        {
            if (value is null || Equals(_selectedRule, value))
            {
                return;
            }
            CommitPendingEdits();
            _selectedRule = value;
            OnPropertyChanged();
            RebuildRuleDetail();
        }
    }

    public FusionEnemyRewardBlockViewModel? RuleRewards { get; private set; }

    public bool HasRuleRewards => RuleRewards is not null;

    public string RuleTitle => _selectedRule?.Label ?? string.Empty;

    public string RuleAffectedText { get; private set; } = string.Empty;

    public bool CanRemoveRule => _selectedRule is { IsGlobal: false };

    public string RuleError { get; private set; } = string.Empty;

    public bool HasRuleError => RuleError.Length > 0;

    public string NewRuleTagText
    {
        get => _newRuleTagText;
        set
        {
            if (_newRuleTagText != value)
            {
                _newRuleTagText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>I tag già usati dai nemici, come suggerimento per una nuova regola.</summary>
    public string KnownTagsText
    {
        get
        {
            var tags = Editor.Entities()
                .SelectMany(entity => Editor.Bosses.ReadTags(entity.EntityId))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return tags.Length == 0 ? string.Empty : $"Tag in uso: {string.Join(", ", tags)}";
        }
    }

    public void AddRule()
    {
        var tag = _newRuleTagText.Trim();
        SetRuleError(Editor.AddTagRule(tag));
        if (!HasRuleError)
        {
            NewRuleTagText = string.Empty;
            RebuildRules();
            SelectedRule = Rules.FirstOrDefault(rule => string.Equals(rule.Tag, tag, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void RemoveSelectedRule()
    {
        if (_selectedRule is not { Tag: { } tag })
        {
            return;
        }
        SetRuleError(Editor.RemoveTagRule(tag));
        if (!HasRuleError)
        {
            _selectedRule = null;
            RebuildRules();
        }
    }

    // ---- Creazione ------------------------------------------------------------------------------

    /// <summary>I nemici da cui si può partire: prima quelli con un prefab, che danno un nemico evocabile.</summary>
    public IReadOnlyList<FusionBossChoice> ModelChoices => _roster
        .Where(entry => entry.IsEnemy && entry.EnemyId > 0 && Editor.Record(entry.EnemyId) is not null)
        .OrderByDescending(entry => entry.Prefab is not null)
        .ThenBy(entry => entry.EnemyId)
        .Select(entry => new FusionBossChoice(
            entry.EnemyId.ToString(CultureInfo.InvariantCulture),
            entry.Prefab is not null
                ? $"{entry.Name} (#{entry.EnemyId})"
                : $"{entry.Name} (#{entry.EnemyId}) · senza prefab"))
        .ToArray();

    public IReadOnlyList<FusionBossChoice> FreeSlotChoices => FusionEnemyCreation
        .FreeSlots(Editor, ReservedEnemyIds())
        .Select(id => new FusionBossChoice(
            id.ToString(CultureInfo.InvariantCulture),
            string.Create(CultureInfo.InvariantCulture, $"#{id}{GroupSuffix(id)}")))
        .ToArray();

    public bool ModelHasPrefab(int enemyId) =>
        _roster.Any(entry => entry.EnemyId == enemyId && entry.Prefab is not null);

    public IReadOnlyList<string> ModelTags(int enemyId) =>
        _roster.FirstOrDefault(entry => entry.EnemyId == enemyId)?.Tags ?? [];

    public string SpawnMapName => Document.SpawnMapName;

    public bool HasSpawnMap => Document.HasSpawnMap;

    /// <summary>«Vermiglio Corazzato» → «vermiglioCorazzato», senza accenti né simboli.</summary>
    public static string SuggestEntityId(string name)
    {
        var builder = new StringBuilder();
        var upper = false;
        foreach (var character in (name ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            if (!char.IsAsciiLetterOrDigit(character))
            {
                upper = builder.Length > 0;
                continue;
            }
            if (builder.Length == 0 && !char.IsAsciiLetter(character))
            {
                continue;
            }
            builder.Append(builder.Length == 0
                ? char.ToLowerInvariant(character)
                : upper ? char.ToUpperInvariant(character) : character);
            upper = false;
        }
        return builder.ToString();
    }

    public FusionEnemyCreationResult Create(FusionEnemyCreationDraft draft)
    {
        CommitPendingEdits();
        var result = FusionEnemyCreation.Create(Editor, draft, Document.SpawnMapId, ReservedEnemyIds());
        if (result.Succeeded)
        {
            SearchText = string.Empty;
            SelectedFilter = Filters[0];
            Select(result.EnemyId);
            Message = result.PrefabEventId > 0
                ? $"Creato «{draft.Name.Trim()}» nello slot #{result.EnemyId}, con il prefab {result.PrefabEventId} su {Document.SpawnMapName}. Non è ancora sul disco: premi Salva."
                : $"Creato «{draft.Name.Trim()}» nello slot #{result.EnemyId}. Non è ancora sul disco: premi Salva.";
        }
        return result;
    }

    public void Select(int enemyId)
    {
        RebuildRoster();
        var row = Rows.FirstOrDefault(candidate => candidate.Entry.EnemyId == enemyId && !candidate.IsHeader);
        if (row is not null)
        {
            _selectedRow = null;
            SelectedRow = row;
        }
    }

    // ---- Sincronizzazione con la sessione ---------------------------------------------------------

    /// <summary>Registra nella sessione ciò che è stato scritto nelle caselle e non ancora confermato.</summary>
    public bool HasPendingEdits => AllFields().Any(field => field.HasPendingChanges) || Rewards?.HasPendingEdits == true || RuleRewards?.HasPendingEdits == true;

    public bool CommitPendingEdits()
    {
        if (_refreshing)
        {
            return false;
        }
        var changed = false;
        foreach (var field in AllFields())
        {
            changed |= field.Commit();
        }
        if (Actions.Count > 0 && _selectedRow is not null)
        {
            WriteActions();
        }
        changed |= Rewards?.CommitPendingEdits() == true;
        changed |= RuleRewards?.CommitPendingEdits() == true;
        return changed;
    }

    public void Dispose() => Session.PropertyChanged -= Session_PropertyChanged;

    private void Session_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(FusionBossEditSession.WorkingState))
        {
            Refresh();
        }
        if (args.PropertyName == nameof(FusionBossEditSession.IsDirty))
        {
            OnPropertyChanged(nameof(IsDirty));
        }
    }

    private void Refresh()
    {
        if (_refreshing)
        {
            return;
        }
        _refreshing = true;
        try
        {
            RebuildRoster();
            foreach (var field in AllFields())
            {
                field.Refresh();
            }
            if (!_writingRows)
            {
                RebuildRowsOfDetail();
            }
            Rewards?.Refresh();
            RuleRewards?.Refresh();
            RefreshDerived();
            if (_isRulesSelected)
            {
                RefreshRuleList();
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private IEnumerable<FusionBossFieldViewModel> AllFields() =>
        IdentityFields.Concat(StatFields).Concat(BehaviorFields).Concat(AdvancedBehaviorFields)
            .Concat(FusionFields).Concat(NoteFields);

    private IReadOnlySet<int> ReservedEnemyIds() => Document.Usages.Keys.ToHashSet();

    private string GroupSuffix(int enemyId) =>
        _roster.FirstOrDefault(entry => entry.EnemyId == enemyId) is { Group.Length: > 0 } entry
            ? $" · sotto «{entry.Group}»"
            : string.Empty;

    private void RebuildRoster()
    {
        _roster = FusionEnemyRoster.Build(Editor, Document);
        ApplyFilter();
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(HealthText));
        OnPropertyChanged(nameof(ErrorCount));
        OnPropertyChanged(nameof(WarningCount));
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(HasWarningsOnly));
        OnPropertyChanged(nameof(IsHealthy));
        OnPropertyChanged(nameof(DirtyFilesText));
    }

    private void ApplyFilter()
    {
        var search = _searchText.Trim();
        bool Matches(FusionEnemyRosterEntry entry)
        {
            var filter = _selectedFilter.Value;
            if (entry.State == FusionEnemyLinkState.Header)
            {
                return filter == FilterAll && search.Length == 0;
            }
            if (entry.State == FusionEnemyLinkState.EmptySlot)
            {
                return filter == FilterFree && search.Length == 0;
            }
            var visible = filter switch
            {
                FilterFusion => entry.HasEntity,
                FilterRpgMaker => !entry.HasEntity,
                FilterBoss => entry.IsBoss,
                FilterIssues => entry.ErrorCount + entry.WarningCount > 0,
                FilterFree => false,
                _ => true,
            };
            return visible && (search.Length == 0 ||
                entry.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
                entry.EntityId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                entry.Tags.Any(tag => tag.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
                entry.EnemyId.ToString(CultureInfo.InvariantCulture) == search.TrimStart('#'));
        }

        var wanted = _roster.Where(Matches).ToArray();
        var existing = Rows.ToDictionary(row => row.Key);
        var selectedKey = _selectedRow?.Key;
        var next = new List<FusionEnemyRowViewModel>(wanted.Length);
        foreach (var entry in wanted)
        {
            var key = string.Create(CultureInfo.InvariantCulture, $"{entry.EnemyId}|{entry.EntityId}");
            if (existing.TryGetValue(key, out var row))
            {
                row.Update(entry);
            }
            else
            {
                row = new FusionEnemyRowViewModel(entry);
            }
            row.IsModified = IsRowModified(entry);
            next.Add(row);
        }
        // Si tocca la collezione solo se cambia davvero: la lista non perde scorrimento e selezione.
        if (!next.SequenceEqual(Rows))
        {
            Rows.Clear();
            foreach (var row in next)
            {
                Rows.Add(row);
            }
        }
        if (selectedKey is not null && _selectedRow is not null && !next.Contains(_selectedRow))
        {
            // Il nemico scelto resta aperto anche se il filtro lo nasconde; si aggiornano solo i suoi dati.
            var entry = _roster.FirstOrDefault(candidate =>
                string.Create(CultureInfo.InvariantCulture, $"{candidate.EnemyId}|{candidate.EntityId}") == selectedKey);
            if (entry is not null)
            {
                _selectedRow.Update(entry);
            }
        }
    }

    private bool IsRowModified(FusionEnemyRosterEntry entry)
    {
        if (!Session.IsDirty || !entry.IsEnemy)
        {
            return false;
        }
        if (entry.EnemyId > 0 && Editor.RecordPointer(entry.EnemyId) is { } pointer &&
            !JsonNode.DeepEquals(Session.GetValue(Enemies, pointer), Session.GetOriginalValue(Enemies, pointer)))
        {
            return true;
        }
        if (entry.HasEntity)
        {
            var entityPointer = FusionEnemyEditor.EntityPointer(entry.EntityId);
            return !JsonNode.DeepEquals(Session.GetValue(Combat, entityPointer), Session.GetOriginalValue(Combat, entityPointer));
        }
        return false;
    }

    private void NotifyMode()
    {
        OnPropertyChanged(nameof(IsRulesSelected));
        OnPropertyChanged(nameof(IsEnemySelected));
        OnPropertyChanged(nameof(IsEmptySlotSelected));
        OnPropertyChanged(nameof(IsNothingSelected));
        OnPropertyChanged(nameof(HasDetail));
    }

    // ---- Costruzione della scheda ---------------------------------------------------------------

    private void RebuildDetail()
    {
        IdentityFields = [];
        StatFields = [];
        BehaviorFields = [];
        AdvancedBehaviorFields = [];
        FusionFields = [];
        NoteFields = [];
        Rewards = null;
        Actions.Clear();
        Tags.Clear();
        SetActionError(null);
        SetTagError(null);
        LinkError = string.Empty;

        if (_selectedRow is { IsEmptySlot: false } row && row.Entry.EnemyId > 0 && Editor.Record(row.Entry.EnemyId) is not null)
        {
            var enemyId = row.Entry.EnemyId;
            var entityId = row.Entry.EntityId;
            IdentityFields = BuildIdentityFields(enemyId, entityId);
            StatFields = BuildStatFields(enemyId);
            var behavior = FusionEnemyAbsCatalog.Fields.Select(field => BuildAbsField(enemyId, field)).ToArray();
            BehaviorFields = behavior.Take(8).ToArray();
            AdvancedBehaviorFields = behavior.Skip(8).ToArray();
            NoteFields = [BuildNoteField(enemyId)];
            if (entityId.Length > 0)
            {
                FusionFields = BuildFusionFields(entityId);
                Rewards = BuildPersonalRewards(enemyId, entityId);
            }
            else
            {
                StatFields = [.. StatFields, .. BuildLegacyRewardFields(enemyId)];
                _linkKeyText = SuggestEntityId(row.Entry.Name);
                _linkTagsText = "enemy";
            }
            RebuildRowsOfDetail();
        }
        else if (_selectedRow is { Entry.HasEntity: true } orphan)
        {
            // Voce Fusion senza scheda: si può almeno correggere la voce.
            FusionFields = BuildFusionFields(orphan.Entry.EntityId);
            Rewards = BuildPersonalRewards(0, orphan.Entry.EntityId);
            RebuildRowsOfDetail();
        }
        RefreshDerived();
        foreach (var name in new[]
                 {
                     nameof(IdentityFields), nameof(StatFields), nameof(BehaviorFields), nameof(AdvancedBehaviorFields),
                     nameof(FusionFields), nameof(NoteFields), nameof(Rewards), nameof(HasRewards), nameof(LinkKeyText),
                     nameof(LinkTagsText), nameof(LinkError), nameof(HasLinkError),
                 })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>Abilità e tag: elenchi che si ricostruiscono dalla sessione (non mentre li si sta scrivendo).</summary>
    private void RebuildRowsOfDetail()
    {
        if (_selectedRow is not { } row)
        {
            return;
        }
        var savedActions = row.Entry.EnemyId > 0 ? Editor.ReadActions(row.Entry.EnemyId) : [];
        var shownActions = Actions.Where(action => action.SelectedSkill is not null).Select(action => action.ToAction());
        // Se l'elenco mostrato coincide già con i dati non lo si ricrea: chi sta scrivendo non perde il cursore.
        if (row.Entry.EnemyId > 0 && !savedActions.SequenceEqual(shownActions))
        {
            var pending = Actions.Where(action => action.SelectedSkill is null).ToArray();
            Actions.Clear();
            foreach (var action in savedActions)
            {
                Actions.Add(new FusionEnemyActionViewModel(action, _skillChoices, WriteActions));
            }
            foreach (var action in pending)
            {
                Actions.Add(action);
            }
        }
        var savedTags = row.Entry.HasEntity ? Editor.Bosses.ReadTags(row.Entry.EntityId) : [];
        if (!savedTags.SequenceEqual(Tags.Select(tag => tag.Tag)))
        {
            Tags.Clear();
            foreach (var tag in savedTags)
            {
                Tags.Add(new FusionBossTagViewModel(tag));
            }
        }
    }

    /// <summary>Tutto ciò che si ricava dai dati: titolo, stato, problemi, usi, ricompense ereditate.</summary>
    private void RefreshDerived()
    {
        var entry = _selectedRow?.Entry;
        Diagnostics = entry?.Diagnostics
            .OrderByDescending(item => item.Severity)
            .Select(item => new FusionEnemyDiagnosticLine(item))
            .ToArray() ?? [];
        Usages = entry?.Usages
            .Select(usage => new FusionBossInfoLine(usage.Kind, usage.Label, usage.Detail))
            .ToArray() ?? [];
        PrefabLines = BuildPrefabLines(entry);
        InheritedRewards = entry is { HasEntity: true }
            ? Editor.RewardSources(entry.EntityId)
                .Where(source => !source.Id.StartsWith("enemy:", StringComparison.Ordinal))
                .Select(source => new FusionBossInfoLine(source.Label, DescribeRewards(source)))
                .ToArray()
            : [];
        foreach (var name in new[]
                 {
                     nameof(Title), nameof(Subtitle), nameof(StateLabel), nameof(EntityKeyText), nameof(HasEntity),
                     nameof(CanLink), nameof(IsBoss), nameof(BossText), nameof(Diagnostics), nameof(HasDiagnostics),
                     nameof(Usages), nameof(HasUsages), nameof(UsageSummary), nameof(PrefabLines),
                     nameof(InheritedRewards), nameof(HasInheritedRewards), nameof(DirtyFilesText),
                     nameof(ModelChoices), nameof(FreeSlotChoices),
                 })
        {
            OnPropertyChanged(name);
        }
    }

    private IReadOnlyList<FusionBossInfoLine> BuildPrefabLines(FusionEnemyRosterEntry? entry)
    {
        if (entry is null || !entry.IsEnemy)
        {
            return [];
        }
        if (entry.Prefab is not { } prefab)
        {
            return
            [
                new("Prefab", "Nessuno", Document.HasSpawnMap
                    ? $"Su {Document.SpawnMapName} non c'è un evento con il commento <ABS:{entry.EnemyId}>."
                    : "Studio non ha individuato la mappa dei prefab."),
            ];
        }
        var lines = new List<FusionBossInfoLine>
        {
            new("Prefab", $"Evento {prefab.EventId} «{prefab.Name}»", Document.SpawnMapName),
            new("Aspetto", prefab.CharacterName.Length > 0 ? $"{prefab.CharacterName} · riquadro {prefab.CharacterIndex}" : "Nessuna immagine"),
        };
        if (prefab.Overrides.Count > 0)
        {
            lines.Add(new(
                "Parametri sull'evento",
                string.Join(" ", prefab.Overrides),
                "Hanno la precedenza su quelli della scheda: si cambiano in RPG Maker, sull'evento prefab."));
        }
        return lines;
    }

    private string DescribeRewards(FusionEnemyRewardSource source)
    {
        var parts = new List<string>();
        if (source.Experience > 0)
        {
            parts.Add($"{source.Experience:0} esperienza");
        }
        if (source.Gold > 0)
        {
            parts.Add($"{source.Gold:0} Rod");
        }
        if (source.Tp > 0 || source.TpVariableId > 0)
        {
            parts.Add(source.TpVariableId > 0
                ? $"{source.Tp:0} punti tecnica + variabile {source.TpVariableId}"
                : $"{source.Tp:0} punti tecnica");
        }
        parts.AddRange(source.Drops.Select(drop =>
            $"{FusionEnemyLookups.NameOf(Document.Lookups.ForDrop(drop.Type), drop.DataId)} ×{drop.Quantity} ({drop.Chance * 100:0.##}%)"));
        parts.AddRange(source.FlyingBonuses.Select(bonus => $"sfera {bonus.Id} ({bonus.Chance * 100:0.##}%)"));
        return parts.Count == 0 ? "Niente" : string.Join(" · ", parts);
    }

    private IReadOnlyList<FusionBossFieldViewModel> BuildIdentityFields(int enemyId, string entityId)
    {
        var record = Editor.RecordPointer(enemyId)!;
        var fields = new List<FusionBossFieldViewModel>
        {
            new(
                "Nome",
                FusionBossFieldKind.Text,
                () => Editor.ReadRecordText(enemyId, "name"),
                text => Editor.SetName(enemyId, text),
                () => IsModified(Enemies, $"{record}/name"),
                () => Editor.SetName(enemyId, FusionBossJson.AsString(Session.GetOriginalValue(Enemies, $"{record}/name"))),
                hint: entityId.Length > 0 ? "Cambia anche quello in Fusion, se era uguale." : null,
                technicalPath: "Enemies.json · name"),
        };
        if (entityId.Length > 0)
        {
            var pointer = $"{FusionEnemyEditor.EntityPointer(entityId)}/name";
            fields.Add(new(
                "Nome in Fusion",
                FusionBossFieldKind.Text,
                () => Editor.ReadEntityText(entityId, "name"),
                text => Editor.SetEntityName(entityId, text),
                () => IsModified(Combat, pointer),
                () => ResetValue(Combat, pointer),
                hint: "Usato da Fusion (barra del boss, diagnostica).",
                technicalPath: $"FusionCombat.json · enemies.{entityId}.name"));
        }
        var elements = Choices(Document.Lookups.Elements);
        if (elements.Count > 0)
        {
            fields.Add(new(
                "Elemento d'attacco",
                FusionBossFieldKind.Choice,
                () => Editor.ReadAttackElement(enemyId)?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                value => Editor.SetAttackElement(enemyId, int.Parse(value, CultureInfo.InvariantCulture)),
                () => IsModified(Enemies, $"{record}/traits"),
                () => ResetValue(Enemies, $"{record}/traits"),
                hint: "L'elemento dei suoi colpi normali.",
                choices: elements));
        }
        return fields;
    }

    private IReadOnlyList<FusionBossFieldViewModel> BuildStatFields(int enemyId)
    {
        var record = Editor.RecordPointer(enemyId)!;
        var fields = new List<FusionBossFieldViewModel>();
        foreach (var stat in FusionBossStats.All)
        {
            var pointer = $"{record}/params/{stat.Index}";
            fields.Add(new(
                stat.Label,
                FusionBossFieldKind.Integer,
                () => FormatNumber(Editor.Bosses.ReadStat(enemyId, stat.Index)),
                text => FusionBossFieldViewModel.TryParseNumber(text, out var value)
                    ? Editor.Bosses.SetStat(enemyId, stat.Index, value)
                    : $"{stat.Label}: inserisci un numero.",
                () => IsModified(Enemies, pointer),
                () => ResetValue(Enemies, pointer),
                hint: stat.Hint,
                code: stat.Code));
        }
        foreach (var rate in FusionBossRates.All)
        {
            fields.Add(new(
                rate.Label,
                FusionBossFieldKind.Percent,
                () => FormatNumber(Editor.Bosses.ReadRate(enemyId, rate.ExParameterId)),
                text => FusionBossFieldViewModel.TryParseNumber(text.TrimEnd('%', ' '), out var value)
                    ? Editor.Bosses.SetRate(enemyId, rate.ExParameterId, value)
                    : $"{rate.Label}: inserisci un numero.",
                () => IsModified(Enemies, $"{record}/traits"),
                () => ResetValue(Enemies, $"{record}/traits"),
                hint: rate.Hint,
                unit: "%",
                code: rate.Code));
        }
        return fields;
    }

    /// <summary>Per un nemico non collegato a Fusion le ricompense sono quelle della scheda.</summary>
    private IReadOnlyList<FusionBossFieldViewModel> BuildLegacyRewardFields(int enemyId)
    {
        var record = Editor.RecordPointer(enemyId)!;
        return new[] { ("exp", "Esperienza"), ("gold", "Rod") }
            .Select(item => new FusionBossFieldViewModel(
                item.Item2,
                FusionBossFieldKind.Integer,
                () => FormatNumber(Editor.ReadRecordNumber(enemyId, item.Item1)),
                text => FusionBossFieldViewModel.TryParseNumber(text, out var value)
                    ? Editor.SetRecordInteger(enemyId, item.Item1, value, item.Item2)
                    : $"{item.Item2}: inserisci un numero.",
                () => IsModified(Enemies, $"{record}/{item.Item1}"),
                () => ResetValue(Enemies, $"{record}/{item.Item1}"),
                hint: "Assegnata da Alpha ABS alla sconfitta.",
                technicalPath: $"Enemies.json · {item.Item1}"))
            .ToArray();
    }

    private FusionBossFieldViewModel BuildAbsField(int enemyId, FusionEnemyAbsField field)
    {
        var record = Editor.RecordPointer(enemyId)!;
        string OriginalNote() => FusionBossJson.AsString(Session.GetOriginalValue(Enemies, $"{record}/note")) ?? string.Empty;
        bool Modified() => (FusionEnemyNote.ReadAbsValue(OriginalNote(), field.Key) ?? string.Empty) != Editor.ReadAbs(enemyId, field.Key);
        void Reset() => Editor.SetAbs(enemyId, field.Key, FusionEnemyNote.ReadAbsValue(OriginalNote(), field.Key));
        string? Note() => field.Key == "bonusOnDeadIds" && Editor.ReadAbs(enemyId, field.Key).Length > 0 && HasEntityFor(enemyId)
            ? "Vecchio metodo: le stesse sfere configurate in Fusion vengono saltate per non raddoppiarle."
            : field.Key == "lootDropOnDeath" && !Document.Plugins.ExtendedLoot
                ? "Extended Loot non è attivo: senza, questo parametro non ha effetto."
                : null;

        if (field.Kind == FusionEnemyAbsKind.Toggle)
        {
            var defaultLabel = field.Default == "1" ? "Sì" : "No";
            return new(
                field.Label,
                FusionBossFieldKind.Choice,
                () => Editor.ReadAbs(enemyId, field.Key),
                value => Editor.SetAbs(enemyId, field.Key, value),
                Modified,
                Reset,
                hint: field.Hint,
                note: () => Note() ?? string.Empty,
                technicalPath: $"<ABS> {field.Key}",
                choices:
                [
                    new(string.Empty, $"Predefinito ({defaultLabel})"),
                    new("1", "Sì"),
                    new("0", "No"),
                ]);
        }
        return new(
            field.Label,
            FusionBossFieldKind.Text,
            () => Editor.ReadAbs(enemyId, field.Key),
            text => Editor.SetAbs(enemyId, field.Key, text),
            Modified,
            Reset,
            hint: field.Hint,
            unit: field.Unit,
            placeholder: field.Default.Length > 0 ? $"Predefinito: {field.Default}" : "Non impostato",
            note: () => Note() ?? string.Empty,
            technicalPath: $"<ABS> {field.Key}");
    }

    private bool HasEntityFor(int enemyId) => Editor.EntityOf(enemyId) is not null;

    private FusionBossFieldViewModel BuildNoteField(int enemyId)
    {
        var record = Editor.RecordPointer(enemyId)!;
        return new(
            "Nota del database",
            FusionBossFieldKind.MultilineText,
            () => Editor.ReadRecordText(enemyId, "note"),
            text => Editor.SetNote(enemyId, text),
            () => IsModified(Enemies, $"{record}/note"),
            () => ResetValue(Enemies, $"{record}/note"),
            hint: "Il testo completo della nota: tag di altri plugin e appunti restano come li scrivi.",
            technicalPath: "Enemies.json · note");
    }

    private IReadOnlyList<FusionBossFieldViewModel> BuildFusionFields(string entityId)
    {
        var entity = FusionEnemyEditor.EntityPointer(entityId);
        var fields = new List<FusionBossFieldViewModel>();
        if (Document.Lookups.ScalingProfiles.Count > 0)
        {
            fields.Add(new(
                "Profilo di livello",
                FusionBossFieldKind.Choice,
                () => Editor.ReadEntityText(entityId, "scaling/profile"),
                value => Editor.SetScalingProfile(entityId, value),
                () => IsModified(Combat, $"{entity}/scaling"),
                () => ResetValue(Combat, $"{entity}/scaling"),
                hint: "Come si adatta al livello del gruppo.",
                note: () => "I plugin attuali del gioco non applicano ancora il profilo: per ora è solo dichiarato.",
                choices: Document.Lookups.ScalingProfiles.Select(profile => new FusionBossChoice(profile, profile)).ToArray()));
        }
        fields.Add(new(
            "Tag per le statistiche",
            FusionBossFieldKind.Text,
            () => Editor.ReadEntityText(entityId, "integrations/statisticsTag"),
            text => Editor.SetStatisticsTag(entityId, text),
            () => IsModified(Combat, $"{entity}/integrations"),
            () => ResetValue(Combat, $"{entity}/integrations"),
            hint: "Il nome con cui si contano le sue sconfitte."));
        fields.Add(new(
            "Tag per le missioni",
            FusionBossFieldKind.Text,
            () => string.Join(", ", Editor.ReadQuestTags(entityId)),
            text => Editor.SetQuestTags(entityId, SplitTags(text)),
            () => IsModified(Combat, $"{entity}/integrations"),
            () => ResetValue(Combat, $"{entity}/integrations"),
            hint: "Separati da virgola: le missioni lo riconoscono da questi."));
        fields.Add(new(
            "Voce dell'enciclopedia",
            FusionBossFieldKind.Integer,
            () => FormatNumber(Editor.ReadEntityNumber(entityId, "integrations/encyclopediaEnemyId") ?? 0),
            text => FusionBossFieldViewModel.TryParseNumber(text, out var value)
                ? Editor.SetEncyclopediaEnemyId(entityId, value)
                : "Enciclopedia: inserisci un numero.",
            () => IsModified(Combat, $"{entity}/integrations"),
            () => ResetValue(Combat, $"{entity}/integrations"),
            hint: "ID del nemico mostrato; 0 = nessuna voce."));
        return fields;
    }

    private FusionEnemyRewardBlockViewModel BuildPersonalRewards(int enemyId, string entityId)
    {
        var rewards = $"{FusionEnemyEditor.EntityPointer(entityId)}/rewards";
        FusionBossFieldViewModel Amount(string property, string label, Func<double, string?> write) => new(
            label,
            FusionBossFieldKind.Integer,
            () => FormatNumber(Editor.Bosses.ReadReward(entityId, property) ?? 0),
            text => FusionBossFieldViewModel.TryParseNumber(text, out var value) ? write(value) : $"{label}: inserisci un numero.",
            () => IsModified(Combat, $"{rewards}/{property}"),
            () =>
            {
                if (FusionBossJson.AsNumber(Session.GetOriginalValue(Combat, $"{rewards}/{property}")) is { } original)
                {
                    write(original);
                }
            },
            hint: enemyId > 0 ? "Se la scheda di RPG Maker aveva lo stesso valore, viene aggiornata insieme." : null,
            technicalPath: $"FusionCombat.json · enemies.{entityId}.rewards.{property}");
        return new FusionEnemyRewardBlockViewModel(
            [
                Amount("exp", "Esperienza", value => Editor.Bosses.SetExperience(entityId, value)),
                Amount("gold", "Rod", value => Editor.Bosses.SetGold(entityId, value)),
            ],
            () => Editor.Bosses.ReadDrops(entityId),
            drops => Editor.Bosses.SetDrops(entityId, drops),
            () => Editor.Bosses.ReadFlyingBonuses(entityId),
            bonuses => Editor.Bosses.SetFlyingBonuses(entityId, bonuses),
            _dropLookups,
            BonusHint());
    }

    private string BonusHint() => Document.Lookups.FlyingBonuses.Count == 0
        ? string.Empty
        : "Sfere disponibili: " + string.Join(" · ", Document.Lookups.FlyingBonuses
            .OrderBy(pair => pair.Key)
            .Select(pair => $"{pair.Key} = {pair.Value}"));

    private void WriteActions()
    {
        if (_selectedRow is not { } row || row.Entry.EnemyId <= 0 || _refreshing)
        {
            return;
        }
        var actions = Actions.Where(action => action.SelectedSkill is not null).Select(action => action.ToAction()).ToArray();
        _writingRows = true;
        try
        {
            SetActionError(Editor.SetActions(row.Entry.EnemyId, actions));
        }
        finally
        {
            _writingRows = false;
        }
    }

    private void SetActionError(string? error)
    {
        ActionError = error ?? string.Empty;
        OnPropertyChanged(nameof(ActionError));
        OnPropertyChanged(nameof(HasActionError));
    }

    private void SetTagError(string? error)
    {
        TagError = error ?? string.Empty;
        OnPropertyChanged(nameof(TagError));
        OnPropertyChanged(nameof(HasTagError));
    }

    private void SetRuleError(string? error)
    {
        RuleError = error ?? string.Empty;
        OnPropertyChanged(nameof(RuleError));
        OnPropertyChanged(nameof(HasRuleError));
    }

    // ---- Costruzione delle regole ---------------------------------------------------------------

    private void RebuildRules()
    {
        RefreshRuleList();
        if (_selectedRule is null || !Rules.Contains(_selectedRule))
        {
            _selectedRule = Rules.FirstOrDefault();
            OnPropertyChanged(nameof(SelectedRule));
        }
        RebuildRuleDetail();
    }

    private void RefreshRuleList()
    {
        var next = new List<FusionEnemyRuleViewModel>();
        if (Session.GetValue(Combat, FusionEnemyEditor.GlobalRulePointer) is JsonObject)
        {
            var count = Editor.EntitiesAffectedBy(FusionEnemyEditor.GlobalRulePointer, null).Count;
            next.Add(new(FusionEnemyEditor.GlobalRulePointer, null, "Tutti i nemici", $"{count} nemici Fusion"));
        }
        foreach (var tag in Editor.RuleTags())
        {
            var pointer = FusionEnemyEditor.TagRulePointer(tag);
            var count = Editor.EntitiesAffectedBy(pointer, tag).Count;
            next.Add(new(pointer, tag, $"Tag «{tag}»", count == 1 ? "1 nemico" : $"{count} nemici"));
        }
        if (!next.SequenceEqual(Rules))
        {
            var selectedPointer = _selectedRule?.Pointer;
            Rules.Clear();
            foreach (var rule in next)
            {
                Rules.Add(rule);
            }
            _selectedRule = Rules.FirstOrDefault(rule => rule.Pointer == selectedPointer);
            OnPropertyChanged(nameof(SelectedRule));
        }
        UpdateAffectedText();
        OnPropertyChanged(nameof(KnownTagsText));
    }

    private void RebuildRuleDetail()
    {
        RuleRewards = null;
        if (_selectedRule is { } rule)
        {
            FusionBossFieldViewModel Amount(string property, string label, string hint) => new(
                label,
                FusionBossFieldKind.Integer,
                () => FormatNumber(FusionBossJson.AsNumber(Session.GetValue(Combat, $"{rule.Pointer}/{property}")) ?? 0),
                text => FusionBossFieldViewModel.TryParseNumber(text, out var value)
                    ? Editor.SetRuleAmount(rule.Pointer, property, value, label)
                    : $"{label}: inserisci un numero.",
                () => IsModified(Combat, $"{rule.Pointer}/{property}"),
                () => ResetValue(Combat, $"{rule.Pointer}/{property}"),
                hint: hint);
            RuleRewards = new FusionEnemyRewardBlockViewModel(
                [
                    Amount("exp", "Esperienza", "Si somma a quella personale del nemico."),
                    Amount("gold", "Rod", "Si sommano a quelli personali del nemico."),
                    Amount("tp", "Punti tecnica", "Assegnati al giocatore alla sconfitta."),
                    Amount("tpVariableId", "Variabile dei punti tecnica extra", "ID della variabile da sommare; 0 = nessuna."),
                ],
                () => Editor.ReadRewards(string.Empty, string.Empty, rule.Pointer)?.Drops ?? [],
                drops => Editor.SetRuleDrops(rule.Pointer, drops),
                () => Editor.ReadRewards(string.Empty, string.Empty, rule.Pointer)?.FlyingBonuses ?? [],
                bonuses => Editor.SetRuleFlyingBonuses(rule.Pointer, bonuses),
                _dropLookups,
                BonusHint());
        }
        UpdateAffectedText();
        SetRuleError(null);
        OnPropertyChanged(nameof(RuleRewards));
        OnPropertyChanged(nameof(HasRuleRewards));
        OnPropertyChanged(nameof(RuleTitle));
        OnPropertyChanged(nameof(CanRemoveRule));
    }

    private void UpdateAffectedText()
    {
        if (_selectedRule is not { } rule)
        {
            RuleAffectedText = string.Empty;
        }
        else
        {
            var names = Editor.EntitiesAffectedBy(rule.Pointer, rule.Tag)
                .Select(entityId => Editor.ReadEntityText(entityId, "name") is { Length: > 0 } name ? name : entityId)
                .ToArray();
            RuleAffectedText = names.Length == 0
                ? "Nessun nemico ha questo tag: la regola per ora non ha effetto."
                : $"Ogni modifica vale per {(names.Length == 1 ? "1 nemico" : $"{names.Length} nemici")}: {string.Join(", ", names)}.";
        }
        OnPropertyChanged(nameof(RuleAffectedText));
    }

    // ---- Supporto -------------------------------------------------------------------------------

    private bool IsModified(FusionBossDataSource source, string pointer) =>
        !JsonNode.DeepEquals(Session.GetValue(source, pointer), Session.GetOriginalValue(source, pointer));

    private void ResetValue(FusionBossDataSource source, string pointer)
    {
        try
        {
            if (Session.GetOriginalValue(source, pointer) is { } original)
            {
                Session.SetValue(source, pointer, original);
            }
            else
            {
                Session.RemoveValue(source, pointer);
            }
        }
        catch (InvalidOperationException)
        {
            // Il contenitore originale non esiste più (ad esempio dopo un annulla): non c'è nulla da ripristinare.
        }
    }

    private static IReadOnlyList<FusionBossChoice> Choices(IReadOnlyDictionary<int, string> names) => names
        .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
        .OrderBy(pair => pair.Key)
        .Select(pair => new FusionBossChoice(pair.Key.ToString(CultureInfo.InvariantCulture), $"{pair.Value} (#{pair.Key})"))
        .ToArray();

    private static IReadOnlyList<string> SplitTags(string text) => (text ?? string.Empty)
        .Split([',', ';', ' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string FormatNumber(double? value) =>
        value is { } number ? number.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
