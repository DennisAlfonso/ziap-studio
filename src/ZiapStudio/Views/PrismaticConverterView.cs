using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Prismatic;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>Guided editing of the same catalog consumed by the game. Unknown fields survive edits.</summary>
public sealed class PrismaticConverterView : UserControl
{
    private readonly Grid _root = new();
    private readonly StackPanel _form = new() { Spacing = 12, Margin = new Thickness(20), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly TextBlock _diagnostics = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private PrismaticConverterViewModel? _vm;
    private bool _building;
    private readonly ComboBox _section = new() { ItemsSource = new[] { "Ricette", "Categorie", "Gruppi materiali", "Impostazioni", "Testi del menu" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private static readonly string[] Sections = ["recipes", "categories", "ingredientGroups", "settings", "ui"];
    public PrismaticConverterView()
    {
        Content = _root; _root.ColumnDefinitions.Add(new() { Width = new GridLength(300) }); _root.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var left = new Grid { Margin = new Thickness(16) }; left.RowDefinitions.Add(new() { Height = GridLength.Auto }); left.RowDefinitions.Add(new()); left.RowDefinitions.Add(new() { Height = GridLength.Auto });
        left.Children.Add(_section); Grid.SetRow(_list, 1); left.Children.Add(_list);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        var add = new Button { Content = "Aggiungi" }; add.Click += (_, _) => _vm?.Add();
        var remove = new Button { Content = "Rimuovi" }; remove.Click += (_, _) => _vm?.Remove();
        buttons.Children.Add(add); buttons.Children.Add(remove); Grid.SetRow(buttons, 2); left.Children.Add(buttons); _root.Children.Add(left);
        var scroll = new ScrollViewer { Content = _form, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; Grid.SetColumn(scroll, 1); _root.Children.Add(scroll);
        _section.SelectionChanged += (_, _) => { if (!_building && _section.SelectedIndex >= 0) _vm?.Select(Sections[_section.SelectedIndex]); };
        _list.SelectionChanged += (_, _) => { if (!_building && _list.SelectedIndex >= 0) _vm?.Select(_vm.Section, _list.SelectedIndex); };
        Loaded += (_, _) => Attach(); DataContextChanged += (_, _) => { if (IsLoaded) Attach(); };
        Unloaded += (_, _) => Detach();
    }
    private void Detach() { if (_vm is not null) { _vm.StructureChanged -= Rebuild; _vm.PropertyChanged -= ModelChanged; } _vm = null; }
    private void Attach() { Detach(); _vm = DataContext as PrismaticConverterViewModel; if (_vm is not null) { _vm.StructureChanged += Rebuild; _vm.PropertyChanged += ModelChanged; } Build(); }
    private void Rebuild(object? s, EventArgs e) => Build();
    private void ModelChanged(object? s, PropertyChangedEventArgs e) { if (_vm is not null) _diagnostics.Text = _vm.DiagnosticsText; }
    private static TextBlock Heading(string text, double size = 18) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
    private void Text(string label, string value, Action<string> changed, bool multiline = false)
    {
        var box = new TextBox { Header = label, Text = value, AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multiline ? 90 : 0 };
        box.TextChanged += (_, _) => { if (!_building) changed(box.Text); }; _form.Children.Add(box);
    }
    private void Number(string label, int value, Action<int> changed)
    {
        var box = new NumberBox { Header = label, Value = value, Minimum = 0, Maximum = 999999, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        box.ValueChanged += (_, _) => { if (!_building && double.IsFinite(box.Value)) changed((int)box.Value); }; _form.Children.Add(box);
    }
    private void Flag(string label, bool value, Action<bool> changed)
    {
        var box = new CheckBox { Content = label, IsChecked = value }; box.Checked += (_, _) => { if (!_building) changed(true); }; box.Unchecked += (_, _) => { if (!_building) changed(false); }; _form.Children.Add(box);
    }
    private void Choice(string label, string[] values, string current, Action<string> changed)
    {
        var combo = new ComboBox { Header = label, ItemsSource = values, SelectedItem = current, HorizontalAlignment = HorizontalAlignment.Stretch };
        combo.SelectionChanged += (_, _) => { if (!_building && combo.SelectedItem is string value) changed(value); }; _form.Children.Add(combo);
    }
    private void Localized(string key, string label)
    {
        var value = _vm!.Selected?[key];
        foreach (var language in new[] { "it", "en" })
        {
            var lang = language;
            Text(label + " · " + lang.ToUpperInvariant(), value is JsonObject o ? PrismaticConverterValidator.Text(o[lang]) : lang == "it" ? PrismaticConverterValidator.Text(value) : "", text =>
            {
                var current = _vm.Selected?[key]; var next = current is JsonObject obj ? obj.DeepClone().AsObject() : new JsonObject { ["it"] = PrismaticConverterValidator.Text(current) };
                next[lang] = text; _vm.Set(key, next);
            });
        }
    }
    private void Condition(string field, string title)
    {
        _form.Children.Add(Heading(title, 15));
        _form.Children.Add(Heading("true = sempre; false = mai. Le regole composte e lo script si modificano qui sotto. Lo script riceve ctx e deve restituire esattamente true; viene eseguito solo nel gioco.", 12));
        var templates = new ComboBox { Header = "Inserisci una regola", ItemsSource = new[] { "Sempre", "Mai", "Interruttore", "Variabile", "Ricetta già creata", "Script" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        var box = new TextBox { Text = _vm!.JsonDraft(field), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 100 };
        templates.SelectionChanged += (_, _) =>
        {
            box.Text = templates.SelectedIndex switch { 0 => "true", 1 => "false", 2 => "{\"switchId\": 1, \"value\": true}", 3 => "{\"variableId\": 1, \"operator\": \">=\", \"value\": 1}", 4 => "{\"crafted\": \"item-4\", \"quantity\": 1}", _ => "{\"script\": \"return ctx.s(1) === true;\"}" };
        };
        box.TextChanged += (_, _) => { if (!_building) _vm.SetJson(field, box.Text); }; _form.Children.Add(templates); _form.Children.Add(box);
    }
    private void Rows(string field, string title, bool ingredients = false, bool members = false)
    {
        _form.Children.Add(Heading(title));
        var array = _vm!.Selected?[field] as JsonArray ?? [];
        for (var i = 0; i < array.Count; i++)
        {
            var index = i; var entry = array[i] as JsonObject ?? new();
            var reference = ingredients ? entry["item"] as JsonObject : entry;
            var groupId = PrismaticConverterValidator.Text(entry["groupId"]);
            var row = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
            var options = _vm.Document.Items.Cast<object>().ToList();
            if (ingredients) options.AddRange((_vm.Working["ingredientGroups"] as JsonArray ?? []).OfType<JsonObject>().Select(g => new GroupOption(PrismaticConverterValidator.Text(g["id"]), PrismaticConverterValidator.Display(g["name"]))));
            var picker = new ComboBox { Header = ingredients ? "Materiale o gruppo" : "Oggetto", ItemsSource = options, IsEditable = true, IsTextSearchEnabled = true, HorizontalAlignment = HorizontalAlignment.Stretch };
            picker.SelectedItem = options.FirstOrDefault(o => o is PrismaticItemOption it && it.Kind == PrismaticConverterValidator.Text(reference?["kind"]) && it.Id == PrismaticConverterValidator.Integer(reference?["id"]) || o is GroupOption g && g.Id == groupId);
            void Change(Action<JsonObject> action, bool rebuild = false) { var next = (_vm.Selected![field] as JsonArray)!.DeepClone().AsArray(); action(next[index]!.AsObject()); _vm.Set(field, next); if (rebuild) Build(); }
            picker.SelectionChanged += (_, _) =>
            {
                if (_building) return;
                if (picker.SelectedItem is PrismaticItemOption it) Change(n => { var r = new JsonObject { ["kind"] = it.Kind, ["id"] = it.Id }; if (ingredients) { n.Remove("groupId"); n["item"] = r; } else { n["kind"] = it.Kind; n["id"] = it.Id; } });
                else if (picker.SelectedItem is GroupOption g) Change(n => { n.Remove("item"); n["groupId"] = g.Id; });
            };
            row.Children.Add(picker);
            if (!members)
            {
                var count = new NumberBox { Header = "Quantità", Value = PrismaticConverterValidator.Integer(entry["quantity"], 1), Minimum = 1, Maximum = 999999, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
                count.ValueChanged += (_, _) => { if (!_building && double.IsFinite(count.Value)) Change(n => n["quantity"] = (int)count.Value); }; row.Children.Add(count);
            }
            if (ingredients)
            {
                var consume = new CheckBox { Content = "Consuma il materiale (disattivato: catalizzatore riutilizzabile)", IsChecked = PrismaticConverterValidator.Boolean(entry["consume"], true) };
                consume.Checked += (_, _) => { if (!_building) Change(n => n["consume"] = true); }; consume.Unchecked += (_, _) => { if (!_building) Change(n => n["consume"] = false); }; row.Children.Add(consume);
            }
            var remove = new Button { Content = "Rimuovi riga" }; remove.Click += (_, _) => { var next = _vm.Selected![field]!.DeepClone().AsArray(); next.RemoveAt(index); _vm.Set(field, next); Build(); }; row.Children.Add(remove); _form.Children.Add(row);
        }
        var add = new Button { Content = "Aggiungi " + (ingredients ? "materiale" : members ? "oggetto al gruppo" : "risultato") };
        add.Click += (_, _) =>
        {
            var first = _vm.Document.Items.FirstOrDefault(); if (first is null) return;
            var reference = new JsonObject { ["kind"] = first.Kind, ["id"] = first.Id };
            var next = (_vm.Selected?[field] as JsonArray ?? []).DeepClone().AsArray();
            next.Add(ingredients ? new JsonObject { ["item"] = reference, ["quantity"] = 1, ["consume"] = true } : members ? reference : new JsonObject { ["kind"] = first.Kind, ["id"] = first.Id, ["quantity"] = 1 });
            _vm.Set(field, next); Build();
        }; _form.Children.Add(add);
    }
    private void Build()
    {
        if (_vm is null) return;
        _building = true;
        try
        {
            _section.SelectedIndex = Array.IndexOf(Sections, _vm.Section);
            var rows = (_vm.Working[_vm.Section] as JsonArray ?? []).OfType<JsonObject>().ToArray();
            _list.ItemsSource = rows.Select(r => _vm.RecordName(r) + "\n" + PrismaticConverterValidator.Text(r["id"])).ToArray(); _list.SelectedIndex = Math.Min(_vm.SelectedIndex, rows.Length - 1);
            _form.Children.Clear(); _form.Children.Add(Heading("Convertitore Prismatico", 24));
            _form.Children.Add(Heading("Un solo catalogo per ZIAP Studio e gioco. Salva, Annulla e Ripeti usano i comandi del documento. Le conversioni escludono equipaggiamenti indossati e oggetti protetti.", 12));
            var r = _vm.Selected;
            if (r is null) { _form.Children.Add(Heading("Seleziona una voce oppure aggiungine una.")); return; }
            if (_vm.Section == "settings")
            {
                Number("Quantità massima per conversione", PrismaticConverterValidator.Integer(r["maxBatch"]), n => _vm.Set("maxBatch", JsonValue.Create(n)));
                Number("Icona Rod", PrismaticConverterValidator.Integer(r["currencyIconIndex"], 1472), n => _vm.Set("currencyIconIndex", JsonValue.Create(n)));
                Flag("Consenti oggetti chiave come materiali", PrismaticConverterValidator.Boolean(r["allowKeyItems"]), b => _vm.Set("allowKeyItems", JsonValue.Create(b)));
                Text("Suono (JSON RPG Maker)", _vm.JsonDraft("sound"), text => _vm.SetJson("sound", text), true);
                foreach (var key in new[] { "title", "description" }) foreach (var lang in new[] { "it", "en" })
                {
                    var k = key; var l = lang;
                    Text((k == "title" ? "Titolo" : "Descrizione") + " · " + l, PrismaticConverterValidator.Display(_vm.Working[k] is JsonObject o ? o[l] : _vm.Working[k]), text => _vm.Edit(root => { var value = root[k] as JsonObject ?? new JsonObject { ["it"] = PrismaticConverterValidator.Text(root[k]) }; if (value.Parent is null) root[k] = value; value[l] = text; }));
                }
            }
            else if (_vm.Section == "ui") { foreach (var pair in r.ToArray()) Localized(pair.Key, pair.Key); }
            else
            {
                Text("ID stabile", PrismaticConverterValidator.Text(r["id"]), text => _vm.Set("id", JsonValue.Create(text)));
                Localized("name", "Nome (vuoto nella ricetta: usa il risultato)");
                if (_vm.Section != "ingredientGroups") Localized("description", "Descrizione");
                if (_vm.Section == "categories") { Number("Icona", PrismaticConverterValidator.Integer(r["iconIndex"], 0), n => _vm.Set("iconIndex", JsonValue.Create(n))); Condition("visibleWhen", "Visibilità della categoria"); }
                else if (_vm.Section == "ingredientGroups") Rows("members", "Materiali ammessi nel gruppo", members: true);
                else
                {
                    _form.Children.Add(Heading("Categorie della ricetta"));
                    foreach (var category in (_vm.Working["categories"] as JsonArray ?? []).OfType<JsonObject>())
                    {
                        var id = PrismaticConverterValidator.Text(category["id"]);
                        Flag(PrismaticConverterValidator.Display(category["name"]) + " · " + id, (r["categoryIds"] as JsonArray ?? []).Any(n => PrismaticConverterValidator.Text(n) == id), b => { var list = (_vm.Selected?["categoryIds"] as JsonArray ?? []).Select(PrismaticConverterValidator.Text).Where(s => s != id).ToList(); if (b) list.Add(id); _vm.Set("categoryIds", new JsonArray(list.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray())); });
                    }
                    Flag("Ricetta abilitata", PrismaticConverterValidator.Boolean(r["enabled"], true), b => _vm.Set("enabled", JsonValue.Create(b)));
                    Flag("Nascondi sempre questa ricetta", PrismaticConverterValidator.Boolean(r["hidden"]), b => _vm.Set("hidden", JsonValue.Create(b)));
                    Flag("Il risultato richiede una tabella premi Sintocassa valida", PrismaticConverterValidator.Boolean(r["requireUsableSynthChest"]), b => _vm.Set("requireUsableSynthChest", JsonValue.Create(b)));
                    Number("Costo in Rod", PrismaticConverterValidator.Integer(r["goldCost"], 0), n => _vm.Set("goldCost", JsonValue.Create(n)));
                    Choice("Quando bloccata", ["visible", "hidden", "masked"], PrismaticConverterValidator.Text(r["lockedPresentation"]), v => _vm.Set("lockedPresentation", JsonValue.Create(v)));
                    Choice("Sblocco: segue la condizione / resta acquisito nel salvataggio", ["dynamic", "permanent"], PrismaticConverterValidator.Text(r["unlockMode"]), v => _vm.Set("unlockMode", JsonValue.Create(v)));
                    Localized("lockedReason", "Motivo del blocco");
                    Rows("results", "Risultati"); Rows("ingredients", "Materiali richiesti", ingredients: true);
                    Condition("visibleWhen", "Condizione di visibilità"); Condition("unlockWhen", "Condizione di sblocco");
                }
            }
            var advanced = new Expander { Header = "Sorgente JSON della voce e campi aggiuntivi", HorizontalAlignment = HorizontalAlignment.Stretch };
            var raw = new TextBox { Text = r.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 160 };
            var apply = new Button { Content = "Applica sorgente JSON" }; var advancedPanel = new StackPanel { Spacing = 8 }; advancedPanel.Children.Add(raw); advancedPanel.Children.Add(apply); advanced.Content = advancedPanel;
            apply.Click += (_, _) => { try { var node = JsonNode.Parse(raw.Text) as JsonObject ?? throw new JsonException("Atteso un oggetto JSON."); _vm.Edit(root => { if (_vm.Section is "settings" or "ui") root[_vm.Section] = node; else root[_vm.Section]![_vm.SelectedIndex] = node; }, true); } catch (JsonException e) { _diagnostics.Text = e.Message; } }; _form.Children.Add(advanced);
            _form.Children.Add(Heading("Controlli")); _diagnostics.Text = _vm.DiagnosticsText; _form.Children.Add(_diagnostics);
        }
        finally { _building = false; }
    }
    private sealed record GroupOption(string Id, string Name) { public override string ToString() => $"Gruppo: {Name} · {Id}"; }
}
