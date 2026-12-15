using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Skills;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Fusion.Skills;

namespace ZiapStudio.ViewModels;

public sealed record FusionSkillFilterOption(string Label, FusionSkillCategory? Category = null, int ClassId = 0)
{
    public override string ToString() => Label;
}

/// <summary>Voce stabile della lista: sopravvive alle ricostruzioni dell'inventario.</summary>
public sealed class FusionSkillListItem : INotifyPropertyChanged
{
    private FusionSkill _skill;

    public FusionSkillListItem(FusionSkill skill)
    {
        _skill = skill;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Id => _skill.Id;

    public FusionSkill Skill
    {
        get => _skill;
        set
        {
            _skill = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public string IdText => _skill.IdText;

    public string Name => _skill.Name;

    public string ListSubtitle => _skill.ListSubtitle;
}

public sealed class FusionSkillDocumentViewModel : INotifyPropertyChanged
{
    private readonly DocumentEditSession? _editSession;
    private readonly ZiapProject? _project;
    private readonly FusionSkillWorkspaceService? _workspaceService;
    private readonly FusionSkillFieldEditor _fieldEditor = new();
    private readonly Dictionary<int, FusionSkillListItem> _items = [];
    private FusionSkillWorkspaceDocument _document;
    private FusionSkillFilterOption _selectedCategory;
    private FusionSkillFilterOption _selectedClass;
    private string _searchText = string.Empty;
    private IReadOnlyList<FusionSkillListItem> _filteredSkills = [];
    private FusionSkillListItem? _selectedItem;
    private string _editorStatus = string.Empty;
    private int _rebuildVersion;
    private string _editorLayoutKey = string.Empty;
    private string _newTagName = string.Empty;
    private string _newTagValue = string.Empty;
    private bool _newTagIsAbs;
    private string _newTagError = string.Empty;

    public FusionSkillDocumentViewModel(
        FusionSkillWorkspaceDocument document,
        DocumentEditSession? editSession = null,
        ZiapProject? project = null,
        FusionSkillWorkspaceService? workspaceService = null)
    {
        _document = document;
        _editSession = editSession;
        _project = project;
        _workspaceService = workspaceService;
        foreach (var skill in document.Skills)
        {
            _items[skill.Id] = new FusionSkillListItem(skill);
        }
        CategoryOptions = BuildCategoryOptions(document);
        ClassOptions =
        [
            new FusionSkillFilterOption("Tutte le classi"),
            .. document.Classes.Select(skillClass => new FusionSkillFilterOption(skillClass.Name, ClassId: skillClass.Id)),
        ];
        _selectedCategory = CategoryOptions[0];
        _selectedClass = ClassOptions[0];
        if (_editSession is not null)
        {
            _editSession.PropertyChanged += EditSession_PropertyChanged;
        }
        ApplyFilter();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public FusionSkillWorkspaceDocument Document => _document;

    public bool IsEditable => _editSession is not null;

    public string ModeBadgeText => IsEditable ? "EDITOR" : "READ ONLY";

    public string ModeDescriptionText => "In dismissione: per le abilità di classe usa Database → Classi. " + (IsEditable
        ? "Modifica i campi di Skills.json: le modifiche restano in memoria finché non salvi (Ctrl+S); Annulla/Ripeti dalla barra del documento."
        : "Abilità Hex e di Classe di Yato, armi fisiche e nemici: statistiche RPG Maker MZ e parametri Fusion da Skills.json e States.json.");

    public IReadOnlyList<FusionSkillFilterOption> CategoryOptions { get; }

    public IReadOnlyList<FusionSkillFilterOption> ClassOptions { get; }

    public IReadOnlyList<FusionSkillClass> Classes => _document.Classes;

    public IReadOnlyList<FusionSkillDiagnostic> Diagnostics => _document.Diagnostics;

    public ObservableCollection<FusionSkillEditorGroupViewModel> EditorGroups { get; } = [];

    public string DiagnosticsHeader => $"Diagnostica ({Diagnostics.Count})";

    public string WorkspaceStatusText => _document.ErrorCount > 0
        ? $"{_document.ErrorCount} errori · {_document.WarningCount} avvisi"
        : $"{_document.WarningCount} avvisi · nessun errore";

    public string InventoryText =>
        $"{_document.YatoCount} abilità di Yato · {_document.CompleteCount} complete · {_document.DraftCount} bozze · " +
        $"{_document.PlaceholderCount} placeholder · {_document.Skills.Count} abilità totali";

    public string EditorStatus
    {
        get => _editorStatus;
        private set
        {
            if (SetProperty(ref _editorStatus, value))
            {
                OnPropertyChanged(nameof(HasEditorStatus));
            }
        }
    }

    public bool HasEditorStatus => EditorStatus.Length > 0;

    public string NewTagName
    {
        get => _newTagName;
        set => SetProperty(ref _newTagName, value ?? string.Empty);
    }

    public string NewTagValue
    {
        get => _newTagValue;
        set => SetProperty(ref _newTagValue, value ?? string.Empty);
    }

    public bool NewTagIsAbs
    {
        get => _newTagIsAbs;
        set => SetProperty(ref _newTagIsAbs, value);
    }

    public string NewTagError
    {
        get => _newTagError;
        private set
        {
            if (SetProperty(ref _newTagError, value))
            {
                OnPropertyChanged(nameof(HasNewTagError));
            }
        }
    }

    public bool HasNewTagError => NewTagError.Length > 0;

    public void AddNoteTag()
    {
        if (_editSession is null || SelectedItem is not { } item || FindRecord(item.Id) is not { } record)
        {
            NewTagError = "Nessuna abilità modificabile selezionata.";
            return;
        }

        var edit = _fieldEditor.PrepareAdd(
            record,
            NewTagIsAbs ? FusionSkillFieldTarget.AbsKey : FusionSkillFieldTarget.NoteTag,
            NewTagName,
            NewTagValue);
        if (!edit.IsValid)
        {
            NewTagError = edit.Error!;
            return;
        }
        _editSession.SetValue(item.Id, edit.PropertyPath, edit.Value, "Arsenale abilità");
        if (_editSession.LastRejection is { Allowed: false } rejected)
        {
            NewTagError = rejected.Reason;
            return;
        }
        NewTagError = string.Empty;
        NewTagName = string.Empty;
        NewTagValue = string.Empty;
    }

    public FusionSkillFilterOption SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (value is not null && SetProperty(ref _selectedCategory, value))
            {
                OnPropertyChanged(nameof(IsClassFilterEnabled));
                ApplyFilter();
            }
        }
    }

    public FusionSkillFilterOption SelectedClass
    {
        get => _selectedClass;
        set
        {
            if (value is not null && SetProperty(ref _selectedClass, value))
            {
                ApplyFilter();
            }
        }
    }

    public bool IsClassFilterEnabled =>
        SelectedCategory.ClassId == 0 &&
        SelectedCategory.Category is null or FusionSkillCategory.YatoHex or FusionSkillCategory.YatoClass;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                ApplyFilter();
            }
        }
    }

    public IReadOnlyList<FusionSkillListItem> FilteredSkills
    {
        get => _filteredSkills;
        private set
        {
            if (SetProperty(ref _filteredSkills, value))
            {
                OnPropertyChanged(nameof(FilteredCountText));
            }
        }
    }

    public string FilteredCountText => $"{FilteredSkills.Count} abilità";

    public FusionSkillListItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                RebuildEditor(force: true);
                NotifySelectedSkillChanged();
            }
        }
    }

    public FusionSkill? SelectedSkill => SelectedItem?.Skill;

    public bool HasSelectedSkill => SelectedSkill is not null;

    public bool HasNoSelectedSkill => SelectedSkill is null;

    public bool HasChecks => SelectedSkill?.Checks.Count > 0;

    public bool HasStates => SelectedSkill?.States.Count > 0;

    public bool HasReferences => SelectedSkill?.References.Count > 0;

    public bool HasEffects => SelectedSkill?.Effects.Count > 0;

    public bool HasSpecialGroups => SelectedSkill?.SpecialGroups.Count > 0;

    public string SelectedSkillHeaderText => SelectedSkill is null
        ? string.Empty
        : $"{SelectedSkill.IdText} · {SelectedSkill.CategoryText} · {SelectedSkill.SectionText}";

    public IReadOnlyList<FusionSkillDiagnostic> SelectedSkillDiagnostics => SelectedSkill is null
        ? []
        : Diagnostics.Where(diagnostic => diagnostic.SkillId == SelectedSkill.Id).ToArray();

    public bool HasSelectedSkillDiagnostics => SelectedSkillDiagnostics.Count > 0;

    public void SelectSkill(int skillId)
    {
        if (!_items.TryGetValue(skillId, out var item))
        {
            return;
        }
        if (!FilteredSkills.Contains(item))
        {
            _searchText = string.Empty;
            OnPropertyChanged(nameof(SearchText));
            SelectedCategory = CategoryOptions[^1];
        }
        SelectedItem = item;
    }

    public void Dispose()
    {
        if (_editSession is not null)
        {
            _editSession.PropertyChanged -= EditSession_PropertyChanged;
        }
    }

    private string? CommitField(FusionSkillEditorFieldViewModel field, string input)
    {
        if (_editSession is null || SelectedItem is not { } item)
        {
            return "L'Arsenale è aperto in sola lettura.";
        }
        if (FindRecord(item.Id) is not { } record)
        {
            return $"Il record #{item.Id} non esiste in Skills.json.";
        }

        var edit = _fieldEditor.Prepare(record, field.Definition, input);
        if (!edit.IsValid)
        {
            return edit.Error;
        }
        try
        {
            // La sessione notifica il ChangeSet: la ricostruzione parte da EditSession_PropertyChanged.
            _editSession.SetValue(item.Id, edit.PropertyPath, edit.Value, "Arsenale abilità");
            return _editSession.LastRejection is { Allowed: false } rejected ? rejected.Reason : null;
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
    }

    private void EditSession_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DocumentEditSession.ChangeSet))
        {
            _ = RebuildAsync();
        }
    }

    private async Task RebuildAsync()
    {
        if (_editSession is null || _project is null || _workspaceService is null)
        {
            return;
        }

        var version = ++_rebuildVersion;
        RefreshEditorValues();
        try
        {
            var rebuilt = await _workspaceService.RebuildAsync(_project, _document, _editSession.WorkingState.DeepClone());
            if (version != _rebuildVersion)
            {
                return;
            }
            ApplyDocument(rebuilt);
            EditorStatus = string.Empty;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or IOException)
        {
            EditorStatus = $"Impossibile aggiornare l'inventario: {exception.Message}";
        }
    }

    private void ApplyDocument(FusionSkillWorkspaceDocument document)
    {
        _document = document;
        foreach (var skill in document.Skills)
        {
            if (_items.TryGetValue(skill.Id, out var item))
            {
                item.Skill = skill;
            }
            else
            {
                _items[skill.Id] = new FusionSkillListItem(skill);
            }
        }

        OnPropertyChanged(nameof(Document));
        OnPropertyChanged(nameof(Classes));
        OnPropertyChanged(nameof(Diagnostics));
        OnPropertyChanged(nameof(DiagnosticsHeader));
        OnPropertyChanged(nameof(WorkspaceStatusText));
        OnPropertyChanged(nameof(InventoryText));
        ApplyFilter(keepSelection: true);
        RebuildEditor(force: false);
        NotifySelectedSkillChanged();
    }

    private void RebuildEditor(bool force)
    {
        NewTagError = string.Empty;
        if (_editSession is null || SelectedItem is not { } item || FindRecord(item.Id) is not { } record)
        {
            _editorLayoutKey = string.Empty;
            EditorGroups.Clear();
            return;
        }

        var skill = item.Skill;
        var visible = FusionSkillEditorCatalog.Fields
            .Where(field => !field.YatoOnly || skill.IsYato || IsPresent(record, field))
            .Concat(_fieldEditor.UncataloguedFields(record))
            .ToArray();
        var layoutKey = $"{item.Id}|{string.Join(',', visible.Select(field => field.Key))}";
        if (!force && layoutKey == _editorLayoutKey)
        {
            RefreshEditorValues();
            return;
        }

        // Ricreare i campi sposta il focus: succede solo cambiando abilità o insieme di campi.
        _editorLayoutKey = layoutKey;
        EditorGroups.Clear();
        foreach (var group in visible.GroupBy(field => field.Group))
        {
            EditorGroups.Add(new FusionSkillEditorGroupViewModel(
                group.Key,
                group.Select(field => new FusionSkillEditorFieldViewModel(
                    field,
                    field.Options.Count > 0 ? field.Options : _document.Lookups.For(field.OptionSource),
                    _fieldEditor.Read(record, field),
                    CommitField)).ToArray()));
        }
    }

    private bool IsPresent(JsonObject record, FusionSkillEditorFieldDefinition field)
    {
        var raw = _fieldEditor.Read(record, field);
        return raw.Length > 0 && !(field.Kind == FusionSkillEditorKind.Toggle && field.IsNote && raw == "false");
    }

    private void RefreshEditorValues()
    {
        if (SelectedItem is not { } item || FindRecord(item.Id) is not { } record)
        {
            return;
        }
        foreach (var field in EditorGroups.SelectMany(group => group.Fields))
        {
            var raw = _fieldEditor.Read(record, field.Definition);
            if (raw != field.Raw)
            {
                field.Refresh(raw);
            }
        }
    }

    private JsonObject? FindRecord(int id) =>
        _editSession?.WorkingState is JsonArray records && id > 0 && id < records.Count
            ? records[id] as JsonObject
            : null;

    private void ApplyFilter(bool keepSelection = false)
    {
        IEnumerable<FusionSkill> skills = _document.Skills;
        if (SelectedCategory.Category is { } category)
        {
            skills = skills.Where(skill => skill.Category == category);
        }
        else if (SelectedCategory.ClassId == 0)
        {
            skills = skills.Where(skill => skill.IsYato);
        }

        if (IsClassFilterEnabled && SelectedClass.ClassId > 0)
        {
            skills = skills.Where(skill => skill.ClassId == SelectedClass.ClassId);
        }

        var query = SearchText.Trim();
        if (query.Length > 0)
        {
            skills = skills.Where(skill =>
                skill.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                skill.RawName.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                skill.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) == query.TrimStart('#') ||
                skill.Note.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        // I kit di Yato si leggono per classe e slot, il resto in ordine di database.
        var ordered = skills
            .OrderBy(skill => skill.IsYato ? skill.ClassId : int.MaxValue)
            .ThenBy(skill => skill.IsYato ? (skill.IsHex ? 0 : 1) : 0)
            .ThenBy(skill => skill.IsYato ? skill.Slot ?? int.MaxValue : 0)
            .ThenBy(skill => skill.Id)
            .Select(skill => _items[skill.Id])
            .ToArray();

        var previous = SelectedItem;
        if (!ordered.SequenceEqual(FilteredSkills))
        {
            FilteredSkills = ordered;
        }

        if (keepSelection && previous is not null)
        {
            // L'abilità in modifica resta selezionata anche se esce dal filtro corrente.
            return;
        }
        SelectedItem = previous is not null && ordered.Contains(previous)
            ? previous
            : ordered.FirstOrDefault(item => item.Skill.Readiness == FusionSkillReadiness.Complete) ?? ordered.FirstOrDefault();
    }

    private void NotifySelectedSkillChanged()
    {
        OnPropertyChanged(nameof(SelectedSkill));
        OnPropertyChanged(nameof(HasSelectedSkill));
        OnPropertyChanged(nameof(HasNoSelectedSkill));
        OnPropertyChanged(nameof(HasChecks));
        OnPropertyChanged(nameof(HasStates));
        OnPropertyChanged(nameof(HasReferences));
        OnPropertyChanged(nameof(HasEffects));
        OnPropertyChanged(nameof(HasSpecialGroups));
        OnPropertyChanged(nameof(SelectedSkillDiagnostics));
        OnPropertyChanged(nameof(HasSelectedSkillDiagnostics));
        OnPropertyChanged(nameof(SelectedSkillHeaderText));
    }

    private static IReadOnlyList<FusionSkillFilterOption> BuildCategoryOptions(FusionSkillWorkspaceDocument document) =>
    [
        new FusionSkillFilterOption("Abilità di Yato"),
        .. Enum.GetValues<FusionSkillCategory>()
            .Where(category => document.CountOf(category) > 0)
            .Select(category => new FusionSkillFilterOption(FusionSkillCategoryText.For(category), category)),
        new FusionSkillFilterOption("Tutte", ClassId: -1),
    ];

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
