using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ZiapStudio.Views;

/// <summary>
/// Colonna di contenuto centrata con larghezza massima. In WinUI un elemento
/// <c>HorizontalAlignment="Stretch"</c> con <c>MaxWidth</c> viene centrato in base alla
/// larghezza <em>desiderata</em> e non a quella finale: se il contenuto è più stretto del
/// massimo finisce spostato e tagliato a destra. Questo pannello misura il figlio con la
/// larghezza reale, occupa sempre tutto lo spazio e centra il figlio al suo interno.
/// </summary>
public sealed class CenteredColumn : Panel
{
    public static readonly DependencyProperty MaxContentWidthProperty = DependencyProperty.Register(
        nameof(MaxContentWidth),
        typeof(double),
        typeof(CenteredColumn),
        new PropertyMetadata(1480d, OnMaxContentWidthChanged));

    public double MaxContentWidth
    {
        get => (double)GetValue(MaxContentWidthProperty);
        set => SetValue(MaxContentWidthProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var available = double.IsInfinity(availableSize.Width) ? MaxContentWidth : availableSize.Width;
        var contentWidth = Math.Min(available, MaxContentWidth);
        var height = 0d;
        foreach (var child in Children)
        {
            child.Measure(new Size(contentWidth, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(available, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var contentWidth = Math.Min(finalSize.Width, MaxContentWidth);
        var left = Math.Max(0, (finalSize.Width - contentWidth) / 2);
        foreach (var child in Children)
        {
            child.Arrange(new Rect(
                left,
                0,
                contentWidth,
                Math.Max(finalSize.Height, child.DesiredSize.Height)));
        }
        return finalSize;
    }

    private static void OnMaxContentWidthChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((CenteredColumn)sender).InvalidateMeasure();
}
