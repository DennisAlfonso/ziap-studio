using System.ComponentModel;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Drops;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

public sealed class DropTablesView : UserControl
{
    private readonly Grid _root = new();
    private readonly StackPanel _body = new() { Spacing = 14, Margin = new Thickness(20) };
    private readonly ListView _list = new();
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "Per Sintocassa", "Tutte le tabelle" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap }, _diagnostics = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly List<(int Index, TextBlock Text)> _probabilities = [];
    private DropTablesViewModel? _vm;
    private bool _building;
    public DropTablesView()
    {
        Content = _root; _root.ColumnDefinitions.Add(new() { Width = new GridLength(270) }); _root.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var navigation = new Grid { Margin = new Thickness(16) }; navigation.RowDefinitions.Add(new() { Height = GridLength.Auto }); navigation.RowDefinitions.Add(new()); navigation.Children.Add(_mode); Grid.SetRow(_list, 1); navigation.Children.Add(_list); _root.Children.Add(navigation);
        var scroll = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto }; Grid.SetColumn(scroll, 1); _root.Children.Add(scroll);
        _mode.SelectionChanged += (_, _) => { if (!_building) _vm?.SetMode(_mode.SelectedIndex == 1); };
        _list.SelectionChanged += (_, _) => { if (_building || _vm is null) return; if (_list.SelectedItem is DropItemOption item) _vm.SelectChest(item.Id); else if (_list.SelectedItem is TableChoice table) _vm.SelectTable(table.Id); };
        Loaded += (_, _) => Attach(); DataContextChanged += (_, _) => { if (IsLoaded) Attach(); }; Unloaded += (_, _) => Detach();
    }
    private void Detach() { if (_vm is not null) { _vm.PropertyChanged -= Changed; _vm.StructureChanged -= Structure; } _vm = null; }
    private void Attach() { Detach(); _vm = DataContext as DropTablesViewModel; if (_vm is not null) { _vm.PropertyChanged += Changed; _vm.StructureChanged += Structure; } Build(); }
    private void Structure(object? sender, EventArgs e) => Build();
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return; _status.Text = _vm.Status; _diagnostics.Text = _vm.DiagnosticsText;
        foreach (var (index, label) in _probabilities) label.Text = _vm.Probability(index);
    }
    private static TextBlock Label(string text, double size = 14) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
    private FrameworkElement Icon(int index, double size = 24)
    {
        var canvas = new Canvas { Width = size, Height = size, Clip = new RectangleGeometry { Rect = new Rect(0, 0, size, size) } };
        if (_vm is null || !System.IO.File.Exists(_vm.Document.IconSetPath)) return canvas;
        var image = new Image { Source = new BitmapImage(new Uri(_vm.Document.IconSetPath)), Width = size * 16, Stretch = Stretch.Uniform };
        Canvas.SetLeft(image, -(index % 16) * size); Canvas.SetTop(image, -Math.Floor(index / 16.0) * size); canvas.Children.Add(image); return canvas;
    }
    private static Grid TableGrid()
    {
        var grid = new Grid { ColumnSpacing = 8, MinWidth = 920 };
        foreach (var width in new[] { 120.0, 330, 90, 90, 90, 90, 50 }) grid.ColumnDefinitions.Add(new() { Width = new GridLength(width) });
        return grid;
    }
    private static void Cell(Grid grid, int column, FrameworkElement element) { Grid.SetColumn(element, column); grid.Children.Add(element); }
    private NumberBox Numeric(double value, double min, double max, Action<double> change)
    {
        var box = new NumberBox { Value = value, Minimum = min, Maximum = max, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, HorizontalAlignment = HorizontalAlignment.Stretch };
        box.ValueChanged += (_, _) => { if (!_building && double.IsFinite(box.Value)) change(box.Value); }; return box;
    }
    private void Build()
    {
        if (_vm is null) return; _building = true;
        try
        {
            _mode.SelectedIndex = _vm.TablesOnly ? 1 : 0;
            if (_vm.TablesOnly) { var choices = _vm.Tables.Select(t => new TableChoice(DropTablesCatalog.Text(t["id"]))).ToArray(); _list.ItemsSource = choices; _list.SelectedItem = choices.FirstOrDefault(t => t.Id == _vm.SelectedTableId); }
            else { var choices = _vm.Chests; _list.ItemsSource = choices; _list.SelectedItem = choices.FirstOrDefault(c => c.Id == _vm.SelectedChestId); }
            _body.Children.Clear(); _probabilities.Clear();
            var chest = !_vm.TablesOnly ? _vm.Chests.FirstOrDefault(c => c.Id == _vm.SelectedChestId) : null;
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            if (chest is not null) heading.Children.Add(Icon(chest.IconIndex, 32)); heading.Children.Add(Label(chest is not null ? chest.Name : "Tabelle premi", 25)); _body.Children.Add(heading);
            _body.Children.Add(Label("Ogni tabella pronta assegna sempre un premio. I pesi sono relativi: la probabilità effettiva viene normalizzata al 100%.", 13));
            var defaultMessage = new TextBox { Text = DropTablesCatalog.Text(_vm.Working["defaultText"]), PlaceholderText = "Token: %amt, %name, %icon, %cunit, %ccolor", HorizontalAlignment = HorizontalAlignment.Stretch };
            defaultMessage.TextChanged += (_, _) => { if (!_building) _vm.SetDefaultText(defaultMessage.Text); };
            _body.Children.Add(new Expander { Header = "Messaggio predefinito per tutte le tabelle", Content = defaultMessage, HorizontalAlignment = HorizontalAlignment.Stretch });
            if (chest is not null)
            {
                var choices = _vm.Tables.Select(t => new TableChoice(DropTablesCatalog.Text(t["id"]))).ToArray();
                var binding = new ComboBox { Header = "Tabella premi di questa Sintocassa", ItemsSource = choices, SelectedItem = choices.FirstOrDefault(t => t.Id == _vm.SelectedTableId), PlaceholderText = "Seleziona una tabella", HorizontalAlignment = HorizontalAlignment.Stretch };
                binding.SelectionChanged += (_, _) => { if (!_building && binding.SelectedItem is TableChoice choice) _vm.BindChest(choice.Id); }; _body.Children.Add(binding);
            }
            var create = new Button { Content = chest is null ? "Nuova tabella" : "Crea una tabella dedicata" }; create.Click += (_, _) => _vm.CreateTable(); _body.Children.Add(create);
            _status.Text = _vm.Status; _body.Children.Add(_status);
            var table = _vm.SelectedTable;
            if (table is null) return;
            _body.Children.Add(Label("ID stabile: " + _vm.SelectedTableId, 12));
            var shared = (_vm.Working["synthChests"] as JsonArray ?? []).OfType<JsonObject>().Where(b => DropTablesCatalog.Text(b["tableId"]) == _vm.SelectedTableId).Select(b => _vm.Document.Items.FirstOrDefault(i => i.Kind == "item" && i.Id == DropTablesCatalog.Int(b["itemId"]))?.Name).Where(n => n is not null).ToArray();
            if (shared.Length > 1) _body.Children.Add(Label("Tabella condivisa da: " + string.Join(", ", shared), 12));
            var enabled = new CheckBox { Content = "Tabella pronta: abilita le estrazioni", IsChecked = DropTablesCatalog.Enabled(table) };
            enabled.Checked += (_, _) => { if (!_building) _vm.SetTableField("enabled", JsonValue.Create(true)); }; enabled.Unchecked += (_, _) => { if (!_building) _vm.SetTableField("enabled", JsonValue.Create(false)); }; _body.Children.Add(enabled);
            var header = TableGrid(); var titles = new[] { "Tipo premio", "Premio / tabella", "Quantità", "Extra 0–N", "Peso", "Probabilità", "" };
            for (var c = 0; c < titles.Length; c++) Cell(header, c, Label(titles[c], 12)); _body.Children.Add(header);
            var entries = table["entries"] as JsonArray ?? [];
            for (var i = 0; i < entries.Count; i++)
            {
                var index = i; var entry = entries[i] as JsonObject ?? new(); var kind = DropTablesCatalog.Text(entry["kind"]); var row = TableGrid();
                var types = new[] { new KindChoice("item", "Oggetto"), new KindChoice("weapon", "Arma"), new KindChoice("armor", "Armatura"), new KindChoice("gold", "Valuta"), new KindChoice("table", "Altra tabella") };
                var type = new ComboBox { ItemsSource = types, SelectedItem = types.FirstOrDefault(t => t.Id == kind), HorizontalAlignment = HorizontalAlignment.Stretch };
                type.SelectionChanged += (_, _) => { if (!_building && type.SelectedItem is KindChoice choice) _vm.SetKind(index, choice.Id); }; Cell(row, 0, type);
                var target = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                if (kind == "table")
                {
                    var options = _vm.Tables.Select(t => new TableChoice(DropTablesCatalog.Text(t["id"]))).ToArray();
                    var picker = new ComboBox { ItemsSource = options, SelectedItem = options.FirstOrDefault(t => t.Id == DropTablesCatalog.Text(entry["tableId"])), Width = 250 };
                    picker.SelectionChanged += (_, _) => { if (!_building && picker.SelectedItem is TableChoice choice) _vm.SetEntry(index, "tableId", JsonValue.Create(choice.Id)); }; target.Children.Add(picker);
                    var open = new Button { Content = "Apri" }; open.Click += (_, _) => { var id = DropTablesCatalog.Text((_vm.SelectedTable?["entries"] as JsonArray)?[index]?["tableId"]); if (id.Length > 0) _vm.SelectTable(id); }; target.Children.Add(open);
                }
                else if (kind == "gold")
                {
                    target.Children.Add(Icon(1472));
                    var id = new TextBox { Text = DropTablesCatalog.Text(entry["currencyId"]), PlaceholderText = "Rod (vuoto) / ID valuta custom", Width = 290 };
                    id.TextChanged += (_, _) => { if (!_building) _vm.SetEntry(index, "currencyId", JsonValue.Create(id.Text)); }; target.Children.Add(id);
                }
                else
                {
                    var options = _vm.Document.Items.Where(o => o.Kind == kind).ToArray(); var selected = options.FirstOrDefault(o => o.Id == DropTablesCatalog.Int(entry["id"]));
                    var icon = Icon(selected?.IconIndex ?? 0); target.Children.Add(icon);
                    var picker = new ComboBox { ItemsSource = options, SelectedItem = selected, IsEditable = true, IsTextSearchEnabled = true, Width = 290 };
                    picker.SelectionChanged += (_, _) => { if (!_building && picker.SelectedItem is DropItemOption option) { _vm.SetEntry(index, "id", JsonValue.Create(option.Id)); target.Children.RemoveAt(0); target.Children.Insert(0, Icon(option.IconIndex)); } }; target.Children.Add(picker);
                }
                Cell(row, 1, target);
                if (kind == "table") { Cell(row, 2, Label("—")); Cell(row, 3, Label("—")); }
                else { Cell(row, 2, Numeric(DropTablesCatalog.Number(entry["amount"]), 1, 999999, n => _vm.SetEntry(index, "amount", JsonValue.Create(n)))); Cell(row, 3, Numeric(DropTablesCatalog.Number(entry["variance"]), 0, 999999, n => _vm.SetEntry(index, "variance", JsonValue.Create(n)))); }
                Cell(row, 4, Numeric(DropTablesCatalog.Number(entry["weight"]), 0, 1000000000, n => _vm.SetEntry(index, "weight", JsonValue.Create(n))));
                var probability = Label(_vm.Probability(index)); probability.VerticalAlignment = VerticalAlignment.Center; _probabilities.Add((index, probability)); Cell(row, 5, probability);
                var remove = new Button { Content = "×" }; remove.Click += (_, _) => _vm.RemoveEntry(index); Cell(row, 6, remove); _body.Children.Add(row);
                if (kind != "table")
                {
                    var message = new TextBox { Text = DropTablesCatalog.Text(entry["text"]), PlaceholderText = "Vuoto: messaggio predefinito. Token: %amt, %name, %icon, %cunit, %ccolor", HorizontalAlignment = HorizontalAlignment.Stretch };
                    message.TextChanged += (_, _) => { if (!_building) _vm.SetEntry(index, "text", JsonValue.Create(message.Text)); };
                    _body.Children.Add(new Expander { Header = "Messaggio premio " + (index + 1), Content = message, HorizontalAlignment = HorizontalAlignment.Stretch });
                }
            }
            var add = new Button { Content = "Aggiungi premio" }; add.Click += (_, _) => _vm.AddEntry(); _body.Children.Add(add);
            _body.Children.Add(Label("Controlli", 18)); _diagnostics.Text = _vm.DiagnosticsText; _body.Children.Add(_diagnostics);
        }
        finally { _building = false; }
    }
    private sealed record TableChoice(string Id) { public override string ToString() => Id; }
    private sealed record KindChoice(string Id, string Label) { public override string ToString() => Label; }
}
