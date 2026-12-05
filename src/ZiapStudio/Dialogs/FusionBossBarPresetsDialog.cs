using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.Views;

namespace ZiapStudio.Dialogs;

/// <summary>Modifiche locali al catalogo fino a «Salva configurazioni»; Annulla non scrive nulla.</summary>
public sealed class FusionBossBarPresetsDialog : ContentDialog
{
    private readonly FusionBossBarPresetService _service;
    private readonly ObservableCollection<FusionBossBarPreset> _entries;
    private readonly ComboBox _selector = new() { DisplayMemberPath = "Name", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _name = new();
    private readonly TextBox _first = new() { PlaceholderText = "#8f1327", MaxLength = 7 };
    private readonly TextBox _second = new() { PlaceholderText = "#f04b55", MaxLength = 7 };
    private readonly TextBox _note = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 104 };
    private readonly Border _preview = new() { Height = 20, CornerRadius = new CornerRadius(10) };
    private readonly InfoBar _error = new() { Severity = InfoBarSeverity.Error, IsClosable = false };
    private int _index = -1;
    private bool _loading;

    public FusionBossBarPresetsDialog(FusionBossBarPresetService service)
    {
        _service = service;
        _entries = new(service.Presets);
        Title = "Configurazioni universali delle barre";
        PrimaryButtonText = "Salva configurazioni";
        CloseButtonText = "Annulla";
        DefaultButton = ContentDialogButton.Primary;

        var panel = new StackPanel { Spacing = 14, MinWidth = 480, MaxWidth = 600 };
        panel.Children.Add(new TextBlock
        {
            Text = "Un catalogo condiviso fra tutti i progetti di Studio. Scegli una configurazione, assegnale un nome e documentala nelle note. Le modifiche si applicano ai boss solo quando scegli una configurazione nei loro selettori.",
            TextWrapping = TextWrapping.Wrap,
        });
        if (service.LoadError.Length > 0)
            panel.Children.Add(new InfoBar { IsOpen = true, Severity = InfoBarSeverity.Warning, IsClosable = false, Message = service.LoadError });
        panel.Children.Add(_selector);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var add = new Button { Content = "+ Nuova configurazione" };
        var remove = new Button { Content = "Rimuovi" };
        add.Click += (_, _) =>
        {
            StoreCurrent();
            _loading = true;
            _entries.Add(new(Guid.NewGuid().ToString("N"), "Nuova barra", _first.Text, _second.Text));
            _selector.SelectedIndex = _entries.Count - 1;
            _index = _selector.SelectedIndex;
            LoadCurrent();
            _loading = false;
        };
        remove.Click += (_, _) =>
        {
            if (_entries.Count <= 1 || _index < 0) return;
            _loading = true;
            var index = _index;
            _entries.RemoveAt(index);
            _selector.SelectedIndex = Math.Min(index, _entries.Count - 1);
            _index = _selector.SelectedIndex;
            LoadCurrent();
            _loading = false;
        };
        buttons.Children.Add(add);
        buttons.Children.Add(remove);
        panel.Children.Add(buttons);
        panel.Children.Add(Field("Nome della configurazione", _name));
        var colors = new Grid { ColumnSpacing = 12 };
        colors.ColumnDefinitions.Add(new ColumnDefinition());
        colors.ColumnDefinitions.Add(new ColumnDefinition());
        var first = Field("Colore di partenza", _first);
        var second = Field("Colore di arrivo", _second);
        Grid.SetColumn(second, 1);
        colors.Children.Add(first);
        colors.Children.Add(second);
        panel.Children.Add(colors);
        panel.Children.Add(_preview);
        panel.Children.Add(Field("Note", _note));
        panel.Children.Add(_error);
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        _selector.ItemsSource = _entries;
        _selector.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            var next = _selector.SelectedIndex;
            StoreCurrent();
            _loading = true;
            _selector.SelectedIndex = next;
            _index = next;
            LoadCurrent();
            _loading = false;
        };
        _first.TextChanged += (_, _) => UpdatePreview();
        _second.TextChanged += (_, _) => UpdatePreview();
        _selector.SelectedIndex = 0;
        PrimaryButtonClick += Save_Click;
    }

    private static StackPanel Field(string label, Control control)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, label);
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = label, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(control);
        return panel;
    }

    private void StoreCurrent()
    {
        if (_index < 0 || _index >= _entries.Count) return;
        _loading = true;
        _entries[_index] = _entries[_index] with { Name = _name.Text, Color1 = _first.Text, Color2 = _second.Text, Note = _note.Text };
        _selector.SelectedIndex = _index;
        _loading = false;
    }

    private void LoadCurrent()
    {
        if (_index < 0) return;
        var entry = _entries[_index];
        _name.Text = entry.Name;
        _first.Text = entry.Color1;
        _second.Text = entry.Color2;
        _note.Text = entry.Note;
        UpdatePreview();
    }

    private void UpdatePreview() => _preview.Background = FusionBossUi.Gradient(_first.Text, _second.Text);

    private async void Save_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            StoreCurrent();
            await _service.SaveAsync(_entries);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            args.Cancel = true;
            _error.Message = error.Message;
            _error.IsOpen = true;
        }
        finally { deferral.Complete(); }
    }
}
