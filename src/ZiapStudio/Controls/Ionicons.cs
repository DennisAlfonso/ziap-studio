using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Storage.Streams;

namespace ZiapStudio.Controls;

/// <summary>Local SVG icons tinted with the inherited WinUI foreground, including theme changes.</summary>
public sealed class Ionicons : DependencyObject
{
    public static readonly DependencyProperty NameProperty = DependencyProperty.RegisterAttached(
        "Name", typeof(string), typeof(Ionicons), new PropertyMetadata(null, NameChanged));
    public static string? GetName(DependencyObject target) => (string?)target.GetValue(NameProperty);
    public static void SetName(DependencyObject target, string value) => target.SetValue(NameProperty, value);
    private static readonly ConditionalWeakTable<ImageIcon, IconState> States = new();
    private static readonly Dictionary<string, Task<string>> Sources = new(StringComparer.Ordinal);
    private sealed class IconState { public int Revision; public SolidColorBrush? Brush; public long BrushToken; }
    private static void NameChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not ImageIcon icon) return;
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        if (!States.TryGetValue(icon, out _))
        {
            States.Add(icon, new());
            icon.RegisterPropertyChangedCallback(IconElement.ForegroundProperty, (_, _) => Render(icon));
            icon.ActualThemeChanged += (_, _) => Render(icon);
            icon.Loaded += (_, _) => Render(icon);
            icon.Unloaded += (_, _) => {
                if (!States.TryGetValue(icon, out var state)) return;
                state.Revision++;
                state.Brush?.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, state.BrushToken);
                state.Brush = null;
            };
        }
        Render(icon);
    }
    private static async void Render(ImageIcon icon)
    {
        if (!icon.IsLoaded) return;
        var state = States.GetValue(icon, _ => new IconState()); var revision = ++state.Revision;
        var name = GetName(icon);
        if (string.IsNullOrEmpty(name) || !Regex.IsMatch(name, "^[a-z0-9-]+$")) { icon.Source = null; return; }
        try
        {
            if (!ReferenceEquals(state.Brush, icon.Foreground))
            {
                state.Brush?.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, state.BrushToken);
                state.Brush = icon.Foreground as SolidColorBrush;
                if (state.Brush is not null) state.BrushToken = state.Brush.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => Render(icon));
            }
            var color = state.Brush?.Color ?? (icon.ActualTheme == ElementTheme.Light ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White);
            var tint = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            Task<string> source;
            lock (Sources)
            {
                if (!Sources.TryGetValue(name, out source!)) Sources[name] = source = File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"Assets","Icons","Ionicons",name+".svg"));
            }
            var svg = await source;
            svg = Regex.Replace(svg, "#(?:000000|000)\\b|currentColor|(?<=[:=\"'])black\\b", tint, RegexOptions.IgnoreCase);
            var alpha = (color.A / 255d).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            var document = XDocument.Parse(svg); var svgRoot = document.Root!;
            if (svgRoot.Attribute("fill") is null) svgRoot.SetAttributeValue("fill",tint);
            svgRoot.SetAttributeValue("opacity",alpha); svg = document.ToString(SaveOptions.DisableFormatting);
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0))) { writer.WriteBytes(Encoding.UTF8.GetBytes(svg)); await writer.StoreAsync(); }
            stream.Seek(0);
            var image = new SvgImageSource();
            var result = await image.SetSourceAsync(stream);
            if (revision == state.Revision && result == SvgImageSourceLoadStatus.Success) icon.Source = image;
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Ionicon {name}: {e.Message}"); }
    }
}
