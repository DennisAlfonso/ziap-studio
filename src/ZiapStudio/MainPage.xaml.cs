using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ZiapStudio.Core.Models;
using ZiapStudio.Core.Fusion.Weapons;
using ZiapStudio.Dialogs;
using ZiapStudio.Services;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;
using ZiapStudio.Services.Diagnostics;
using ZiapStudio.ViewModels;
using ZiapStudio.Views;

namespace ZiapStudio;

public sealed partial class MainPage : Page
{
    private const double ExpandedProjectsPaneWidth = 292;
    private const double CompactProjectsPaneWidth = 64;
    private StudioLayoutSettings _layoutSettings;
    private double _explorerWidth;
    private double _databaseListWidth;
    private bool _isProjectPaneExpanded = true;
    private FrameworkElement? _activeSplitter;
    private ColumnDefinition? _activeSplitterColumn;
    private double _splitterStartPointerX;
    private double _splitterStartWidth;
    private double _splitterMinimumWidth;
    private double _splitterMaximumWidth;
    private readonly DispatcherTimer _projectSafetyTimer = new()
    {
        Interval = TimeSpan.FromSeconds(1),
    };

    private readonly GitPanelFactory _gitPanelFactory;
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    public StudioUpdatesViewModel Updates { get; }
    public event EventHandler? SessionReady;
    public string ApplicationVersion => Updates.InstalledVersion;
    public string ApplicationVersionLabel => "ZIAP Studio " + ApplicationVersion;

    public MainPageViewModel ViewModel { get; }

    public MainPage(
        MainPageViewModel viewModel,
        StudioLayoutSettings layoutSettings,
        GitPanelFactory gitPanelFactory,
        StudioUpdatesViewModel updates)
    {
        ViewModel = viewModel;
        Updates = updates;
        _gitPanelFactory = gitPanelFactory;
        _layoutSettings = layoutSettings;
        _explorerWidth = layoutSettings.ExplorerWidth;
        _databaseListWidth = layoutSettings.DatabaseListWidth;
        InitializeComponent();
        SettingsView.SetModel(updates);
        SettingsView.PickDirectory = () => ViewModel.PickFolderAsync("Usa per i download");
        SettingsView.BackRequested += (_, _) => CloseSettings();
        SettingsView.SignInRequested += async (_, _) => await ViewModel.SignInAsync();
        _updateTimer.Tick += async (_, _) => await Updates.CheckAsync(automatic: true);
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        _projectSafetyTimer.Tick += ProjectSafetyTimer_Tick;
        SetProjectsPaneExpanded(expanded: true);
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.InitializeAsync();
        SessionReady?.Invoke(this, EventArgs.Empty);
        _projectSafetyTimer.Start();
        await Updates.InitializeAsync();
        _updateTimer.Start();
    }

