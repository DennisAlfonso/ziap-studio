using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using ZiapStudio.Dialogs;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Il workspace Nemici: elenco a sinistra, scheda a destra. Sotto <see cref="NarrowWidth"/>
/// elenco e scheda si alternano a tutta larghezza, con un pulsante per tornare all'elenco.
/// </summary>
public sealed partial class FusionEnemyDocumentView : UserControl
{
    private const double NarrowWidth = 820;

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _commitTimer;
    private FusionEnemyDocumentViewModel? _subscribed;

    public FusionEnemyDocumentView()
    {
        InitializeComponent();
        // Le digitazioni entrano nella sessione dopo una breve pausa: Salva si attiva mentre si
        // scrive e nessun testo va perso con Ctrl+S.
        _commitTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _commitTimer.Interval = TimeSpan.FromMilliseconds(450);
        _commitTimer.IsRepeating = false;
        _commitTimer.Tick += (_, _) => ViewModel?.CommitPendingEdits();
        DataContextChanged += (_, args) =>
        {
            Flush();
            if (_subscribed is not null)
            {
                _subscribed.PropertyChanged -= ViewModel_PropertyChanged;
            }
            ViewModel = args.NewValue as FusionEnemyDocumentViewModel;
            _subscribed = ViewModel;
            if (_subscribed is not null)
            {
                _subscribed.PropertyChanged += ViewModel_PropertyChanged;
            }
            Bindings.Update();
            UpdateLayoutMode();
            QueueSelectionSync();
        };
        Unloaded += (_, _) => Flush();
    }

    public FusionEnemyDocumentViewModel? ViewModel { get; private set; }

