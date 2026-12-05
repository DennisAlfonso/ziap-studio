using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Fusion.Skills;

namespace ZiapStudio.ViewModels;

public sealed class FusionSkillEditorGroupViewModel
{
    public FusionSkillEditorGroupViewModel(string title, IReadOnlyList<FusionSkillEditorFieldViewModel> fields)
    {
        Title = title;
        Fields = fields;
    }

    public string Title { get; }

    public IReadOnlyList<FusionSkillEditorFieldViewModel> Fields { get; }
}

/// <summary>
/// Un campo del form: mostra il valore corrente della sessione e, quando l'utente
/// lo cambia, chiede al documento di trasformarlo in una modifica di Skills.json.
/// </summary>
public sealed class FusionSkillEditorFieldViewModel : INotifyPropertyChanged
{
    private static readonly FusionSkillOption AbsentOption = new(string.Empty, "— assente");

    private readonly Func<FusionSkillEditorFieldViewModel, string, string?> _commit;
    private readonly IReadOnlyList<FusionSkillOption> _baseOptions;
    private IReadOnlyList<FusionSkillOption> _options;
    private string _raw = string.Empty;
    private string _text = string.Empty;
    private double _numberValue = double.NaN;
    private FusionSkillOption? _selectedOption;
    private bool _isOn;
    private string _error = string.Empty;
    private bool _refreshing;

    public FusionSkillEditorFieldViewModel(
        FusionSkillEditorFieldDefinition definition,
        IReadOnlyList<FusionSkillOption> options,
        string raw,
        Func<FusionSkillEditorFieldViewModel, string, string?> commit)
    {
        Definition = definition;
        _commit = commit;
        _baseOptions = options;
        _options = options;
        Refresh(raw);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public FusionSkillEditorFieldDefinition Definition { get; }

    public string Label => Definition.Label;

    public string SourceText => Definition.SourceText;

    public string HintText => Definition.Hint ?? string.Empty;

    public bool HasHint => !string.IsNullOrWhiteSpace(Definition.Hint);

    public bool IsText => Definition.Kind == FusionSkillEditorKind.Text;

    public bool IsMultiline => Definition.Kind == FusionSkillEditorKind.MultilineText;

    public bool IsNumber => Definition.Kind is FusionSkillEditorKind.Integer or FusionSkillEditorKind.Decimal;

    public bool IsChoice => Definition.Kind == FusionSkillEditorKind.Choice;

    public bool IsToggle => Definition.Kind == FusionSkillEditorKind.Toggle;

    // I notetag numerici vuoti rimuovono il tag; le proprietà RPG Maker no.
    public string NumberPlaceholder => Definition.IsNote ? "assente" : string.Empty;

    public double Minimum => Definition.Minimum ?? double.MinValue;

    public double Maximum => Definition.Maximum ?? double.MaxValue;

    public double SmallChange => Definition.Kind == FusionSkillEditorKind.Integer ? 1 : 0.1;

    public IReadOnlyList<FusionSkillOption> Options
    {
        get => _options;
        private set => SetProperty(ref _options, value);
    }

    public string Raw => _raw;

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value ?? string.Empty))
            {
                Commit(_text);
            }
        }
    }

    public double NumberValue
    {
        get => _numberValue;
        set
        {
            if (_numberValue.Equals(value) || (double.IsNaN(_numberValue) && double.IsNaN(value)))
            {
                return;
            }
            _numberValue = value;
            OnPropertyChanged();
            Commit(double.IsNaN(value) ? string.Empty : value.ToString("0.####", CultureInfo.InvariantCulture));
        }
    }

    public FusionSkillOption? SelectedOption
    {
        get => _selectedOption;
        set
        {
            if (value is not null && SetProperty(ref _selectedOption, value))
            {
                Commit(value.Value);
            }
        }
    }

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (SetProperty(ref _isOn, value))
            {
                Commit(value ? "true" : "false");
            }
        }
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => Error.Length > 0;

    public bool IsEmpty => _raw.Length == 0;

    /// <summary>Allinea il campo allo stato della sessione senza generare modifiche.</summary>
    public void Refresh(string raw)
    {
        _refreshing = true;
        try
        {
            _raw = raw;
            Text = raw;
            NumberValue = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                ? number
                : double.NaN;
            IsOn = raw.Equals("true", StringComparison.OrdinalIgnoreCase);
            if (IsChoice)
            {
                var options = _baseOptions;
                if (Definition.IsNote && options.All(option => option.Value.Length > 0))
                {
                    options = [AbsentOption, .. options];
                }
                if (options.All(option => !option.Value.Equals(raw, StringComparison.OrdinalIgnoreCase)))
                {
                    // Un valore fuori elenco resta visibile e selezionato invece di essere perso.
                    options = [.. options, new FusionSkillOption(raw, $"{raw} · fuori elenco")];
                }
                Options = options;
                _selectedOption = options.First(option => option.Value.Equals(raw, StringComparison.OrdinalIgnoreCase));
                OnPropertyChanged(nameof(SelectedOption));
            }
            Error = string.Empty;
            OnPropertyChanged(nameof(IsEmpty));
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Commit(string input)
    {
        if (_refreshing)
        {
            return;
        }
        var error = _commit(this, input);
        if (error is not null)
        {
            // Valore rifiutato: torna a quello della sessione e mostra il motivo.
            Refresh(_raw);
            Error = error;
        }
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
