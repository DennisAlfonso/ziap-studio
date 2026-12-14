using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Core.Fusion.Enemies;

namespace ZiapStudio.ViewModels;

/// <summary>Una riga dell'elenco nemici.</summary>
public sealed class FusionEnemyRowViewModel : INotifyPropertyChanged
{
    private FusionEnemyRosterEntry _entry;
    private bool _isModified;

    public FusionEnemyRowViewModel(FusionEnemyRosterEntry entry) => _entry = entry;

    public event PropertyChangedEventHandler? PropertyChanged;

    public FusionEnemyRosterEntry Entry => _entry;

    /// <summary>Identità stabile tra un ricalcolo e l'altro dell'elenco.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{_entry.EnemyId}|{_entry.EntityId}");

    public bool IsHeader => _entry.State == FusionEnemyLinkState.Header;

    public bool IsEnemy => !IsHeader;

    public bool IsEmptySlot => _entry.State == FusionEnemyLinkState.EmptySlot;

    public string Name => _entry.State == FusionEnemyLinkState.EmptySlot
        ? "Slot libero"
        : _entry.Name.Length > 0 ? _entry.Name : "(senza nome)";

    public string IdText => _entry.EnemyId > 0
        ? string.Create(CultureInfo.InvariantCulture, $"#{_entry.EnemyId}")
        : "—";

    public string Detail => _entry.State switch
    {
        FusionEnemyLinkState.EmptySlot => "Disponibile per un nuovo nemico",
        FusionEnemyLinkState.RpgMakerOnly => "Solo RPG Maker",
        _ => _entry.IsBoss ? $"{_entry.EntityId} · boss" : _entry.EntityId,
    };

    /// <summary>Glifo di stato: evocabile, collegato, solo RPG Maker, slot libero.</summary>
    public string Glyph => _entry.State switch
    {
        FusionEnemyLinkState.Spawnable => "",
        FusionEnemyLinkState.Linked => "",
        FusionEnemyLinkState.EmptySlot => "",
        _ => "",
    };

    public string StateTooltip => _entry.StateLabel;

    public bool HasErrors => _entry.ErrorCount > 0;

    public bool HasWarnings => _entry.ErrorCount == 0 && _entry.WarningCount > 0;

    public bool IsModified
    {
        get => _isModified;
        set
        {
            if (_isModified != value)
            {
                _isModified = value;
                OnPropertyChanged();
            }
        }
    }

