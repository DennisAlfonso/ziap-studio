using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Tessera quadrata con un'icona. Il tono (neutro, pericolo, successo, attenzione) è uno
/// stato visivo: i colori arrivano dai pennelli di tema e si adattano a chiaro/scuro.
/// </summary>
public sealed partial class GlyphTile : UserControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph),
        typeof(string),
        typeof(GlyphTile),
        new PropertyMetadata(string.Empty, OnGlyphChanged));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone),
        typeof(FusionBossTone),
        typeof(GlyphTile),
        new PropertyMetadata(FusionBossTone.Neutral, OnToneChanged));

    public static readonly DependencyProperty TileSizeProperty = DependencyProperty.Register(
        nameof(TileSize),
        typeof(double),
        typeof(GlyphTile),
        new PropertyMetadata(36d, OnTileSizeChanged));

    public GlyphTile()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
        Refresh();
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public FusionBossTone Tone
    {
        get => (FusionBossTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public double TileSize
    {
        get => (double)GetValue(TileSizeProperty);
        set => SetValue(TileSizeProperty, value);
    }

    private static void OnGlyphChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((GlyphTile)sender).Refresh();

    private static void OnToneChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((GlyphTile)sender).Refresh();

    private static void OnTileSizeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((GlyphTile)sender).Refresh();

    private void Refresh()
    {
        TileIcon.Glyph = Glyph ?? string.Empty;
        Width = TileSize;
        Height = TileSize;
        TileIcon.FontSize = Math.Max(12, Math.Round(TileSize * 0.45));
        VisualStateManager.GoToState(this, Tone.ToString(), useTransitions: false);
    }
}
