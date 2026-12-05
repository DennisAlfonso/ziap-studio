using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using ZiapStudio.ViewModels;
using ZiapStudio.Dialogs;

namespace ZiapStudio.Views;

/// <summary>
/// Sezione «Boss»: statistiche, barre di vita e ricompense del boss e dei nemici che lo
/// accompagnano. Ogni valore si scrive nella stessa sessione di modifica del resto del
/// workspace, quindi Salva, Annulla e Ripristina valgono ovunque.
/// </summary>
public sealed partial class FusionBossBossSection : UserControl
{
    private readonly FusionBossEditCommitter _committer;
    private FusionBossCombatViewModel? _subscribed;

    public FusionBossBossSection()
    {
        InitializeComponent();
        _committer = new FusionBossEditCommitter(() => ViewModel);
        DataContextChanged += (_, args) =>
        {
            Unsubscribe();
            ViewModel = args.NewValue as FusionBossDocumentViewModel;
            Subscribe();
            Bindings.Update();
            QueueEntitySelectionSync();
        };
        Unloaded += (_, _) => _committer.Flush();
    }

    public FusionBossDocumentViewModel? ViewModel { get; private set; }

    private void Subscribe()
    {
        _subscribed = ViewModel?.Combat;
        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged += Combat_PropertyChanged;
        }
    }

    private void Unsubscribe()
    {
        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged -= Combat_PropertyChanged;
        }
        _subscribed = null;
    }

    private void Combat_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        // Cambiando scontro o nemico l'elenco e la selezione cambiano insieme: si riallinea la
        // selezione dopo che i binding hanno aggiornato l'elenco.
        if (string.IsNullOrEmpty(args.PropertyName) ||
            args.PropertyName is nameof(FusionBossCombatViewModel.Entities) or
                nameof(FusionBossCombatViewModel.SelectedEntity))
        {
            QueueEntitySelectionSync();
        }
    }

    private void QueueEntitySelectionSync() => DispatcherQueue.TryEnqueue(() =>
    {
        var selected = ViewModel?.Combat.SelectedEntity;
        if (!ReferenceEquals(EntityList.SelectedItem, selected))
        {
            EntityList.SelectedItem = selected;
        }
    });

    private void Entity_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (ViewModel is not null && e.ClickedItem is FusionBossEntityViewModel entity)
        {
            ViewModel.Combat.SelectedEntity = entity;
        }
    }

    // ---- Campi ---------------------------------------------------------------------------------

    private void EditField_TextChanged(object sender, TextChangedEventArgs e) => _committer.Touch();

    private void EditField_LostFocus(object sender, RoutedEventArgs e) => _committer.Flush();

    private void FieldReset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionBossFieldViewModel field })
        {
            field.Reset();
        }
    }

    // ---- Colori delle barre ----------------------------------------------------------------------

    private async void BarPresets_Click(object sender, RoutedEventArgs e)
    {
        _committer.Flush();
        if (ViewModel?.Combat is not { } combat) return;
        var dialog = new FusionBossBarPresetsDialog(combat.BarPresets) { XamlRoot = XamlRoot };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) combat.RefreshBarPresets();
    }

    private void Swatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: FusionBossBarViewModel bar } button)
        {
            return;
        }
        var second = button.Tag as string == "2";
        var initial = FusionBossUi.ParseColor(second ? bar.Color2 : bar.Color1);
        var picked = initial;
        var picker = new ColorPicker
        {
            Color = initial,
            IsAlphaEnabled = false,
            IsHexInputVisible = true,
            IsMoreButtonVisible = false,
            IsColorChannelTextInputVisible = false,
        };
        picker.ColorChanged += (_, args) => picked = args.NewColor;
        var flyout = new Flyout
        {
            Content = picker,
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft,
        };
        // Il colore si registra alla chiusura: trascinare il selettore non riempie la cronologia
        // di passaggi intermedi da annullare.
        flyout.Closed += (_, _) =>
        {
            if (picked != initial)
            {
                bar.SetColor(second, FusionBossUi.ToHex(picked));
                ViewModel?.CommitPendingEdits();
            }
        };
        flyout.ShowAt(button);
    }

    // ---- Ricompense, sfere e tag ------------------------------------------------------------------

    private void DropAdd_Click(object sender, RoutedEventArgs e) => ViewModel?.Combat.AddDrop();

    private void DropRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionBossDropViewModel row })
        {
            ViewModel?.Combat.RemoveDrop(row);
        }
    }

    private void BonusAdd_Click(object sender, RoutedEventArgs e) => ViewModel?.Combat.AddBonus();

    private void BonusRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionBossBonusViewModel row })
        {
            ViewModel?.Combat.RemoveBonus(row);
        }
    }

    private void TagAdd_Click(object sender, RoutedEventArgs e) => ViewModel?.Combat.AddTags();

    private void TagRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionBossTagViewModel tag })
        {
            ViewModel?.Combat.RemoveTag(tag);
        }
    }

    private void NewTag_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            ViewModel?.Combat.AddTags();
            e.Handled = true;
        }
    }
}
