using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Fusion.Bosses;

namespace ZiapStudio.ViewModels;

/// <summary>Un nemico dello scontro nell'elenco da cui si sceglie cosa modificare.</summary>
public sealed class FusionBossEntityViewModel : INotifyPropertyChanged
{
    private readonly Func<string?> _readName;

    public FusionBossEntityViewModel(FusionBossEncounterEntityLink link, Func<string?> readName)
    {
        EntityId = link.EntityId;
        Role = link.Role;
        Origin = link.Origin;
        _readName = readName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string EntityId { get; }

    public FusionBossEntityRole Role { get; }

    public string Origin { get; }

    public bool IsBoss => Role == FusionBossEntityRole.Boss;

    public string Name => _readName() is { Length: > 0 } name ? name : FusionBossLanguage.Humanize(EntityId);

    public string RoleLabel => Role switch
    {
        FusionBossEntityRole.Boss => "Boss",
        FusionBossEntityRole.Shield => "Scudo",
        _ => "Nemico evocato",
    };

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
}

/// <summary>Una riga di sola lettura: un dato tecnico che si vede ma non si cambia da qui.</summary>
public sealed record FusionBossInfoLine(string Label, string Value, string Note = "")
{
    public bool HasNote => Note.Length > 0;
}

/// <summary>Una barra di vita (o lo scudo): i due colori del gradiente.</summary>
public sealed class FusionBossBarViewModel : INotifyPropertyChanged
{
    private readonly Func<(string First, string Second)> _read;
    private readonly Func<string, string, string?> _write;
    private readonly Func<IReadOnlyList<FusionBossBarPreset>> _presets;
    private static readonly FusionBossBarPreset Manual = new("", "Personalizzata", "", "", "Colori impostati manualmente.");
    private IReadOnlyList<FusionBossBarPreset> _presetChoices = [];
    private FusionBossBarPreset? _selectedPreset;
    private bool _committing;
    private bool _manual;
    private bool _refreshing;
    private string _color1 = string.Empty;
    private string _color2 = string.Empty;
    private string _color1Text = string.Empty;
    private string _color2Text = string.Empty;
    private string _error = string.Empty;

    public FusionBossBarViewModel(
        string title,
        string subtitle,
        Func<(string First, string Second)> read,
        Func<string, string, string?> write,
        Func<IReadOnlyList<FusionBossBarPreset>> presets)
    {
        Title = title;
        Subtitle = subtitle;
        _read = read;
        _write = write;
        _presets = presets;
        RefreshPresets();
        Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; }

    public string Subtitle { get; }

    public IReadOnlyList<FusionBossBarPreset> PresetChoices => _presetChoices;

