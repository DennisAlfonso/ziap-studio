using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ZiapStudio.Dialogs;
using ZiapStudio.Platform;
using ZiapStudio.Services.Diagnostics;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Views;

/// <summary>Scheda Git del progetto. Le regole stanno in <see cref="GitPanelModel"/>; qui conferme e Windows.</summary>
public sealed partial class GitDocumentView : UserControl
{
    private bool _dialogOpen;

    public GitDocumentView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => SetModel(args.NewValue as GitPanelModel);
        Loaded += async (_, _) =>
        {
            SetModel(DataContext as GitPanelModel);
            if (Model is { } model) await model.RefreshQuietlyAsync();
        };
    }

    public GitPanelModel? Model { get; private set; }

    /// <summary>Apre il file in Studio se esiste un editor adatto; false per lasciarlo a Windows.</summary>
    public Func<string, Task<bool>>? OpenInStudio { get; set; }

    /// <summary>Seleziona il file nell'albero del progetto; false se l'albero non lo contiene.</summary>
    public Func<string, Task<bool>>? RevealInProject { get; set; }

    private void SetModel(GitPanelModel? model)
    {
        if (model is null || ReferenceEquals(model, Model)) return;
        Model = model;
        Bindings.Update();
    }

    private static GitChangeRow? RowOf(object sender) => (sender as FrameworkElement)?.Tag as GitChangeRow;

    private string FullPath(GitChangeRow row) => Path.GetFullPath(Path.Combine(Model!.ProjectRoot, row.Path));

    // ---------- commit ----------

    private async void Commit_Click(SplitButton sender, SplitButtonClickEventArgs args) => await CommitAsync(Model!.CommitAsync);

    private async void CommitItem_Click(object sender, RoutedEventArgs e) => await CommitAsync(Model!.CommitAsync);

    private async void CommitPush_Click(object sender, RoutedEventArgs e) => await CommitAsync(Model!.CommitAndPushAsync);

    private async void CommitSync_Click(object sender, RoutedEventArgs e) => await CommitAsync(Model!.CommitAndSyncAsync);

    private async void CommitAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (Model?.CanCommit == true) await CommitAsync(Model.CommitAsync);
    }

    private async Task CommitAsync(Func<Task> commit)
    {
        if (Model is not { } model) return;
        if (!model.CanCommit)
        {
            MessageBox.Focus(FocusState.Programmatic);
            return;
        }

        if (model.CommitsEverything && !await ConfirmAsync("Includere tutti i file?",
                $"Non hai preparato nessun file: il commit includerà tutte le {model.Changes.Count} modifiche.", "Commit di tutto"))
            return;
        await commit();
    }

    private async void Amend_Click(object sender, RoutedEventArgs e)
    {
        if (Model is not { CanAmend: true } model) return;
        var files = model.HasStaged
            ? $" Verranno aggiunti i {model.StagedChanges.Count} file preparati."
            : model.HasChanges ? $" Verranno aggiunte tutte le {model.Changes.Count} modifiche." : string.Empty;
        var text = model.CommitMessage.Trim().Length > 0 ? " Il messaggio sarà quello che hai scritto." : " Il messaggio resta invariato.";
        if (await ConfirmAsync("Correggere l'ultimo commit?",
                $"«{model.LastCommitMessage}»{Environment.NewLine}{files}{text}", "Correggi il commit"))
            await model.AmendAsync();
    }

    private void CommitMenu_Opening(object sender, object e)
    {
        var canCommit = Model?.CanCommit == true;
        CommitItem.IsEnabled = CommitPushItem.IsEnabled = CommitSyncItem.IsEnabled = canCommit;
        AmendItem.IsEnabled = Model?.CanAmend == true;
    }

    // ---------- file ----------

    private async void Stage_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row && Model is { } model) await model.StageAsync(row);
    }

    private async void Unstage_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row && Model is { } model) await model.UnstageAsync(row);
    }

    private async void StageAll_Click(object sender, RoutedEventArgs e) => await Model!.StageAllAsync();

    private async void UnstageAll_Click(object sender, RoutedEventArgs e) => await Model!.UnstageAllAsync();

    private async void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) await DiscardAsync([row]);
    }

    private async void DiscardAll_Click(object sender, RoutedEventArgs e) =>
        await DiscardAsync(Model!.Changes.Where(r => r.CanDiscard).ToArray());

    private async Task DiscardAsync(GitChangeRow[] rows)
    {
        if (Model is not { } model || rows.Length == 0) return;
        var untracked = rows.Count(r => r.CanIgnore);
        var what = rows.Length == 1 ? rows[0].Path : $"{rows.Length} file";
        var message = $"Le modifiche non preparate a {what} andranno perse." +
            (untracked > 0 ? $" I file nuovi ({untracked}) verranno spostati nel Cestino." : string.Empty);
        if (await ConfirmAsync("Annullare le modifiche?", message, "Annulla le modifiche"))
            await model.DiscardAsync(ProjectFileShell.MoveToRecycleBin, rows);
    }

    private async void Change_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is GitChangeRow row) await ShowChangesAsync(row);
    }

    private async void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) await OpenFileAsync(row);
    }

    private Task OpenFileAsync(GitChangeRow row) => GuardAsync(async () =>
    {
        var full = FullPath(row);
        if (!File.Exists(full))
        {
            await InformAsync("File non presente", "Il file è stato cancellato. Puoi aprire la versione salvata (HEAD) dal menu del tasto destro.");
            return;
        }

        if (OpenInStudio is null || !await OpenInStudio(full)) ProjectFileShell.Open(full);
    });

    private Task ShowChangesAsync(GitChangeRow row) => GuardAsync(async () =>
    {
        var versions = await Model!.ReadVersionsAsync(row);
        await ShowDialogAsync(GitDiffDialog.Changes(row.Path,
            row.IsStaged ? "Ultimo commit" : "Prima", row.IsStaged ? "Preparato" : "Sul tuo computer", versions, XamlRoot));
    });

    private Task ShowHeadAsync(GitChangeRow row) => GuardAsync(async () =>
    {
        var content = await Model!.ReadHeadAsync(row);
        if (content is null)
        {
            await InformAsync("Nessuna versione salvata", "Questo file è nuovo: non esiste ancora in nessun commit.");
            return;
        }

        await ShowDialogAsync(GitDiffDialog.Saved(row.Path, content, XamlRoot));
    });

    private void Row_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (RowOf(sender) is not { } row || Model is not { } model) return;
        var menu = BuildRowMenu(row, model);
        var target = (FrameworkElement)sender;
        if (args.TryGetPosition(target, out var position)) menu.ShowAt(target, position);
        else menu.ShowAt(target);
        args.Handled = true;
    }

    internal MenuFlyout BuildRowMenu(GitChangeRow row, GitPanelModel model)
    {
        var menu = new MenuFlyout();

        void Add(string text, string icon, string help, Func<Task> action, bool enabled = true)
        {
            var image = new ImageIcon();
            Controls.Ionicons.SetName(image, icon);
            var item = new MenuFlyoutItem { Text = text, Icon = image, IsEnabled = enabled };
            ToolTipService.SetToolTip(item, help);
            item.Click += async (_, _) => await action();
            menu.Items.Add(item);
        }

        Add("Mostra differenze", "git-compare-outline", "Confronta riga per riga cosa è cambiato.", () => ShowChangesAsync(row));
        Add("Apri file", "open-outline", "Apre il file com'è adesso.", () => OpenFileAsync(row));
        Add("Apri versione salvata (HEAD)", "time-outline", "Mostra il file com'era nell'ultimo commit.",
            () => ShowHeadAsync(row), row.Change.Kind is not (Core.Git.GitChangeKind.Untracked or Core.Git.GitChangeKind.Added));
        menu.Items.Add(new MenuFlyoutSeparator());
        if (row.IsStaged)
        {
            Add("Togli dal commit (unstage)", "remove-outline", "Il file sul computer non cambia.", () => model.UnstageAsync(row));
        }
        else
        {
            Add("Annulla modifiche", "arrow-undo-outline", "Il file torna com'era; un file nuovo va nel Cestino.",
                () => DiscardAsync([row]), row.CanDiscard);
            Add("Prepara per il commit (stage)", "add-outline", "Mette il file nel prossimo commit.",
                () => model.StageAsync(row), row.CanStage);
        }

        Add("Aggiungi a .gitignore", "eye-off-outline", "Git non proporrà più questo file. Vale solo per i file non tracciati.",
            () => model.IgnoreAsync(row), row.CanIgnore && !row.IsStaged);
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Mostra in Esplora file", "folder-open-outline", "Apre la cartella di Windows che contiene il file.",
            () => GuardAsync(() => { ProjectFileShell.Reveal(FullPath(row)); return Task.CompletedTask; }));
        Add("Mostra nell'albero del progetto", "list-outline", "Seleziona il file nel Project Explorer di Studio.",
            () => GuardAsync(async () =>
            {
                if (RevealInProject is null || !await RevealInProject(FullPath(row)))
                    await InformAsync("File non presente nell'albero", "Il Project Explorer non elenca questo file. Usa \"Mostra in Esplora file\".");
            }));

        return menu;
    }

    // ---------- remoto e cronologia ----------

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Model!.RefreshAsync();

    private async void Fetch_Click(object sender, RoutedEventArgs e) => await Model!.FetchAsync();

    private async void Pull_Click(object sender, RoutedEventArgs e) => await Model!.PullAsync();

    private async void Push_Click(object sender, RoutedEventArgs e) => await Model!.PushAsync();

    private async void Merge_Click(object sender, RoutedEventArgs e) => await Model!.MergeAsync();

    private async void Sync_Click(object sender, RoutedEventArgs e) => await Model!.SyncAsync();

    private void Locate_Click(object sender, RoutedEventArgs e)
    {
        if (Model?.Graph.FirstOrDefault(r => r.Commit.IsHead) is not { } head) return;
        GraphList.SelectedItem = head;
        GraphList.ScrollIntoView(head, ScrollIntoViewAlignment.Leading);
    }

    private void MoreMenu_Opening(object sender, object e)
    {
        MergeItem.IsEnabled = Model?.CanMerge == true;
        SyncItem.IsEnabled = Model?.CanSync == true;
        UndoItem.IsEnabled = Model?.CanUndoLastCommit == true;
        ResetItem.IsEnabled = Model?.CanPrepareRemoteReset == true;
    }

    private async void UndoCommit_Click(object sender, RoutedEventArgs e)
    {
        if (Model is not { CanUndoLastCommit: true } model) return;
        var sha = model.LastCommitSha;
        if (await ConfirmAsync("Annullare l'ultimo commit?",
                $"Commit {sha[..7]} «{model.LastCommitMessage}».{Environment.NewLine}File e modifiche rimarranno sul computer. " +
                "Prima viene verificato che non sia già stato inviato.", "Annulla il commit"))
            await model.UndoLastCommitAsync(sha);
    }

    private async void RemoteReset_Click(object sender, RoutedEventArgs e)
    {
        if (Model is not { CanPrepareRemoteReset: true } model) return;
        await model.PrepareRemoteResetAsync();
        if (!model.HasRemoteResetPreview) return;
        if (await ConfirmAsync("Scartare i commit locali e usare la versione del server?",
                model.RemoteResetConfirmation, "Scarta i commit e usa il server"))
            await model.ApplyRemoteResetAsync();
        else
            model.CancelRemoteReset();
    }

    // ---------- finestre ----------

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        // WinUI ammette una sola finestra alla volta: le richieste sovrapposte si ignorano.
        if (_dialogOpen || XamlRoot is null) return ContentDialogResult.None;
        _dialogOpen = true;
        try
        {
            dialog.XamlRoot = XamlRoot;
            dialog.RequestedTheme = ActualTheme;
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async Task<bool> ConfirmAsync(string title, string message, string action) =>
        await ShowDialogAsync(new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer { MaxHeight = 360, Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap } },
            PrimaryButtonText = action,
            CloseButtonText = "Indietro",
            DefaultButton = ContentDialogButton.Close,
        }) == ContentDialogResult.Primary;

    private Task InformAsync(string title, string message) => ShowDialogAsync(new ContentDialog
    {
        Title = title,
        Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
        CloseButtonText = "Chiudi",
    });

    private async Task GuardAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            StudioDiagnostics.WriteException(exception, "GitDocumentView");
            await InformAsync("Operazione non riuscita", GitErrorMessages.Describe(exception));
        }
    }
}
