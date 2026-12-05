using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace ZiapStudio.ViewModels;

public enum FusionBossFieldKind
{
    Text,
    MultilineText,
    Integer,
    Percent,
    Choice,
    ReadOnly,
}

public sealed record FusionBossChoice(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Un campo del form del boss. Tiene il testo che l'utente sta scrivendo, lo scrive nella sessione
/// quando è completo e sa dire se il valore è diverso da quello salvato su disco.
/// </summary>
public sealed class FusionBossFieldViewModel : INotifyPropertyChanged
{
    private readonly Func<string> _read;
    private readonly Func<string, string?> _write;
    private readonly Func<bool> _isModified;
    private readonly Action _reset;
    private readonly Func<string>? _note;
    private string _text = string.Empty;
    private string _committed = string.Empty;
    private string _error = string.Empty;
    private bool _isModifiedValue;
    private bool _refreshing;
    private FusionBossChoice? _selectedChoice;

    public FusionBossFieldViewModel(
        string label,
        FusionBossFieldKind kind,
        Func<string> read,
        Func<string, string?> write,
        Func<bool> isModified,
        Action reset,
        string? hint = null,
        string? unit = null,
        string? placeholder = null,
        Func<string>? note = null,
        string? technicalPath = null,
        IReadOnlyList<FusionBossChoice>? choices = null,
        string? code = null)
    {
        Label = label;
        Kind = kind;
        Hint = hint ?? string.Empty;
        Unit = unit ?? string.Empty;
        Placeholder = placeholder ?? string.Empty;
        _note = note;
        TechnicalPath = technicalPath ?? string.Empty;
        Code = code ?? string.Empty;
        Choices = choices ?? [];
        _read = read;
        _write = write;
        _isModified = isModified;
        _reset = reset;
        Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Label { get; }

    public FusionBossFieldKind Kind { get; }

    public string Hint { get; }

    public string Unit { get; }

    public string Placeholder { get; }

    /// <summary>La sigla tecnica (ATK, MHP…), per chi conosce RPG Maker.</summary>
    public string Code { get; }

    public bool HasCode => Code.Length > 0;

    /// <summary>Un'avvertenza sul valore, ad esempio «Il gioco non lo legge ancora».</summary>
    public string Note => _note?.Invoke() ?? string.Empty;

    /// <summary>Dove sta il dato nei file, mostrato come suggerimento a chi lavora sul JSON.</summary>
    public string TechnicalPath { get; }

    public IReadOnlyList<FusionBossChoice> Choices { get; }

    public bool HasHint => Hint.Length > 0;

    public bool HasUnit => Unit.Length > 0;

    public bool HasNote => Note.Length > 0;

    public bool IsText => Kind == FusionBossFieldKind.Text;

    public bool IsMultiline => Kind == FusionBossFieldKind.MultilineText;

    public bool IsNumber => Kind is FusionBossFieldKind.Integer or FusionBossFieldKind.Percent;

    public bool IsSingleLine => Kind is FusionBossFieldKind.Text or FusionBossFieldKind.Integer or FusionBossFieldKind.Percent;

    public bool IsTextEditor => IsSingleLine || IsMultiline;

    public double EditorMinHeight => IsMultiline ? 104 : 32;

    public bool IsChoice => Kind == FusionBossFieldKind.Choice;

    public bool IsReadOnlyValue => Kind == FusionBossFieldKind.ReadOnly;

    public string Text
    {
        get => _text;
        set
        {
            var next = value ?? string.Empty;
            if (_text == next)
            {
                return;
            }
            _text = next;
            OnPropertyChanged();
            if (!_refreshing)
            {
                if (_error.Length > 0)
                {
                    Error = string.Empty;
                }
                OnPropertyChanged(nameof(HasPendingChanges));
            }
        }
    }

    public FusionBossChoice? SelectedChoice
    {
        get => _selectedChoice;
        set
        {
            if (value is null || ReferenceEquals(_selectedChoice, value) || _refreshing)
            {
                return;
            }
            _selectedChoice = value;
            OnPropertyChanged();
            var error = _write(value.Value);
            Error = error ?? string.Empty;
            Refresh();
        }
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (_error == value)
            {
                return;
            }
            _error = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => _error.Length > 0;

    /// <summary>
    /// L'utente ha scritto qualcosa che non è ancora stato registrato nella sessione. Gli a capo
    /// non contano: una casella di testo restituisce <c>\r</c> dove il file ha <c>\n</c>, e questo
    /// non è una modifica.
    /// </summary>
    public bool HasPendingChanges =>
        !_refreshing &&
        Kind != FusionBossFieldKind.ReadOnly &&
        NormalizeNewlines(_text) != NormalizeNewlines(_committed);

    /// <summary>Il valore è diverso da quello salvato nel progetto.</summary>
    public bool IsModified => _isModifiedValue;

    /// <summary>Registra il testo scritto. Restituisce true se è cambiato qualcosa nella sessione.</summary>
    public bool Commit()
    {
        if (Kind is FusionBossFieldKind.ReadOnly or FusionBossFieldKind.Choice || !HasPendingChanges)
        {
            return false;
        }
        // Si scrive con lo stile di a capo che il file già usa, così una nota tutta in LF resta in LF.
        var newline = _committed.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var value = NormalizeNewlines(_text).Replace("\n", newline, StringComparison.Ordinal);
        var error = _write(value);
        if (error is not null)
        {
            Error = error;
            return false;
        }
        Error = string.Empty;
        _committed = value;
        Refresh();
        return true;
    }

    /// <summary>Porta tutti gli a capo (<c>\r\n</c>, <c>\r</c>, <c>\n</c>) alla forma <c>\n</c>.</summary>
    public static string NormalizeNewlines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>Riallinea il campo alla sessione senza generare modifiche. Non tocca ciò che si sta scrivendo.</summary>
    public void Refresh()
    {
        if (HasPendingChanges)
        {
            // L'utente sta scrivendo: ciò che ha digitato ha la precedenza sul valore della sessione.
            UpdateModified();
            return;
        }
        _refreshing = true;
        try
        {
            var current = _read();
            _committed = current;
            if (NormalizeNewlines(_text) != NormalizeNewlines(current))
            {
                Text = current;
            }
            if (IsChoice)
            {
                _selectedChoice = Choices.FirstOrDefault(choice =>
                    string.Equals(choice.Value, current, StringComparison.Ordinal)) ??
                    (current.Length > 0 ? new FusionBossChoice(current, $"{current} · fuori elenco") : null);
                OnPropertyChanged(nameof(SelectedChoice));
            }
        }
        finally
        {
            _refreshing = false;
        }
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(HasNote));
        UpdateModified();
    }

    /// <summary>Riporta il valore a quello salvato nel progetto.</summary>
    public void Reset()
    {
        _reset();
        // Anche ciò che era stato scritto e non ancora registrato va scartato.
        _refreshing = true;
        try
        {
            Text = _committed;
        }
        finally
        {
            _refreshing = false;
        }
        Error = string.Empty;
        Refresh();
    }

    private void UpdateModified()
    {
        var modified = _isModified();
        if (_isModifiedValue == modified)
        {
            return;
        }
        _isModifiedValue = modified;
        OnPropertyChanged(nameof(IsModified));
    }

    /// <summary>Numero scritto dall'utente: accetta virgola o punto decimale e spazi tra le migliaia.</summary>
    public static bool TryParseNumber(string text, out double value)
    {
        var cleaned = (text ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
            double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