    private void Flush()
    {
        _commitTimer.Stop();
        ViewModel?.CommitPendingEdits();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName) ||
            args.PropertyName is nameof(FusionEnemyDocumentViewModel.SelectedRow) or
                nameof(FusionEnemyDocumentViewModel.SelectedRule) or
                nameof(FusionEnemyDocumentViewModel.HasDetail))
        {
            UpdateLayoutMode();
            QueueSelectionSync();
        }
    }

    /// <summary>La selezione delle liste segue il view model, anche dopo un filtro o un annulla.</summary>
    private void QueueSelectionSync() => DispatcherQueue.TryEnqueue(() =>
    {
        if (ViewModel is null)
        {
            return;
        }
        if (!ReferenceEquals(EnemyList.SelectedItem, ViewModel.SelectedRow))
        {
            EnemyList.SelectedItem = ViewModel.SelectedRow;
        }
        if (ViewModel.SelectedRow is not null)
        {
            EnemyList.ScrollIntoView(ViewModel.SelectedRow);
        }
        if (RuleList is not null && !Equals(RuleList.SelectedItem, ViewModel.SelectedRule))
        {
            RuleList.SelectedItem = ViewModel.SelectedRule;
        }
    });

    // ---- Layout responsive ------------------------------------------------------------------------

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateLayoutMode();

    private void UpdateLayoutMode()
    {
        var narrow = RootGrid.ActualWidth > 0 && RootGrid.ActualWidth < NarrowWidth;
        var showDetail = ViewModel?.HasDetail == true;
        if (!narrow)
        {
            ListColumn.Width = new GridLength(340);
            DetailColumn.Width = new GridLength(1, GridUnitType.Star);
            ListPane.Visibility = Visibility.Visible;
            DetailPane.Visibility = Visibility.Visible;
            BackButton.Visibility = Visibility.Collapsed;
            return;
        }
        ListColumn.Width = showDetail ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        DetailColumn.Width = showDetail ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ListPane.Visibility = showDetail ? Visibility.Collapsed : Visibility.Visible;
        DetailPane.Visibility = showDetail ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = Visibility.Visible;
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ViewModel?.BackToList();

    // ---- Elenco e azioni di pagina ----------------------------------------------------------------

    private void Enemy_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (ViewModel is not null && e.ClickedItem is FusionEnemyRowViewModel row)
        {
            ViewModel.SelectedRow = row;
            QueueSelectionSync();
        }
    }

    private void Rules_Click(object sender, RoutedEventArgs e)
    {
        Flush();
        ViewModel?.ShowRules();
    }

    private async void Create_Click(object sender, RoutedEventArgs e) => await ShowCreationDialogAsync(0);

    private async void CreateHere_Click(object sender, RoutedEventArgs e) =>
        await ShowCreationDialogAsync(ViewModel?.SelectedRow?.Entry.EnemyId ?? 0);

    private async Task ShowCreationDialogAsync(int slot)
    {
        Flush();
        if (ViewModel is null)
        {
            return;
        }
        var modelId = ViewModel.SelectedRow is { IsEmptySlot: false, Entry.EnemyId: > 0 } selected
            ? selected.Entry.EnemyId
            : 0;
        var dialog = new FusionEnemyCreationDialog(ViewModel, modelId, slot) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
    }

    private void Link_Click(object sender, RoutedEventArgs e)
    {
        Flush();
        ViewModel?.LinkToFusion();
    }

    // ---- Campi ------------------------------------------------------------------------------------

    private void EditField_TextChanged(object sender, TextChangedEventArgs e)
    {
        _commitTimer.Stop();
        _commitTimer.Start();
    }

    private void EditField_LostFocus(object sender, RoutedEventArgs e) => Flush();

    private void FieldReset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionBossFieldViewModel field })
        {
            field.Reset();
        }
    }

    // ---- Abilità, tag, ricompense -----------------------------------------------------------------

    private void ActionAdd_Click(object sender, RoutedEventArgs e) => ViewModel?.AddAction();

    private void ActionRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionEnemyActionViewModel row })
        {
            ViewModel?.RemoveAction(row);
        }
    }

    private void TagAdd_Click(object sender, RoutedEventArgs e) => ViewModel?.AddTags();

    private void TagRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionBossTagViewModel tag })
        {
            ViewModel?.RemoveTag(tag);
        }
    }

    private void NewTag_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            ViewModel?.AddTags();
            e.Handled = true;
        }
    }

    private void DropAdd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionEnemyRewardBlockViewModel block })
        {
            block.AddDrop();
        }
    }

    private void BonusAdd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionEnemyRewardBlockViewModel block })
        {
            block.AddBonus();
        }
    }

    private void DropRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionBossDropViewModel row })
        {
            Blocks().FirstOrDefault(block => block.Drops.Contains(row))?.RemoveDrop(row);
        }
    }

    private void BonusRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionBossBonusViewModel row })
        {
            Blocks().FirstOrDefault(block => block.Bonuses.Contains(row))?.RemoveBonus(row);
        }
    }

    private IEnumerable<FusionEnemyRewardBlockViewModel> Blocks()
    {
        if (ViewModel?.Rewards is { } rewards)
        {
            yield return rewards;
        }
        if (ViewModel?.RuleRewards is { } rules)
        {
            yield return rules;
        }
    }

    // ---- Regole condivise -------------------------------------------------------------------------

    private void Rule_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (ViewModel is not null && e.ClickedItem is FusionEnemyRuleViewModel rule)
        {
            Flush();
            ViewModel.SelectedRule = rule;
        }
    }

    private void RuleAdd_Click(object sender, RoutedEventArgs e) => ViewModel?.AddRule();

    private void NewRule_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            ViewModel?.AddRule();
            e.Handled = true;
        }
    }

    private async void RuleRemove_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.SelectedRule is not { } rule)
        {
            return;
        }
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Eliminare la regola «{rule.Label}»?",
            Content = new TextBlock
            {
                Text = $"{ViewModel.RuleAffectedText}\n\nQuesti nemici non riceveranno più le ricompense della regola. Finché non salvi puoi tornare indietro con Annulla.",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "Elimina",
            CloseButtonText = "Annulla",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await confirm.ShowAsync() == ContentDialogResult.Primary)
        {
            ViewModel.RemoveSelectedRule();
        }
    }
}