    public void Update(FusionEnemyRosterEntry entry)
    {
        _entry = entry;
        OnPropertyChanged(string.Empty);
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>Un'abilità usata dal nemico: quale e con che priorità.</summary>
public sealed class FusionEnemyActionViewModel : INotifyPropertyChanged
{
    private readonly Action _changed;
    private FusionBossChoice? _selectedSkill;
    private string _ratingText;

    public FusionEnemyActionViewModel(
        FusionEnemyAction action,
        IReadOnlyList<FusionBossChoice> skills,
        Action changed)
    {
        _changed = changed;
        var value = action.SkillId.ToString(CultureInfo.InvariantCulture);
        Skills = skills.Any(skill => skill.Value == value) || action.SkillId <= 0
            ? skills
            : [new FusionBossChoice(value, $"#{value} · non trovata nel database"), .. skills];
        _selectedSkill = Skills.FirstOrDefault(skill => skill.Value == value);
        _ratingText = action.Rating.ToString(CultureInfo.CurrentCulture);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<FusionBossChoice> Skills { get; }

    public FusionBossChoice? SelectedSkill
    {
        get => _selectedSkill;
        set
        {
            if (value is null || ReferenceEquals(_selectedSkill, value))
            {
                return;
            }
            _selectedSkill = value;
            OnPropertyChanged();
            _changed();
        }
    }

    public string RatingText
    {
        get => _ratingText;
        set
        {
            if (_ratingText != value)
            {
                _ratingText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

    public void CommitTexts() => _changed();

    public FusionEnemyAction ToAction() => new(
        _selectedSkill is not null && int.TryParse(_selectedSkill.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var skillId) ? skillId : 0,
        FusionBossFieldViewModel.TryParseNumber(_ratingText, out var rating) ? (int)Math.Round(rating) : 0);

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>Un problema o una nota su un nemico, con la gravità pronta per l'interfaccia.</summary>
public sealed record FusionEnemyDiagnosticLine(FusionEnemyDiagnostic Diagnostic)
{
    public string Message => Diagnostic.Message;

    public bool IsError => Diagnostic.Severity == FusionEnemyDiagnosticSeverity.Error;

    public bool IsWarning => Diagnostic.Severity == FusionEnemyDiagnosticSeverity.Warning;

    public bool IsInfo => Diagnostic.Severity == FusionEnemyDiagnosticSeverity.Info;

    public string Glyph => IsError ? "" : IsWarning ? "" : "";
}

/// <summary>Una regola di ricompense condivise (globale o per tag).</summary>
public sealed record FusionEnemyRuleViewModel(string Pointer, string? Tag, string Label, string Detail)
{
    public bool IsGlobal => Tag is null;
}

/// <summary>
/// Un blocco di ricompense modificabile: quantità, oggetti lasciati e sfere bonus. Vale sia per
/// le ricompense personali di un nemico sia per una regola condivisa: cambia solo chi scrive.
/// </summary>
public sealed class FusionEnemyRewardBlockViewModel : INotifyPropertyChanged
{
    private readonly Func<IReadOnlyList<FusionBossDrop>> _readDrops;
    private readonly Func<IReadOnlyList<FusionBossDrop>, string?> _writeDrops;
    private readonly Func<IReadOnlyList<FusionBossFlyingBonus>> _readBonuses;
    private readonly Func<IReadOnlyList<FusionBossFlyingBonus>, string?> _writeBonuses;
    private readonly FusionBossLookups _lookups;
    private bool _writing;
    private string _error = string.Empty;

    public FusionEnemyRewardBlockViewModel(
        IReadOnlyList<FusionBossFieldViewModel> amounts,
        Func<IReadOnlyList<FusionBossDrop>> readDrops,
        Func<IReadOnlyList<FusionBossDrop>, string?> writeDrops,
        Func<IReadOnlyList<FusionBossFlyingBonus>> readBonuses,
        Func<IReadOnlyList<FusionBossFlyingBonus>, string?> writeBonuses,
        FusionBossLookups lookups,
        string bonusHint)
    {
        Amounts = amounts;
        _readDrops = readDrops;
        _writeDrops = writeDrops;
        _readBonuses = readBonuses;
        _writeBonuses = writeBonuses;
        _lookups = lookups;
        BonusHint = bonusHint;
        Rebuild();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<FusionBossFieldViewModel> Amounts { get; }

    public ObservableCollection<FusionBossDropViewModel> Drops { get; } = [];

    public ObservableCollection<FusionBossBonusViewModel> Bonuses { get; } = [];

    /// <summary>Quali sfere esistono nel gioco («1 = BonusGreen · vita…»).</summary>
    public string BonusHint { get; }

    public bool HasBonusHint => BonusHint.Length > 0;

    public string Error
    {
        get => _error;
        private set
        {
            if (_error != value)
            {
                _error = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => _error.Length > 0;

    public void AddDrop() =>
        Drops.Add(new FusionBossDropViewModel(new FusionBossDrop(FusionBossDropTypes.Item, 0, 1, 1), _lookups, _ => WriteDrops()));

    public void RemoveDrop(FusionBossDropViewModel row)
    {
        if (Drops.Remove(row))
        {
            WriteDrops();
        }
    }

    public void AddBonus()
    {
        Bonuses.Add(new FusionBossBonusViewModel(new FusionBossFlyingBonus(1, 1), _ => WriteBonuses()));
        WriteBonuses();
    }

    public void RemoveBonus(FusionBossBonusViewModel row)
    {
        if (Bonuses.Remove(row))
        {
            WriteBonuses();
        }
    }

    public bool HasPendingEdits => Amounts.Any(field => field.HasPendingChanges) || Drops.Any(row => row.HasError || !row.IsComplete) ||
        Bonuses.Any(row => row.HasError) || HasError;

    public bool CommitPendingEdits()
    {
        var changed = false;
        foreach (var field in Amounts)
        {
            changed |= field.Commit();
        }
        WriteDrops();
        WriteBonuses();
        return changed;
    }

    /// <summary>Riallinea il blocco alla sessione (dopo annulla, ripeti o una modifica altrove).</summary>
    public void Refresh()
    {
        foreach (var field in Amounts)
        {
            field.Refresh();
        }
        if (!_writing)
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        // Le righe incomplete (appena aggiunte, senza oggetto scelto) non stanno ancora nel file: si conservano.
        var pending = Drops.Where(row => !row.IsComplete).ToArray();
        Drops.Clear();
        foreach (var drop in _readDrops())
        {
            Drops.Add(new FusionBossDropViewModel(drop, _lookups, _ => WriteDrops()));
        }
        foreach (var row in pending)
        {
            Drops.Add(row);
        }
        Bonuses.Clear();
        foreach (var bonus in _readBonuses())
        {
            Bonuses.Add(new FusionBossBonusViewModel(bonus, _ => WriteBonuses()));
        }
    }

    private void WriteDrops()
    {
        var complete = Drops.Where(row => row.IsComplete).ToArray();
        var drops = complete.Select(row => row.ToDrop()).ToArray();
        if (drops.Any(drop => drop is null))
        {
            return;
        }
        Write(() => _writeDrops(drops.OfType<FusionBossDrop>().ToArray()));
    }

    private void WriteBonuses()
    {
        var bonuses = Bonuses.Select(row => row.ToBonus()).ToArray();
        if (bonuses.Any(bonus => bonus is null))
        {
            return;
        }
        Write(() => _writeBonuses(bonuses.OfType<FusionBossFlyingBonus>().ToArray()));
    }

    private void Write(Func<string?> write)
    {
        _writing = true;
        try
        {
            Error = write() ?? string.Empty;
        }
        finally
        {
            _writing = false;
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
