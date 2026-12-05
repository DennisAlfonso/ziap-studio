using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Funzioni statiche per i binding <c>x:Bind</c> del workspace Boss Battle: combinano più
/// condizioni in una <see cref="Visibility"/> senza aggiungere proprietà al ViewModel.
/// </summary>
public static class FusionBossUi
{
    public static Visibility ShowIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ShowIfNot(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility ShowIfBoth(bool first, bool second) =>
        first && second ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visibile quando il primo è vero e il secondo è falso.</summary>
    public static Visibility ShowIfFirstOnly(bool first, bool second) =>
        first && !second ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ShowIfEither(bool first, bool second) =>
        first || second ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ShowIfNotNull(object? value) =>
        value is null ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility ShowIfNull(object? value) =>
        value is null ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ShowIfText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility ShowIfPositive(int value) =>
        value > 0 ? Visibility.Visible : Visibility.Collapsed;

    public static bool Not(bool value) => !value;

    // ---- Colori delle barre di vita ------------------------------------------------------------

    private static readonly Windows.UI.Color FallbackColor = Windows.UI.Color.FromArgb(255, 128, 128, 128);

    /// <summary>Il colore di un «#rrggbb»; grigio se il testo non è un colore valido.</summary>
    public static Windows.UI.Color ParseColor(string? hex) =>
        Core.Fusion.Bosses.FusionBossColor.TryParse(hex, out var red, out var green, out var blue)
            ? Windows.UI.Color.FromArgb(255, red, green, blue)
            : FallbackColor;

    public static string ToHex(Windows.UI.Color color) =>
        Core.Fusion.Bosses.FusionBossColor.ToHex(color.R, color.G, color.B);

    public static Microsoft.UI.Xaml.Media.Brush Brush(string? hex) =>
        new Microsoft.UI.Xaml.Media.SolidColorBrush(ParseColor(hex));

    /// <summary>Il gradiente orizzontale di una barra: dal primo al secondo colore.</summary>
    public static Microsoft.UI.Xaml.Media.Brush Gradient(string? first, string? second) =>
        new Microsoft.UI.Xaml.Media.LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 0),
            GradientStops =
            {
                new Microsoft.UI.Xaml.Media.GradientStop { Color = ParseColor(first), Offset = 0 },
                new Microsoft.UI.Xaml.Media.GradientStop { Color = ParseColor(second), Offset = 1 },
            },
        };
}

/// <summary>
/// Raccoglie le digitazioni nei campi di testo e le registra nella sessione di modifica
/// dopo una breve pausa, o subito quando il campo perde il focus. In questo modo il
/// pulsante Salva si attiva mentre si scrive e nessun testo va perso con Ctrl+S.
/// </summary>
internal sealed class FusionBossEditCommitter
{
    private readonly Func<FusionBossDocumentViewModel?> _viewModel;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _timer;

    public FusionBossEditCommitter(Func<FusionBossDocumentViewModel?> viewModel)
    {
        _viewModel = viewModel;
        _timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(450);
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => _viewModel()?.CommitPendingEdits();
    }

    /// <summary>Da collegare a <see cref="TextBox.TextChanged"/>.</summary>
    public void Touch()
    {
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>Da collegare a <see cref="UIElement.LostFocus"/> e alla chiusura della vista.</summary>
    public void Flush()
    {
        _timer.Stop();
        _viewModel()?.CommitPendingEdits();
    }
}
