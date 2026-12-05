using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.Core.Fusion.Enemies;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Dialogs;

/// <summary>
/// «Nuovo nemico»: nome, modello da cui partire, chiave Fusion e tag. Alla conferma crea scheda,
/// voce Fusion e prefab nella sessione (un solo passo di annulla); nulla va sul disco finché non
/// si salva. Se la creazione viene rifiutata il dialogo resta aperto con il motivo.
/// </summary>
public sealed class FusionEnemyCreationDialog : ContentDialog
{
    private readonly FusionEnemyDocumentViewModel _viewModel;
    private readonly TextBox _name = new() { Header = "Nome", PlaceholderText = "es. Vermiglio Corazzato" };
    private readonly ComboBox _model = new()
    {
        Header = "Parti da",
        DisplayMemberPath = "Label",
        HorizontalAlignment = HorizontalAlignment.Stretch,
        PlaceholderText = "Scegli un nemico esistente…",
    };
    private readonly TextBox _key = new() { Header = "Chiave Fusion", PlaceholderText = "es. vermiglioCorazzato" };
    private readonly TextBox _tags = new() { Header = "Tag (separati da virgola)", PlaceholderText = "enemy, add, umbra" };
    private readonly ComboBox _slot = new()
    {
        Header = "Slot in Enemies.json",
        DisplayMemberPath = "Label",
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };
    private readonly CheckBox _prefab = new() { Content = "Crea anche il prefab (serve per evocarlo da ondate e arene)" };
    private readonly TextBlock _modelNote = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly InfoBar _error = new() { Severity = InfoBarSeverity.Error, IsClosable = false };
    // WinUI notifica TextChanged in ritardo: per capire se un campo è stato scritto a mano si
    // confronta il testo con l'ultimo suggerimento, non con un flag impostato durante la scrittura.
    private string _suggestedKey = string.Empty;
    private string _suggestedTags = string.Empty;

    public FusionEnemyCreationDialog(FusionEnemyDocumentViewModel viewModel, int modelEnemyId, int slot)
    {
        _viewModel = viewModel;
        Title = "Nuovo nemico";
        PrimaryButtonText = "Crea";
        CloseButtonText = "Annulla";
        DefaultButton = ContentDialogButton.Primary;

        var models = viewModel.ModelChoices;
        var slots = viewModel.FreeSlotChoices;
        _model.ItemsSource = models;
        _slot.ItemsSource = slots;
        _model.SelectedItem = models.FirstOrDefault(choice => choice.Value == modelEnemyId.ToString(CultureInfo.InvariantCulture));
        _slot.SelectedItem = slots.FirstOrDefault(choice => choice.Value == slot.ToString(CultureInfo.InvariantCulture)) ?? slots.FirstOrDefault();

        var panel = new StackPanel { Spacing = 12, MinWidth = 440, MaxWidth = 560 };
        panel.Children.Add(new TextBlock
        {
            Text = "Il nuovo nemico parte come copia di uno esistente: statistiche, abilità, comportamento e ricompense. Dopo la creazione modifichi ciò che lo rende diverso.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(_name);
        panel.Children.Add(_model);
        panel.Children.Add(_modelNote);
        if (viewModel.HasCombat)
        {
            panel.Children.Add(_key);
            panel.Children.Add(_tags);
        }
        panel.Children.Add(_slot);
        if (viewModel.HasSpawnMap)
        {
            panel.Children.Add(_prefab);
        }
        if (slots.Count == 0)
        {
            panel.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Warning,
                Message = "Enemies.json non ha slot liberi: aumenta il massimo nel database di RPG Maker e riapri il progetto.",
            });
            IsPrimaryButtonEnabled = false;
        }
        panel.Children.Add(_error);
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        _name.TextChanged += (_, _) =>
        {
            if (_key.Text == _suggestedKey)
            {
                _suggestedKey = FusionEnemyDocumentViewModel.SuggestEntityId(_name.Text);
                _key.Text = _suggestedKey;
            }
        };
        _model.SelectionChanged += (_, _) => ModelChanged();
        ModelChanged();
        PrimaryButtonClick += OnPrimaryButtonClick;
    }

    private int ModelEnemyId =>
        _model.SelectedItem is FusionBossChoice choice && int.TryParse(choice.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : 0;

    private void ModelChanged()
    {
        var modelId = ModelEnemyId;
        var hasPrefab = modelId > 0 && _viewModel.ModelHasPrefab(modelId);
        _prefab.IsEnabled = hasPrefab;
        _prefab.IsChecked = hasPrefab;
        _modelNote.Text = modelId <= 0
            ? string.Empty
            : hasPrefab
                ? $"Il prefab verrà copiato da quello del modello su {_viewModel.SpawnMapName}: stesso aspetto e stessi comandi, con il nuovo numero di nemico."
                : "Questo modello non ha un prefab: il nuovo nemico non sarà evocabile finché non ne crei uno in RPG Maker.";
        if (_tags.Text == _suggestedTags && modelId > 0)
        {
            var tags = _viewModel.ModelTags(modelId);
            _suggestedTags = tags.Count > 0 ? string.Join(", ", tags) : "enemy";
            _tags.Text = _suggestedTags;
        }
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var result = _viewModel.Create(new FusionEnemyCreationDraft
        {
            Name = _name.Text,
            EntityId = _key.Text.Trim(),
            ModelEnemyId = ModelEnemyId,
            EnemyId = _slot.SelectedItem is FusionBossChoice slot && int.TryParse(slot.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var slotId)
                ? slotId
                : 0,
            Tags = _tags.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            CreatePrefab = _prefab.IsChecked == true && _viewModel.HasSpawnMap,
        });
        if (!result.Succeeded)
        {
            _error.Message = result.Error;
            _error.IsOpen = true;
            args.Cancel = true;
        }
    }
}
