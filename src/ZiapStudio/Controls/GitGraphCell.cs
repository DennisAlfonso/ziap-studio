using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Controls;

/// <summary>Disegna la porzione di grafo dei commit di una riga.</summary>
public sealed class GitGraphCell : Canvas
{
    public const double RowHeight = 26;
    private const double LaneWidth = 14;

    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(GitGraphRow), typeof(GitGraphCell),
        new PropertyMetadata(null, (sender, _) => ((GitGraphCell)sender).Draw()));

    private static readonly Windows.UI.Color[] Palette =
    [
        Windows.UI.Color.FromArgb(255, 63, 143, 247),
        Windows.UI.Color.FromArgb(255, 222, 150, 20),
        Windows.UI.Color.FromArgb(255, 214, 72, 150),
        Windows.UI.Color.FromArgb(255, 48, 170, 110),
        Windows.UI.Color.FromArgb(255, 150, 110, 230),
    ];

    public GitGraphCell() => Height = RowHeight;

    public GitGraphRow? Row
    {
        get => (GitGraphRow?)GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    private void Draw()
    {
        Children.Clear();
        if (Row is not { } row) return;
        Width = row.LaneCount * LaneWidth + 4;
        const double middle = RowHeight / 2;

        foreach (var segment in row.Segments)
        {
            var from = X(segment.From);
            var to = X(segment.To);
            var top = segment.Half == GitGraphHalf.Bottom ? middle : 0;
            var bottom = segment.Half == GitGraphHalf.Top ? middle : RowHeight;
            var bend = (top + bottom) / 2;
            var figure = new PathFigure { StartPoint = new Point(from, top) };
            figure.Segments.Add(new BezierSegment
            {
                Point1 = new Point(from, bend),
                Point2 = new Point(to, bend),
                Point3 = new Point(to, bottom),
            });
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            // La colonna che non è quella del commit corrente dà il colore alla linea.
            var lane = segment.From == row.Lane ? segment.To : segment.From;
            Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = geometry, Stroke = Brush(lane), StrokeThickness = 2 });
        }

        var size = row.Commit.IsHead ? 12d : 9d;
        var dot = new Ellipse
        {
            Width = size,
            Height = size,
            Stroke = Brush(row.Lane),
            StrokeThickness = 2,
            Fill = row.Commit.IsHead || row.Commit.IsIncoming ? null : Brush(row.Lane),
        };
        SetLeft(dot, X(row.Lane) - size / 2);
        SetTop(dot, middle - size / 2);
        Children.Add(dot);
    }

    private static double X(int lane) => lane * LaneWidth + 8;

    private static SolidColorBrush Brush(int lane) => new(Palette[lane % Palette.Length]);
}
