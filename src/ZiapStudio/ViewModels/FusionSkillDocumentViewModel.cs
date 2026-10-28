using System.ComponentModel;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Skills;

namespace ZiapStudio.ViewModels;

public sealed record FusionSkillFilterOption(string Label, FusionSkillCategory? Category = null, int ClassId = 0)
{
    public override string ToString() => Label;
}

public sealed class FusionSkillDocumentViewModel : INotifyPropertyChanged
{
    private FusionSkillFilterOption _selectedCategory;
    private FusionSkillFilterOption _selectedClass;
    private string _searchText = string.Empty;
    private IReadOnlyList<FusionSkill> _filteredSkills = [];
    private FusionSkill? _selectedSkill;

    public FusionSkillDocumentViewModel(FusionSkillWorkspaceDocument document)
    {
        Document = document;
        var yatoCount = document.YatoCount;
        CategoryOptions =
        [
            new FusionSkillFilterOption($"Abilità di Yato ({yatoCount})"),
            .. Enum.GetValues<FusionSkillCategory>()
                .Select(category => new FusionSkillFilterOption(
                    $"{FusionSkillCategoryText.For(category)} ({document.CountOf(category)})",
                    category))
                .Where(option => document.CountOf(option.Category!.Value) > 0),
            new FusionSkillFilterOption($"Tutte ({document.Skills.Count})", ClassId: -1),
        ];
        ClassOptions =
        [
            new FusionSkillFilterOption("Tutte le classi"),
            .. document.Classes.Select(skillClass => new FusionSkillFilterOption(skillClass.Name, ClassId: skillClass.Id)),
        ];
        _selectedCategory = CategoryOptions[0];
        _selectedClass = ClassOptions[0];
        ApplyFilter();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public FusionSkillWorkspaceDocument Document { get; }

    public IReadOnlyList<FusionSkillFilterOption> CategoryOptions { get; }

    public IReadOnlyList<FusionSkillFilterOption> ClassOptions { get; }

    public IReadOnlyList<FusionSkillClass> Classes => Document.Classes;

    public IReadOnlyList<FusionSkillDiagnostic> Diagnostics => Document.Diagnostics;

    public string DiagnosticsHeader => $"Diagnostica ({Diagnostics.Count})";

    public string WorkspaceStatusText => Document.ErrorCount > 0
        ? $"{Document.ErrorCount} errori · {Document.WarningCount} avvisi"
        : $"{Document.WarningCount} avvisi · nessun errore";

    public string InventoryText =>
        $"{Document.YatoCount} abilità di Yato · {Document.CompleteCount} complete · {Document.DraftCount} bozze · " +
        $"{Document.PlaceholderCount} placeholder · {Document.Skills.Count} abilità totali";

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

    public IReadOnlyList<FusionSkill> FilteredSkills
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

    public FusionSkill? SelectedSkill
    {
        get => _selectedSkill;
        set
        {
            if (SetProperty(ref _selectedSkill, value))
            {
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
        }
    }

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
        var skill = Document.Skills.FirstOrDefault(candidate => candidate.Id == skillId);
        if (skill is null)
        {
            return;
        }
        if (!FilteredSkills.Contains(skill))
        {
            _searchText = string.Empty;
            OnPropertyChanged(nameof(SearchText));
            SelectedCategory = CategoryOptions[^1];
        }
        SelectedSkill = skill;
    }

    private void ApplyFilter()
    {
        IEnumerable<FusionSkill> skills = Document.Skills;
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
            .ToArray();
        var previous = SelectedSkill;
        FilteredSkills = ordered;
        SelectedSkill = previous is not null && ordered.Contains(previous)
            ? previous
            : ordered.FirstOrDefault(skill => skill.Readiness == FusionSkillReadiness.Complete) ?? ordered.FirstOrDefault();
    }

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
