using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Disegna le fasi di uno scontro come riquadri collegati da frecce. Ogni riquadro è un
/// pulsante: si sceglie con mouse o tastiera e il dettaglio compare nella pagina.
/// </summary>
public sealed partial class FusionEncounterGraphView : UserControl
{
    private const double NodeWidth = 236;
    private const double NodeHeight = 84;
    private const double HorizontalGap = 84;
    private const double VerticalGap = 26;
    private const double CanvasMargin = 24;
    private const double PortSpacing = 9;
    private const int MaximumContextEdges = 7;
    private FusionBossDocumentViewModel? _viewModel;

    public FusionEncounterGraphView()
    {
        InitializeComponent();
        DataContextChanged += Graph_DataContextChanged;
        Loaded += Graph_Loaded;
        Unloaded += Graph_Unloaded;
        ActualThemeChanged += (_, _) => RenderGraph();
    }

    private void Graph_Loaded(object sender, RoutedEventArgs e)
    {
        AttachViewModel(DataContext as FusionBossDocumentViewModel);
        RenderGraph();
    }

    private void Graph_Unloaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
        }
        _viewModel = null;
    }

    private void Graph_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        AttachViewModel(args.NewValue as FusionBossDocumentViewModel);
        RenderGraph();
    }

    private void AttachViewModel(FusionBossDocumentViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel))
        {
            return;
        }
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
        }
        _viewModel = viewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(FusionBossDocumentViewModel.SelectedEncounter) or
            nameof(FusionBossDocumentViewModel.SelectedPhase))
        {
            RenderGraph();
        }
    }

    private void RenderGraph()
    {
        GraphCanvas.Children.Clear();
        var encounter = _viewModel?.SelectedEncounter;
        if (encounter is null || encounter.Phases.Count == 0)
        {
            GraphCanvas.Width = double.NaN;
            GraphCanvas.Children.Add(new TextBlock
            {
                Text = "Questo scontro non ha ancora nessuna fase.",
                Margin = new Thickness(20),
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", Colors.Gray),
            });
            return;
        }

        var levels = CalculateLevels(encounter);
        var positions = CalculatePositions(encounter, levels);
        GraphCanvas.Width = positions.Values.Max(position => position.X) + NodeWidth + CanvasMargin;
        GraphCanvas.Height = Math.Max(
            200,
            positions.Values.Max(position => position.Y) + NodeHeight + CanvasMargin + 20);

        DrawTransitions(encounter, positions);
        foreach (var phase in encounter.Phases)
        {
            DrawPhaseNode(phase, positions[phase.Id]);
        }
    }

    /// <summary>
    /// Le fasi di gioco si dispongono per distanza dall'inizio; vittoria, sconfitta e fine
    /// vanno tutte nell'ultima colonna, così lo scontro si legge da sinistra a destra.
    /// </summary>
    private static IReadOnlyDictionary<string, int> CalculateLevels(
        FusionBossEncounterViewModel encounter)
    {
        var phases = encounter.Phases.ToDictionary(phase => phase.Id, StringComparer.OrdinalIgnoreCase);
        var levels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var initial = encounter.Phases.FirstOrDefault(phase => phase.IsInitial && !phase.IsTerminal) ??
            encounter.Phases.FirstOrDefault(phase => !phase.IsTerminal);
        if (initial is not null)
        {
            var queue = new Queue<FusionBossPhaseViewModel>();
            levels[initial.Id] = 0;
            queue.Enqueue(initial);
            while (queue.Count > 0)
            {
                var phase = queue.Dequeue();
                var nextLevel = levels[phase.Id] + 1;
                foreach (var transition in phase.Phase.Transitions)
                {
                    if (!phases.TryGetValue(transition.TargetPhaseId, out var target) ||
                        target.IsTerminal ||
                        levels.ContainsKey(target.Id))
                    {
                        continue;
                    }
                    levels[target.Id] = nextLevel;
                    queue.Enqueue(target);
                }
            }
        }

        // Fasi di gioco non raggiungibili dall'inizio: in coda, una colonna ciascuna.
        var fallbackLevel = levels.Count == 0 ? 0 : levels.Values.Max() + 1;
        foreach (var phase in encounter.Phases.Where(phase =>
            !phase.IsTerminal && !levels.ContainsKey(phase.Id)))
        {
            levels[phase.Id] = fallbackLevel++;
        }

        var terminalLevel = levels.Count == 0 ? 0 : levels.Values.Max() + 1;
        foreach (var phase in encounter.Phases.Where(phase => phase.IsTerminal))
        {
            levels[phase.Id] = terminalLevel;
        }
        return levels;
    }

    private static IReadOnlyDictionary<string, Point> CalculatePositions(
        FusionBossEncounterViewModel encounter,
        IReadOnlyDictionary<string, int> levels)
    {
        var result = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in encounter.Phases
            .GroupBy(phase => levels[phase.Id])
            .OrderBy(group => group.Key))
        {
            // In ogni colonna le fasi di gioco vengono prima, poi vittoria, sconfitta e fine.
            var row = 0;
            foreach (var phase in group.OrderBy(phase => (int)phase.Kind))
            {
                result[phase.Id] = new Point(
                    CanvasMargin + group.Key * (NodeWidth + HorizontalGap),
                    CanvasMargin + row++ * (NodeHeight + VerticalGap));
            }
        }
        return result;
    }

    private void DrawTransitions(
        FusionBossEncounterViewModel encounter,
        IReadOnlyDictionary<string, Point> positions)
    {
        var selectedPhaseId = _viewModel?.SelectedPhase?.Id;
        var incomingIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Le frecce verso vittoria e sconfitta si disegnano solo per la fase scelta: da ogni
        // fase ne parte una, e tutte insieme coprirebbero il racconto. Le altre fasi
        // mostrano un piccolo badge sul riquadro.
        bool Touches(FusionBossPhaseViewModel phase, FusionBossTransitionViewModel transition) =>
            phase.Id.Equals(selectedPhaseId, StringComparison.OrdinalIgnoreCase) ||
            transition.TargetId.Equals(selectedPhaseId, StringComparison.OrdinalIgnoreCase);

        // Nei grafi piccoli le frecce delle altre fasi restano come sfondo tenue; in quelli
        // fitti si disegnano solo quelle della fase scelta, altrimenti si legge solo il groviglio.
        var contextEdgeCount = encounter.Phases
            .SelectMany(phase => phase.TransitionItems
                .Where(transition => transition.Target is not { IsTerminal: true } &&
                    positions.ContainsKey(transition.TargetId)))
            .Count();
        var showContextEdges = contextEdgeCount <= MaximumContextEdges;

        bool IsDrawn(FusionBossPhaseViewModel phase, FusionBossTransitionViewModel transition) =>
            positions.ContainsKey(transition.TargetId) &&
            (Touches(phase, transition) ||
                (showContextEdges && transition.Target is not { IsTerminal: true }));

        var incomingTotal = encounter.Phases
            .SelectMany(phase => phase.TransitionItems.Where(transition => IsDrawn(phase, transition)))
            .GroupBy(transition => transition.TargetId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (var phase in encounter.Phases)
        {
            var source = positions[phase.Id];
            var outgoing = phase.TransitionItems
                .Where(transition => IsDrawn(phase, transition))
                .ToList();
            for (var index = 0; index < outgoing.Count; index++)
            {
                var transition = outgoing[index];
                var target = positions[transition.TargetId];
                incomingIndex.TryGetValue(transition.TargetId, out var arrivalIndex);
                incomingIndex[transition.TargetId] = arrivalIndex + 1;

                var departureOffset = (index - (outgoing.Count - 1) / 2d) * PortSpacing;
                var arrivalOffset = (arrivalIndex - (incomingTotal[transition.TargetId] - 1) / 2d) * PortSpacing;
                var start = new Point(source.X + NodeWidth, source.Y + NodeHeight / 2 + departureOffset);
                var end = new Point(target.X, target.Y + NodeHeight / 2 + arrivalOffset);
                var isFocused = phase.Id.Equals(selectedPhaseId, StringComparison.OrdinalIgnoreCase) ||
                    transition.TargetId.Equals(selectedPhaseId, StringComparison.OrdinalIgnoreCase);
                var stroke = isFocused
                    ? ResolveBrush("AccentFillColorDefaultBrush", Colors.DeepSkyBlue)
                    : ResolveBrush("TextFillColorSecondaryBrush", Colors.Gray);
                var opacity = isFocused ? 1.0 : 0.34;
                var tooltip = $"{phase.DisplayName} → {transition.TargetName}\n{transition.ConditionText}";

                var line = new Polyline
                {
                    Stroke = stroke,
                    StrokeThickness = isFocused ? 2.25 : 1.5,
                    StrokeLineJoin = PenLineJoin.Round,
                    Opacity = opacity,
                    Points = BuildTransitionPoints(start, end, index),
                };
                ToolTipService.SetToolTip(line, tooltip);
                GraphCanvas.Children.Add(line);

                var arrow = new Polygon
                {
                    Fill = stroke,
                    Opacity = opacity,
                    Points = new PointCollection
                    {
                        new(end.X, end.Y),
                        new(end.X - 9, end.Y - 5.5),
                        new(end.X - 9, end.Y + 5.5),
                    },
                };
                ToolTipService.SetToolTip(arrow, tooltip);
                GraphCanvas.Children.Add(arrow);
            }
        }
    }

    private static PointCollection BuildTransitionPoints(Point start, Point end, int edgeIndex)
    {
        if (end.X > start.X)
        {
            // Le tratte verticali di archi diversi non cadono sulla stessa ascissa.
            var middleX = start.X + (end.X - start.X) * (0.4 + 0.07 * (edgeIndex % 4));
            return [start, new Point(middleX, start.Y), new Point(middleX, end.Y), end];
        }

        var detourY = Math.Max(start.Y, end.Y) + NodeHeight / 2 + 22 + edgeIndex * 8;
        return
        [
            start,
            new Point(start.X + 22, start.Y),
            new Point(start.X + 22, detourY),
            new Point(end.X - 22, detourY),
            new Point(end.X - 22, end.Y),
            end,
        ];
    }

    private void DrawPhaseNode(FusionBossPhaseViewModel phase, Point position)
    {
        var isSelected = ReferenceEquals(_viewModel?.SelectedPhase, phase);
        var button = new Button
        {
            Width = NodeWidth,
            Height = NodeHeight,
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(isSelected ? 2 : 1),
            // La selezione la dice il bordo in accento; lo sfondo resta neutro così il testo
            // ha sempre il contrasto giusto, in tema chiaro come in tema scuro.
            Background = isSelected
                ? ResolveBrush("SubtleFillColorSecondaryBrush", Colors.DimGray)
                : ResolveBrush("CardBackgroundFillColorDefaultBrush", Colors.DimGray),
            BorderBrush = isSelected
                ? ResolveBrush("AccentFillColorDefaultBrush", Colors.DeepSkyBlue)
                : ResolveBrush("CardStrokeColorDefaultBrush", Colors.Gray),
            Tag = phase,
        };

        var layout = new Grid { ColumnSpacing = 12 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(new GlyphTile
        {
            Glyph = phase.KindGlyph,
            Tone = phase.Tone,
            TileSize = 38,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock
        {
            Text = phase.DisplayName,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        texts.Children.Add(new TextBlock
        {
            Text = phase.NodeSubtitle,
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", Colors.Gray),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (phase.IsInitial)
        {
            texts.Children.Add(new TextBlock
            {
                Text = "Inizio dello scontro",
                FontSize = 12,
                Foreground = ResolveBrush("AccentTextFillColorPrimaryBrush", Colors.DeepSkyBlue),
            });
        }
        Grid.SetColumn(texts, 1);
        layout.Children.Add(texts);

        // Badge degli esiti: dicono a colpo d'occhio se dalla fase si può vincere o perdere.
        var outcomes = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -2, -4, 0),
        };
        AddOutcomeBadge(outcomes, phase, FusionBossPhaseKind.Victory, "", "SystemFillColorSuccessBrush", "Da qui lo scontro può finire con la vittoria");
        AddOutcomeBadge(outcomes, phase, FusionBossPhaseKind.Failure, "", "SystemFillColorCriticalBrush", "Da qui lo scontro può finire con la sconfitta");
        if (outcomes.Children.Count > 0)
        {
            Grid.SetColumn(outcomes, 1);
            layout.Children.Add(outcomes);
        }
        button.Content = layout;
        button.Click += PhaseButton_Click;
        if (isSelected)
        {
            // In un grafo largo la fase scelta non deve restare fuori dallo schermo.
            button.Loaded += (sender, _) => ((Button)sender).StartBringIntoView(new BringIntoViewOptions
            {
                AnimationDesired = true,
                HorizontalAlignmentRatio = 0.5,
                VerticalAlignmentRatio = 0.5,
            });
        }
        AutomationProperties.SetName(button, $"Fase {phase.DisplayName}");
        ToolTipService.SetToolTip(button, phase.IsDocumented
            ? phase.ContextText
            : $"{phase.DisplayName}: {phase.NodeSubtitle}");
        Canvas.SetLeft(button, position.X);
        Canvas.SetTop(button, position.Y);
        GraphCanvas.Children.Add(button);
    }

    private static void AddOutcomeBadge(
        Panel container,
        FusionBossPhaseViewModel phase,
        FusionBossPhaseKind kind,
        string glyph,
        string brushKey,
        string tooltip)
    {
        // Le fasi di arrivo non ne hanno bisogno: sono già vittoria o sconfitta.
        if (phase.IsTerminal ||
            !phase.TransitionItems.Any(transition => transition.Target?.Kind == kind))
        {
            return;
        }
        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 12,
            Foreground = ResolveBrush(brushKey, Colors.Gray),
        };
        ToolTipService.SetToolTip(icon, tooltip);
        container.Children.Add(icon);
    }

    private void PhaseButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FusionBossPhaseViewModel phase } && _viewModel is not null)
        {
            _viewModel.SelectedPhase = phase;
        }
    }

    private static Brush ResolveBrush(string resourceName, Windows.UI.Color fallback)
    {
        if (Application.Current.Resources.TryGetValue(resourceName, out var value) &&
            value is Brush brush)
        {
            return brush;
        }
        return new SolidColorBrush(fallback);
    }
}