    public FusionBossBarPreset? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (_refreshing || value is null || ReferenceEquals(value, _selectedPreset)) return;
            _manual = value.Id.Length == 0;
            if (!_manual && !Apply(value.Color1, value.Color2)) return;
            _selectedPreset = value;
            NotifyPreset();
        }
    }

    public string PresetNote => _selectedPreset?.Note ?? string.Empty;

    public void RefreshPresets()
    {
        _presetChoices = new[] { Manual }.Concat(_presets()).ToArray();
        OnPropertyChanged(nameof(PresetChoices));
        Refresh();
    }

    /// <summary>Primo colore del gradiente (a sinistra), «#rrggbb».</summary>
    public string Color1 => _color1;

    /// <summary>Secondo colore del gradiente (a destra), «#rrggbb».</summary>
    public string Color2 => _color2;

    public string Color1Text
    {
        get => _color1Text;
        set
        {
            if (_color1Text != value)
            {
                _color1Text = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

    public string Color2Text
    {
        get => _color2Text;
        set
        {
            if (_color2Text != value)
            {
                _color2Text = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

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

    /// <summary>Registra il colore scelto. Restituisce true se è stato accettato.</summary>
    public bool SetColor(bool second, string hex)
    {
        _manual = true;
        return Apply(second ? _color1 : hex, second ? hex : _color2);
    }

    /// <summary>Registra i colori scritti a mano nelle due caselle, se sono cambiati.</summary>
    public bool HasPendingChanges => !string.Equals(_color1Text.Trim(), _color1, StringComparison.OrdinalIgnoreCase) ||
        !string.Equals(_color2Text.Trim(), _color2, StringComparison.OrdinalIgnoreCase);

    public bool CommitTexts()
    {
        if (string.Equals(_color1Text.Trim(), _color1, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_color2Text.Trim(), _color2, StringComparison.OrdinalIgnoreCase)) return false;
        _manual = true;
        return Apply(_color1Text, _color2Text);
    }

    private bool Apply(string first, string second)
    {
        _committing = true;
        try
        {
            Error = _write(first, second) ?? string.Empty;
            Refresh();
            return !HasError;
        }
        finally { _committing = false; }
    }

    public void Refresh()
    {
        var pending = _color1Text != _color1 || _color2Text != _color2;
        var (first, second) = _read();
        if (_color1 != first)
        {
            _color1 = first;
            OnPropertyChanged(nameof(Color1));
        }
        if (_color2 != second)
        {
            _color2 = second;
            OnPropertyChanged(nameof(Color2));
        }
        if (_error.Length == 0 && (!pending || _committing))
        {
            Color1Text = first;
            Color2Text = second;
        }
        _refreshing = true;
        _selectedPreset = !_manual
            ? _presetChoices.FirstOrDefault(preset => preset.Color1 == first && preset.Color2 == second) ?? Manual
            : Manual;
        try { NotifyPreset(); }
        finally { _refreshing = false; }
    }

    private void NotifyPreset()
    {
        OnPropertyChanged(nameof(SelectedPreset));
        OnPropertyChanged(nameof(PresetNote));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>Una riga dell'elenco «cosa lascia il nemico».</summary>
public sealed class FusionBossDropViewModel : INotifyPropertyChanged
{
    private static readonly IReadOnlyList<FusionBossChoice> TypeChoices =
    [
        new(FusionBossDropTypes.Item, "Oggetto"),
        new(FusionBossDropTypes.Weapon, "Arma"),
        new(FusionBossDropTypes.Armor, "Armatura"),
    ];

    private readonly FusionBossLookups _lookups;
    private readonly Action<FusionBossDropViewModel> _changed;
    private FusionBossChoice _selectedType;
    private IReadOnlyList<FusionBossChoice> _items = [];
    private FusionBossChoice? _selectedItem;
    private string _quantityText;
    private string _chanceText;
    private string _error = string.Empty;
    private bool _loading = true;

    public FusionBossDropViewModel(
        FusionBossDrop drop,
        FusionBossLookups lookups,
        Action<FusionBossDropViewModel> changed)
    {
        _lookups = lookups;
        _changed = changed;
        _selectedType = TypeChoices.FirstOrDefault(choice =>
            choice.Value.Equals(drop.Type, StringComparison.OrdinalIgnoreCase)) ?? TypeChoices[0];
        _items = BuildItems(_selectedType.Value, drop.DataId);
        _selectedItem = _items.FirstOrDefault(choice => choice.Value == drop.DataId.ToString(CultureInfo.InvariantCulture));
        _quantityText = drop.Quantity.ToString(CultureInfo.CurrentCulture);
        _chanceText = FormatPercent(drop.Chance);
        _loading = false;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<FusionBossChoice> Types => TypeChoices;

    public FusionBossChoice SelectedType
    {
        get => _selectedType;
        set
        {
            if (value is null || ReferenceEquals(_selectedType, value))
            {
                return;
            }
            _selectedType = value;
            OnPropertyChanged();
            // Cambiando tipo l'elenco di cosa scegliere cambia: la scelta va rifatta.
            _items = BuildItems(value.Value, 0);
            _selectedItem = null;
            OnPropertyChanged(nameof(Items));
            OnPropertyChanged(nameof(SelectedItem));
            Changed();
        }
    }

    public IReadOnlyList<FusionBossChoice> Items => _items;

    public FusionBossChoice? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (value is null || ReferenceEquals(_selectedItem, value))
            {
                return;
            }
            _selectedItem = value;
            OnPropertyChanged();
            Changed();
        }
    }

    public string QuantityText
    {
        get => _quantityText;
        set
        {
            if (_quantityText != value)
            {
                _quantityText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

    public string ChanceText
    {
        get => _chanceText;
        set
        {
            if (_chanceText != value)
            {
                _chanceText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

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

    /// <summary>Ha scelto cosa viene lasciato: senza, la riga non può ancora essere salvata.</summary>
    public bool IsComplete => _selectedItem is not null;

    /// <summary>
    /// La riga come ricompensa, oppure null se è incompleta o ha valori non validi (in quel caso
    /// <see cref="Error"/> dice cosa correggere).
    /// </summary>
    public FusionBossDrop? ToDrop()
    {
        if (_selectedItem is null || !int.TryParse(_selectedItem.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dataId))
        {
            Error = "Scegli cosa viene lasciato.";
            return null;
        }
        if (!FusionBossFieldViewModel.TryParseNumber(_quantityText, out var quantity) ||
            quantity < 1 || quantity > 999 || Math.Abs(quantity - Math.Round(quantity)) > 1e-9)
        {
            Error = "La quantità è un numero intero da 1 a 999.";
            return null;
        }
        if (!FusionBossFieldViewModel.TryParseNumber(_chanceText.TrimEnd('%', ' '), out var percent) ||
            percent < 0 || percent > 100)
        {
            Error = "La probabilità è una percentuale da 0 a 100.";
            return null;
        }
        Error = string.Empty;
        return new FusionBossDrop(_selectedType.Value, dataId, (int)Math.Round(quantity), Math.Round(percent / 100, 4));
    }

    /// <summary>Segnala al form che una casella di testo è stata completata.</summary>
    public void CommitTexts() => Changed();

    private void Changed()
    {
        if (!_loading)
        {
            _changed(this);
        }
    }

    private IReadOnlyList<FusionBossChoice> BuildItems(string type, int selectedId)
    {
        var names = _lookups.For(type);
        var choices = names
            .OrderBy(pair => pair.Key)
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .Select(pair => new FusionBossChoice(
                pair.Key.ToString(CultureInfo.InvariantCulture),
                $"{pair.Value} (#{pair.Key})"))
            .ToList();
        if (selectedId > 0 && !names.ContainsKey(selectedId))
        {
            // Un ID non presente nel database resta visibile invece di sparire.
            choices.Insert(0, new FusionBossChoice(
                selectedId.ToString(CultureInfo.InvariantCulture),
                $"#{selectedId} · non trovato nel database"));
        }
        return choices;
    }

    private static string FormatPercent(double chance) =>
        Math.Round(chance * 100, 2).ToString("0.##", CultureInfo.CurrentCulture);

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>Una riga dell'elenco delle sfere bonus.</summary>
public sealed class FusionBossBonusViewModel : INotifyPropertyChanged
{
    private readonly Action<FusionBossBonusViewModel> _changed;
    private string _idText;
    private string _chanceText;
    private string _error = string.Empty;

    public FusionBossBonusViewModel(FusionBossFlyingBonus bonus, Action<FusionBossBonusViewModel> changed)
    {
        _changed = changed;
        _idText = bonus.Id > 0 ? bonus.Id.ToString(CultureInfo.CurrentCulture) : string.Empty;
        _chanceText = Math.Round(bonus.Chance * 100, 2).ToString("0.##", CultureInfo.CurrentCulture);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string IdText
    {
        get => _idText;
        set
        {
            if (_idText != value)
            {
                _idText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

    public string ChanceText
    {
        get => _chanceText;
        set
        {
            if (_chanceText != value)
            {
                _chanceText = value ?? string.Empty;
                OnPropertyChanged();
            }
        }
    }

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

    public FusionBossFlyingBonus? ToBonus()
    {
        if (!FusionBossFieldViewModel.TryParseNumber(_idText, out var id) || id < 1 ||
            Math.Abs(id - Math.Round(id)) > 1e-9)
        {
            Error = "L'ID della sfera è un numero intero maggiore di zero.";
            return null;
        }
        if (!FusionBossFieldViewModel.TryParseNumber(_chanceText.TrimEnd('%', ' '), out var percent) ||
            percent < 0 || percent > 100)
        {
            Error = "La probabilità è una percentuale da 0 a 100.";
            return null;
        }
        Error = string.Empty;
        return new FusionBossFlyingBonus((int)Math.Round(id), Math.Round(percent / 100, 4));
    }

    public void CommitTexts() => _changed(this);

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>Un tag d'identità del nemico (boss, no_drop_orb, …), con il suo pulsante «togli».</summary>
public sealed class FusionBossTagViewModel
{
    public FusionBossTagViewModel(string tag) => Tag = tag;

    public string Tag { get; }
}