    public void StopUpdates() { _updateTimer.Stop(); Updates.Cancel(); }
    private async void TilesetEditorRequested(object? sender,TilesetEditorRequestedEventArgs e)=>await ViewModel.OpenTilesetEditorAsync(e.TilesetId,e.Mode);
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        WorkspaceSurface.Visibility = Visibility.Collapsed;
        SettingsView.Visibility = Visibility.Visible;
    }
    private void CloseSettings()
    {
        SettingsView.Visibility = Visibility.Collapsed;
        WorkspaceSurface.Visibility = Visibility.Visible;
    }

    private async void ProjectSafetyTimer_Tick(object? sender, object e) =>
        await ViewModel.PollProjectSafetyAsync();

    public StudioLayoutSettings CaptureLayoutSettings() =>
        _layoutSettings = _layoutSettings with
        {
            IsProjectPaneExpanded = ViewModel.HasProject && _isProjectPaneExpanded,
            ExplorerWidth = _explorerWidth,
            DatabaseListWidth = _databaseListWidth,
        };

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainPageViewModel.IsAuthenticated))
            _ = Updates.AuthenticationChangedAsync();
        if (args.PropertyName == nameof(MainPageViewModel.ProjectPath))
            DispatcherQueue.TryEnqueue(() => _ = UpdateGitAvailabilityAsync());
        if (args.PropertyName == nameof(MainPageViewModel.HasProject))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                SetProjectsPaneExpanded(
                    !ViewModel.HasProject || _layoutSettings.IsProjectPaneExpanded);
                ApplyPersistedPanelWidths();
            });
            return;
        }

        if (args.PropertyName == nameof(MainPageViewModel.HasRemoteLocalizationCard))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (OverviewSections is not null)
                {
                    ApplyOverviewSectionsLayout(OverviewSections.ActualWidth);
                }
            });
        }
    }

    private void ToggleProjectsPane_Click(object sender, RoutedEventArgs e) =>
        SetProjectsPaneExpanded(!ViewModel.HasProject || !_isProjectPaneExpanded);

    private void SetProjectsPaneExpanded(bool expanded)
    {
        _isProjectPaneExpanded = expanded;
        ProjectsPaneColumn.Width = new GridLength(
            expanded ? ExpandedProjectsPaneWidth : CompactProjectsPaneWidth);
        ExpandedProjectsPane.Visibility = expanded
            ? Visibility.Visible
            : Visibility.Collapsed;
        CompactProjectsPane.Visibility = expanded
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ProjectWorkspace_Loaded(object sender, RoutedEventArgs e) =>
        ApplyPersistedPanelWidths();

    private void DatabaseDocument_Loaded(object sender, RoutedEventArgs e) =>
        DatabaseListColumn.Width = new GridLength(_databaseListWidth);

    private async void OpenSynthChestTable_Click(object sender, RoutedEventArgs e) => await ViewModel.OpenSelectedSynthChestTableAsync();

    private async void CreateWeapon_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: RpgMakerDatabaseDocumentViewModel database })
        {
            return;
        }

        var dialog = new WeaponCreationDialog(database.WeaponCatalog)
        {
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.Draft is { } draft)
        {
            try
            {
                database.CreateWeapon(draft);
            }
            catch (Exception exception)
            {
                await new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = "Impossibile creare l'arma",
                    Content = exception.Message,
                    CloseButtonText = "Chiudi",
                }.ShowAsync();
            }
        }
    }

    private void ApplyPersistedPanelWidths()
    {
        if (ProjectExplorerColumn is not null)
        {
            ProjectExplorerColumn.Width = new GridLength(_explorerWidth);
        }

        if (DatabaseListColumn is not null)
        {
            DatabaseListColumn.Width = new GridLength(_databaseListWidth);
        }
    }

    private void ProjectExplorerPane_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width >= 220)
        {
            _explorerWidth = e.NewSize.Width;
        }
    }

    private void DatabaseListPane_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width >= 360)
        {
            _databaseListWidth = e.NewSize.Width;
        }
    }

    private void OverviewSections_SizeChanged(object sender, SizeChangedEventArgs e)
        => ApplyOverviewSectionsLayout(e.NewSize.Width);

    private void ApplyOverviewSectionsLayout(double availableWidth)
    {
        var useWideLayout = availableWidth >= 1050 &&
            ViewModel.HasRemoteLocalizationCard;
        OverviewPrimaryColumn.Width = new GridLength(
            useWideLayout ? 2 : 1,
            GridUnitType.Star);
        OverviewSectionGap.Width = new GridLength(useWideLayout ? 24 : 0);
        OverviewSecondaryColumn.Width = useWideLayout
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(0);
        if (RemoteLocalizationCard is not null)
        {
            Grid.SetColumnSpan(RemoteLocalizationCard, useWideLayout ? 1 : 3);
        }
        if (PreflightCard is not null)
        {
            Grid.SetRow(PreflightCard, 1);
            Grid.SetColumn(PreflightCard, 0);
            Grid.SetColumnSpan(PreflightCard, useWideLayout ? 1 : 3);
        }
        Grid.SetRow(OverviewDetailsSection, useWideLayout ? 0 : 2);
        Grid.SetColumn(OverviewDetailsSection, useWideLayout ? 2 : 0);
        Grid.SetColumnSpan(OverviewDetailsSection, useWideLayout ? 1 : 3);
        Grid.SetRowSpan(OverviewDetailsSection, useWideLayout ? 2 : 1);
    }

    private void ExplorerSplitter_PointerPressed(object sender, PointerRoutedEventArgs e) =>
        BeginColumnResize(
            sender,
            e,
            ProjectExplorerColumn,
            minimumWidth: 220,
            maximumWidth: 550);

    private void ExplorerSplitter_PointerMoved(object sender, PointerRoutedEventArgs e) =>
        ContinueColumnResize(sender, e);

    private void DatabaseSplitter_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var availableMaximum = Math.Max(
            360,
            DatabaseDocument.ActualWidth - 306);
        BeginColumnResize(
            sender,
            e,
            DatabaseListColumn,
            minimumWidth: 360,
            maximumWidth: Math.Min(1200, availableMaximum));
    }

    private void DatabaseSplitter_PointerMoved(object sender, PointerRoutedEventArgs e) =>
        ContinueColumnResize(sender, e);

    private void BeginColumnResize(
        object sender,
        PointerRoutedEventArgs e,
        ColumnDefinition column,
        double minimumWidth,
        double maximumWidth)
    {
        if (sender is not FrameworkElement splitter)
        {
            return;
        }

        _activeSplitter = splitter;
        _activeSplitterColumn = column;
        _splitterStartPointerX = e.GetCurrentPoint(this).Position.X;
        _splitterStartWidth = column.ActualWidth;
        _splitterMinimumWidth = minimumWidth;
        _splitterMaximumWidth = Math.Max(minimumWidth, maximumWidth);
        splitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void ContinueColumnResize(object sender, PointerRoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, _activeSplitter) || _activeSplitterColumn is null)
        {
            return;
        }

        var pointerX = e.GetCurrentPoint(this).Position.X;
        var width = Math.Clamp(
            _splitterStartWidth + pointerX - _splitterStartPointerX,
            _splitterMinimumWidth,
            _splitterMaximumWidth);
        _activeSplitterColumn.Width = new GridLength(width);
        e.Handled = true;
    }

    private void Splitter_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement splitter && ReferenceEquals(splitter, _activeSplitter))
        {
            splitter.ReleasePointerCapture(e.Pointer);
            ClearActiveSplitter();
            e.Handled = true;
        }
    }

    private void Splitter_PointerCaptureLost(object sender, PointerRoutedEventArgs e) =>
        ClearActiveSplitter();

    private void ClearActiveSplitter()
    {
        _activeSplitter = null;
        _activeSplitterColumn = null;
    }

    private async void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        if (await ConfirmCloseDirtyDocumentsAsync())
        {
            await ViewModel.OpenProjectAsync();
        }
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SignInAsync();

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SignOutAsync();
        if (!ViewModel.IsAuthenticated)
        {
            _gitPanelFactory.ClearAccess();
        }
    }

    private async void CloneProject_Click(object sender, RoutedEventArgs e)
    {
        var parent = await ViewModel.PickFolderAsync("Scarica qui");
        if (parent is null)
        {
            return;
        }

        var model = new GitCloneProgressModel();
        using var cancellation = new CancellationTokenSource();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var progress = new Progress<GitTransferProgress>(update => model.Apply(update, clock.Elapsed));
        var progressDialog = new GitCloneProgressDialog(model, parent, cancellation) { XamlRoot = XamlRoot };
        _ = progressDialog.ShowAsync();
        string? clonedPath = null;
        string? error = null;
        try
        {
            clonedPath = await _gitPanelFactory.CloneDefaultRepositoryAsync(parent, progress, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Annullato dall'utente (un timeout di rete non passa da qui: finisce nel messaggio di errore sotto): la cartella parziale è già stata rimossa.
        }
        catch (Exception exception)
        {
            error = GitErrorMessages.Describe(exception);
        }
        finally
        {
            progressDialog.Hide();
        }

        if (error is not null)
        {
            await new ContentDialog
            {
                Title = "Download non riuscito",
                Content = new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = "Chiudi",
                XamlRoot = XamlRoot,
            }.ShowAsync();
            return;
        }

        if (clonedPath is not null && await ConfirmCloseDirtyDocumentsAsync())
        {
            await ViewModel.OpenProjectAtPathAsync(clonedPath);
        }
    }

    private void OpenGitDocument_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CloseSettings();
            ViewModel.OpenGitDocument(_gitPanelFactory.Create);
        }
        catch (Exception exception)
        {
            var report = StudioDiagnostics.WriteException(exception, "GitDocument.Open");
            ViewModel.ReportUiError("Impossibile aprire la scheda Git. " +
                (report is null ? "Controlla gli eventi di Windows." : $"Dettagli salvati in {report}"));
        }
    }

    /// <summary>La voce Git compare solo quando è aperto il progetto di gioco.</summary>
    private async Task UpdateGitAvailabilityAsync()
    {
        var path = ViewModel.ProjectPath;
        var available = await Task.Run(() => _gitPanelFactory.IsGameProject(path));
        if (path != ViewModel.ProjectPath) return;
        ExpandedGitButton.Visibility = CompactGitButton.Visibility =
            available ? Visibility.Visible : Visibility.Collapsed;
    }

    private void GitDocument_Loaded(object sender, RoutedEventArgs e)
    {
        var view = (GitDocumentView)sender;
        view.OpenInStudio = OpenGitFileInStudioAsync;
        view.RevealInProject = RevealInProjectExplorerAsync;
    }

    private async Task<bool> OpenGitFileInStudioAsync(string fullPath)
    {
        if (ViewModel.FindExplorerPath(fullPath) is not [.., { Document: not null } item]) return false;
        await ViewModel.OpenDocumentAsync(item);
        return true;
    }

    private async Task<bool> RevealInProjectExplorerAsync(string fullPath)
    {
        var chain = ViewModel.FindExplorerPath(fullPath);
        if (chain.Count == 0 || ProjectExplorerTree is null) return false;
        foreach (var parent in chain.Take(chain.Count - 1))
        {
            if (ProjectExplorerTree.ContainerFromItem(parent) is TreeViewItem container) container.IsExpanded = true;
            // I contenitori dei figli nascono al giro di layout successivo.
            await Task.Delay(60);
            ProjectExplorerTree.UpdateLayout();
        }

        if (ProjectExplorerTree.ContainerFromItem(chain[^1]) is not TreeViewItem target) return false;
        ProjectExplorerTree.SelectedItem = chain[^1];
        target.StartBringIntoView();
        return true;
    }

    /// <summary>Al ritorno su Studio (per esempio da RPG Maker) la scheda Git si aggiorna da sola.</summary>
    public async void WindowActivated()
    {
        if (ViewModel.ActiveGitDocument is { } git) await git.RefreshQuietlyAsync();
    }

    private async void RecentProjectsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ZiapProject project)
        {
            if (await ConfirmCloseDirtyDocumentsAsync())
            {
                await ViewModel.OpenRecentProjectAsync(project);
            }
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e) =>
        ViewModel.OpenCurrentProjectFolder();

    private async void ProjectExplorer_ItemInvoked(
        TreeView sender,
        TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is ProjectExplorerItemViewModel item)
        {
            await ViewModel.OpenDocumentAsync(item);
        }
    }

    private void ProjectOverview_Click(object sender, RoutedEventArgs e) =>
        ViewModel.ShowProjectOverview();

    private void OpenRemoteLocalizationDocument_Click(object sender, RoutedEventArgs e) =>
        ViewModel.OpenRemoteLocalizationDocument();

    private void OpenPreflightDocument_Click(object sender, RoutedEventArgs e) =>
        ViewModel.OpenPreflightDocument();

    private async void OpenFusionBossDocumentation_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.ActiveFusionBossDocument is not { } document)
        {
            return;
        }

        try
        {
            await FusionBossDocumentationWindowCoordinator.ShowAsync(document.ProjectPath);
        }
        catch (Exception exception)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Documentazione non disponibile",
                Content = exception.Message,
                CloseButtonText = "Chiudi",
            };
            await dialog.ShowAsync();
        }
    }

    private async void AnalyzePreflight_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.AnalyzePreflightAsync();

    private void AddFusionAudioEvent_Click(object sender, RoutedEventArgs e) =>
        ViewModel.AddFusionAudioEvent();

    private void RemoveFusionAudioEvent_Click(object sender, RoutedEventArgs e) =>
        ViewModel.RemoveFusionAudioEvent();

    private async void PlayFusionAudio_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.PlaySelectedFusionAudioAsync();

    private void StopFusionAudio_Click(object sender, RoutedEventArgs e) =>
        ViewModel.StopFusionAudioPreview();

    private async void ValidateFusionAudio_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.ValidateFusionAudioAsync();

    private void OpenFusionAudioFolder_Click(object sender, RoutedEventArgs e) =>
        ViewModel.OpenFusionAudioFolder();

    private void AddFusionAudioVariant_Click(object sender, RoutedEventArgs e) =>
        ViewModel.AddFusionAudioVariant();

    private async void PlayFusionAudioVariant_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionAudioVariantViewModel variant })
        {
            await ViewModel.PlayFusionAudioVariantAsync(variant);
        }
    }

    private void RemoveFusionAudioVariant_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionAudioVariantViewModel variant })
        {
            ViewModel.RemoveFusionAudioVariant(variant);
        }
    }

    private void FusionAudioFileSelector_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is AutoSuggestBox selector)
        {
            UpdateFusionAudioFileSuggestions(selector, string.Empty, open: true);
        }
    }

    private void FusionAudioFileSelector_TextChanged(
        AutoSuggestBox sender,
        AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }

        sender.Tag = null;
        UpdateFusionAudioFileSuggestions(sender, sender.Text, open: true);
    }

    private void FusionAudioFileSelector_SuggestionChosen(
        AutoSuggestBox sender,
        AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        sender.Tag = args.SelectedItem as FusionAudioFileOptionViewModel;
    }

    private void FusionAudioFileSelector_QuerySubmitted(
        AutoSuggestBox sender,
        AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (sender.DataContext is not FusionAudioVariantViewModel variant)
        {
            return;
        }

        var option = args.ChosenSuggestion as FusionAudioFileOptionViewModel ??
            sender.Tag as FusionAudioFileOptionViewModel ??
            ViewModel.ActiveFusionAudioDocument?.FindAudioFile(args.QueryText) ??
            (sender.ItemsSource as IEnumerable<FusionAudioFileOptionViewModel>)?.FirstOrDefault();
        if (option is null)
        {
            return;
        }

        variant.File = option.CatalogPath;
        sender.Text = option.CatalogPath;
        sender.Tag = null;
        sender.IsSuggestionListOpen = false;
    }

    private void FusionAudioFileSelector_PreviewKeyDown(
        object sender,
        KeyRoutedEventArgs e)
    {
        if (sender is not AutoSuggestBox selector)
        {
            return;
        }

        if (e.Key is Windows.System.VirtualKey.Up or Windows.System.VirtualKey.Down)
        {
            if (!selector.IsSuggestionListOpen)
            {
                UpdateFusionAudioFileSuggestions(selector, selector.Text, open: true);
            }
            return;
        }

        if (e.Key != Windows.System.VirtualKey.Space)
        {
            return;
        }

        var option = selector.Tag as FusionAudioFileOptionViewModel ??
            ViewModel.ActiveFusionAudioDocument?.FindAudioFile(selector.Text) ??
            (selector.ItemsSource as IEnumerable<FusionAudioFileOptionViewModel>)?.FirstOrDefault();
        if (option is null)
        {
            return;
        }

        e.Handled = true;
        ViewModel.PlayFusionAudioFile(option);
    }

    private void PreviewFusionAudioFile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FusionAudioFileOptionViewModel option })
        {
            ViewModel.PlayFusionAudioFile(option);
        }
    }

    private void UpdateFusionAudioFileSuggestions(
        AutoSuggestBox selector,
        string? query,
        bool open)
    {
        var suggestions = ViewModel.ActiveFusionAudioDocument?.SearchAudioFiles(query) ?? [];
        selector.ItemsSource = suggestions;
        selector.IsSuggestionListOpen = open && suggestions.Count > 0;
    }

    private async void OpenPreflightIssue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PreflightIssueViewModel item })
        {
            await ViewModel.OpenPreflightIssueAsync(item);
        }
    }

    private async void IgnorePreflightIssue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PreflightIssueViewModel item })
        {
            return;
        }

        var reasonBox = new TextBox
        {
            Header = "Motivo (facoltativo)",
            PlaceholderText = "Perché questo problema è accettabile?",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinWidth = 420,
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Ignora {item.RuleId}",
            Content = reasonBox,
            PrimaryButtonText = "Ignora",
            CloseButtonText = "Annulla",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.IgnorePreflightIssueAsync(item, reasonBox.Text);
        }
    }

    private async void RestorePreflightIssue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PreflightIssueViewModel item })
        {
            await ViewModel.RestorePreflightIssueAsync(item);
        }
    }

    private async void RestoreAllPreflight_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.RestoreAllPreflightIssuesAsync();

    private async void CleanObsoletePreflight_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.CleanObsoletePreflightSuppressionsAsync();

    private void OpenRemoteLocalizationAreaInConsole_Click(object sender, RoutedEventArgs e) =>
        ViewModel.OpenRemoteLocalizationAreaInConsole();

    private async void DocumentTabs_TabCloseRequested(
        TabView sender,
        TabViewTabCloseRequestedEventArgs args)
    {
        if (args.Tab.DataContext is DocumentTabViewModel document &&
            await ConfirmCloseDocumentAsync(document))
        {
            ViewModel.CloseDocument(document, discardChanges: document.IsDirty);
        }
    }

    private async void SaveDocument_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SaveSelectedDocumentAsync();

    private async void SaveAll_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SaveAllAsync();

    private void Undo_Click(object sender, RoutedEventArgs e) =>
        ViewModel.UndoSelectedDocument();

    private void Redo_Click(object sender, RoutedEventArgs e) =>
        ViewModel.RedoSelectedDocument();

    private async void SaveKeyboardAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.CanSaveDocument)
        {
            await ViewModel.SaveSelectedDocumentAsync();
        }
    }

    private async void SaveAllKeyboardAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.CanSaveAll)
        {
            await ViewModel.SaveAllAsync();
        }
    }

    private void UndoKeyboardAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.UndoSelectedDocument();
    }

    private void RedoKeyboardAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.RedoSelectedDocument();
    }

    public async Task<bool> ConfirmCloseDirtyDocumentsAsync()
    {
        ViewModel.CommitPendingDocumentEdits();
        var dirtyDocuments = ViewModel.DirtyDocuments;
        var orphans = ViewModel.OrphanCombatChanges;
        if (dirtyDocuments.Count == 0 && orphans.Count == 0)
        {
            return true;
        }

        var orphanFiles = string.Join(", ", orphans.Select(session => Path.GetFileName(session.SourceSnapshot.SourcePath)).Distinct());
        var message = dirtyDocuments.Count == 1 && orphans.Count == 0
            ? $"{dirtyDocuments[0].DisplayName} contiene modifiche non salvate."
            : $"{dirtyDocuments.Count} documenti contengono modifiche non salvate.";
        if (orphans.Count > 0)
        {
            message = (dirtyDocuments.Count == 0 ? string.Empty : message + "\n\n")
                + $"Modifiche di combattimento non salvate in {orphanFiles} (nessuna scheda le mostra più).";
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Modifiche non salvate",
            Content = message,
            PrimaryButtonText = dirtyDocuments.Count + (orphans.Count > 0 ? 1 : 0) == 1 ? "Salva" : "Salva tutto",
            SecondaryButtonText = "Non salvare",
            CloseButtonText = "Annulla",
            DefaultButton = ContentDialogButton.Primary,
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            return await ViewModel.SaveAllAsync() && ViewModel.DirtyDocuments.Count == 0 && await ViewModel.SaveOrphanCombatChangesAsync();
        }

        if (result == ContentDialogResult.Secondary)
        {
            ViewModel.DiscardOrphanCombatChanges();
            return true;
        }

        return false;
    }

    private async Task<bool> ConfirmCloseDocumentAsync(DocumentTabViewModel document)
    {
        if (!document.IsDirty)
        {
            return true;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Modifiche non salvate",
            Content = $"Salvare le modifiche a {document.DisplayName} prima di chiudere la tab?",
            PrimaryButtonText = "Salva",
            SecondaryButtonText = "Non salvare",
            CloseButtonText = "Annulla",
            DefaultButton = ContentDialogButton.Primary,
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            var saveResult = await ViewModel.SaveDocumentAsync(document);
            return saveResult?.IsSuccess == true && !document.IsDirty;
        }

        return result == ContentDialogResult.Secondary;
    }

    private async void ResolvedReference_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement
            {
                DataContext: RpgMakerDatabaseInspectorFieldViewModel
                {
                    NavigationTarget: not null,
                } field,
            })
        {
            await ViewModel.NavigateToReferenceAsync(field.NavigationTarget);
        }
    }

    private void OpenLocalizationInConsole_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement
            {
                DataContext: RpgMakerDatabaseInspectorFieldViewModel
                {
                    LocalizationOrigin: not null,
                } field,
            })
        {
            ViewModel.OpenLocalizationInConsole(field.LocalizationOrigin);
        }
    }

    private void FusionAudioSourceKind_DropDownClosed(object sender, object e)
    {
        if (sender is ComboBox
            {
                SelectedIndex: >= 0,
                DataContext: FusionAudioEntryViewModel entry,
            } combo)
        {
            entry.SourceKindIndex = combo.SelectedIndex;
        }
    }

    private void FusionAudioEvent_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (sender is ListView
            {
                DataContext: FusionAudioDocumentViewModel document,
            } && e.ClickedItem is FusionAudioEntryViewModel entry)
        {
            document.SelectedEntry = entry;
        }
    }

    private void FusionAudioEvent_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListView
            {
                FocusState: FocusState.Keyboard,
                SelectedItem: FusionAudioEntryViewModel entry,
                DataContext: FusionAudioDocumentViewModel document,
            } && !ReferenceEquals(document.SelectedEntry, entry))
        {
            document.SelectedEntry = entry;
        }
    }

    private void FusionAudioIdentity_LostFocus(object sender, RoutedEventArgs e) =>
        ViewModel.ActiveFusionAudioDocument?.RefreshVisibleEntries();

    private void FusionAudioSystemSlot_DropDownClosed(object sender, object e)
    {
        if (sender is ComboBox
            {
                SelectedIndex: >= 0,
                DataContext: FusionAudioEntryViewModel entry,
            } combo)
        {
            entry.SystemSlotIndex = combo.SelectedIndex;
        }
    }

    private async void RefreshRemoteLocalization_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.RefreshRemoteLocalizationAsync();

    private async void CompareRemoteLocalization_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement
            {
                DataContext: RemoteLocalizationFileViewModel file,
            })
        {
            var comparison = await ViewModel.ComparePublishedLocalizationAsync(file);
            if (comparison is null)
            {
                return;
            }

            var dialog = new RemoteLocalizationDiffDialog(
                comparison,
                allowSynchronization: false)
            {
                XamlRoot = XamlRoot,
            };
            await dialog.ShowAsync();
        }
    }

    private async void SynchronizeRemoteLocalization_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement
            {
                DataContext: RemoteLocalizationFileViewModel file,
            })
        {
            return;
        }

        var comparison = await ViewModel.ComparePublishedLocalizationAsync(file);
        if (comparison is null)
        {
            return;
        }

        var dialog = new RemoteLocalizationDiffDialog(
            comparison,
            allowSynchronization: true)
        {
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary &&
            await ViewModel.SynchronizePublishedLocalizationAsync(file, comparison))
        {
            await ViewModel.RefreshRemoteLocalizationAsync();
        }
    }

    private void OpenRemoteLocalizationInConsole_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement
            {
                DataContext: RemoteLocalizationFileViewModel file,
            })
        {
            ViewModel.OpenRemoteLocalizationInConsole(file);
        }
    }

    private async void InitializeProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ProjectInitializationDialog(
            ViewModel.CreateInitializationDefaults(),
            ViewModel.ProjectIdGenerator)
        {
            XamlRoot = XamlRoot,
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary && dialog.Options is not null)
        {
            await ViewModel.InitializeProjectAsync(dialog.Options);
        }
    }

    private void AddCustomParameter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WeaponAdvancedEditorViewModel editor })
        {
            editor.AddCustomParameter();
        }
    }

    private async void OpenWeaponAttackSkill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WeaponAdvancedEditorViewModel editor })
        {
            await ViewModel.NavigateToReferenceAsync(
                $"rpgmaker://database/skills/{checked((int)editor.AttackSkillId)}");
        }
    }

    private void RemoveCustomParameter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WeaponCustomParameterEditorViewModel parameter })
        {
            parameter.Remove();
        }
    }

    private void AddDisassemblyResult_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WeaponAdvancedEditorViewModel editor })
        {
            editor.AddDisassemblyResult();
        }
    }

    private void RemoveDisassemblyResult_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WeaponDisassemblyResultEditorViewModel result })
        {
            result.Remove();
        }
    }

    private void ErrorInfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) =>
        ViewModel.ClearError();

    private void ProjectSafetyInfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) =>
        ViewModel.DismissProjectSafetyNotification();
}
