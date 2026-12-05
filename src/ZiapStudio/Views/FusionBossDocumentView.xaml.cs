using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Dialogs;
using ZiapStudio.Services.Fusion.Bosses;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>
/// Workspace Fusion Boss Battle. Questa vista tiene insieme ciò che vale per tutto lo
/// scontro (scelta dello scontro, stato di salute, modifica, salvataggio, prova in gioco,
/// navigazione tra sezioni); il contenuto vive nelle sezioni, una per compito.
/// </summary>
public sealed partial class FusionBossDocumentView : UserControl
{
    private readonly FusionArenaPlaytestService _arenaPlaytestService = new();
    private FusionBossDocumentViewModel? _subscribed;
    private FusionBossDocumentViewModel? _tracesLoadedFor;
    private DispatcherQueueTimer? _infoBarTimer;
    private bool _syncingSection;
    private bool _isLaunching;

    public FusionBossDocumentView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) =>
        {
            ViewModel = args.NewValue as FusionBossDocumentViewModel;
            Subscribe();
            Bindings.Update();
            SyncSectionSelector();
            LoadRuntimeTracesOnce();
        };
        Loaded += (_, _) =>
        {
            Subscribe();
            SyncSectionSelector();
            LoadRuntimeTracesOnce();
        };
        Unloaded += (_, _) => Unsubscribe();
    }

    public FusionBossDocumentViewModel? ViewModel { get; private set; }

    private void Subscribe()
    {
        if (ReferenceEquals(_subscribed, ViewModel))
        {
            return;
        }
        Unsubscribe();
        _subscribed = ViewModel;
        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void Unsubscribe()
    {
        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged -= ViewModel_PropertyChanged;
        }
        _subscribed = null;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(FusionBossDocumentViewModel.ActiveSection))
        {
            SyncSectionSelector();
        }
    }

    /// <summary>Le prove registrate si leggono una volta per documento, all'apertura.</summary>
    private void LoadRuntimeTracesOnce()
    {
        if (ViewModel is null || !IsLoaded || ReferenceEquals(_tracesLoadedFor, ViewModel))
        {
            return;
        }
        _tracesLoadedFor = ViewModel;
        _ = ViewModel.ReloadRuntimeTracesAsync();
    }

    // ---- Sezioni ---------------------------------------------------------------------------

    private void SyncSectionSelector()
    {
        if (ViewModel is null)
        {
            return;
        }
        if (ViewModel.ActiveSection == FusionBossSection.Arena)
        {
            // L'anteprima WebView2 è costosa: si crea alla prima visita dell'Arena e resta viva.
            _ = ArenaSection ?? FindName(nameof(ArenaSection));
        }
        _syncingSection = true;
        try
        {
            SectionSelector.SelectedItem = ViewModel.ActiveSection switch
            {
                FusionBossSection.Overview => OverviewItem,
                FusionBossSection.Boss => BossItem,
                FusionBossSection.Sequences => SequencesItem,
                FusionBossSection.Arena => ArenaItem,
                FusionBossSection.Checks => ChecksItem,
                _ => AdvancedItem,
            };
        }
        finally
        {
            _syncingSection = false;
        }
    }

    private void SectionSelector_SelectionChanged(
        SelectorBar sender,
        SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncingSection || ViewModel is null)
        {
            return;
        }
        if (sender.SelectedItem?.Tag is string tag &&
            Enum.TryParse<FusionBossSection>(tag, out var section))
        {
            ViewModel.ActiveSection = section;
        }
    }

    private void SectionAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        var section = sender.Key switch
        {
            VirtualKey.Number1 => FusionBossSection.Overview,
            VirtualKey.Number2 => FusionBossSection.Boss,
            VirtualKey.Number3 => FusionBossSection.Sequences,
            VirtualKey.Number4 => FusionBossSection.Arena,
            VirtualKey.Number5 => FusionBossSection.Checks,
            _ => FusionBossSection.Advanced,
        };
        ViewModel?.ShowSection(section);
        args.Handled = true;
    }

    // ---- Intestazione ----------------------------------------------------------------------

    private void EncounterList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (ViewModel is not null && e.ClickedItem is FusionBossEncounterViewModel encounter)
        {
            ViewModel.SelectedEncounter = encounter;
        }
        EncounterFlyout.Hide();
    }

    private void HealthChip_Click(object sender, RoutedEventArgs e) =>
        ViewModel?.ShowSection(FusionBossSection.Checks);

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            await ViewModel.SaveAsync();
        }
    }

    private void PhaseCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel is not null &&
            e.AddedItems.FirstOrDefault() is FusionBossPhaseViewModel phase &&
            !ReferenceEquals(ViewModel.SelectedPhase, phase))
        {
            ViewModel.SelectedPhase = phase;
        }
    }

    private void SequenceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel is not null &&
            e.AddedItems.FirstOrDefault() is FusionBossSequenceViewModel sequence &&
            !ReferenceEquals(ViewModel.SelectedSequence, sequence))
        {
            ViewModel.SelectedSequence = sequence;
        }
    }

    // ---- Prova in gioco --------------------------------------------------------------------

    private async void ConfigurePlaytest_Click(object sender, RoutedEventArgs e) =>
        await ShowArenaPlaytestSetupAsync(launchAfterSave: false);

    private async void Playtest_Click(object sender, RoutedEventArgs e)
    {
        var viewModel = ViewModel;
        var arena = viewModel?.SelectedArena;
        var map = viewModel?.SelectedMap;
        if (viewModel is null || arena is null || map is null || _isLaunching)
        {
            return;
        }

        try
        {
            var settings = await _arenaPlaytestService.LoadSettingsAsync(viewModel.ProjectPath);
            var profileKey = ArenaPlaytestProfileKey(arena.Id, map.Scene.MapId);
            if (!settings.Profiles.TryGetValue(profileKey, out var profile) ||
                !File.Exists(settings.RuntimeExecutable))
            {
                // Prima volta su questa arena: si chiede come far partire la prova.
                await ShowArenaPlaytestSetupAsync(launchAfterSave: true);
                return;
            }
            await LaunchArenaPlaytestAsync(settings, profile);
        }
        catch (Exception exception)
        {
            ShowPlaytestMessage(
                "La prova non è partita",
                exception.Message,
                InfoBarSeverity.Error,
                autoClose: false);
        }
    }

    private async Task ShowArenaPlaytestSetupAsync(bool launchAfterSave)
    {
        var viewModel = ViewModel;
        var arena = viewModel?.SelectedArena;
        var selectedMap = viewModel?.SelectedMap;
        if (viewModel is null || arena is null || selectedMap is null)
        {
            ShowPlaytestMessage(
                "Scegli arena e mappa",
                "Servono un'arena e una mappa per configurare la prova.",
                InfoBarSeverity.Warning,
                autoClose: true);
            return;
        }

        try
        {
            var settings = await _arenaPlaytestService.LoadSettingsAsync(viewModel.ProjectPath);
            var profileKey = ArenaPlaytestProfileKey(arena.Id, selectedMap.Scene.MapId);
            settings.Profiles.TryGetValue(profileKey, out var profile);
            var runtimes = _arenaPlaytestService.DiscoverRuntimeExecutables().ToList();
            var catalog = await _arenaPlaytestService.LoadCatalogAsync(viewModel.ProjectPath);
            if (!string.IsNullOrWhiteSpace(settings.RuntimeExecutable) &&
                !runtimes.Contains(settings.RuntimeExecutable, StringComparer.OrdinalIgnoreCase))
            {
                runtimes.Insert(0, settings.RuntimeExecutable);
            }

            var mapOptions = arena.Maps
                .Select(CreatePlaytestMapOption)
                .OrderByDescending(option => option.MapId == selectedMap.Scene.MapId)
                .ThenBy(option => option.MapId)
                .ToArray();
            var dialog = new FusionArenaPlaytestSetupDialog(
                arena.Id,
                arena.DisplayName,
                mapOptions,
                runtimes,
                catalog,
                settings,
                profile,
                launchAfterSave)
            {
                XamlRoot = XamlRoot,
            };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary ||
                dialog.Settings is null ||
                dialog.Profile is null)
            {
                return;
            }

            var savedProfileKey = ArenaPlaytestProfileKey(
                dialog.Profile.ArenaId,
                dialog.Profile.MapId);
            var profiles = new Dictionary<string, FusionArenaPlaytestProfile>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var pair in dialog.Settings.Profiles)
            {
                profiles[pair.Key] = pair.Value;
            }
            profiles[savedProfileKey] = dialog.Profile;
            var savedSettings = dialog.Settings with { Profiles = profiles };
            await _arenaPlaytestService.SaveSettingsAsync(viewModel.ProjectPath, savedSettings);
            if (launchAfterSave)
            {
                await LaunchArenaPlaytestAsync(savedSettings, dialog.Profile);
            }
            else
            {
                ShowPlaytestMessage(
                    "Opzioni salvate",
                    $"La prossima prova partirà con: {PlaytestModeText(dialog.Profile.Mode)}, mappa #{dialog.Profile.MapId:000}.",
                    InfoBarSeverity.Success,
                    autoClose: true);
            }
        }
        catch (Exception exception)
        {
            ShowPlaytestMessage(
                "Non sono riuscito a salvare le opzioni",
                exception.Message,
                InfoBarSeverity.Error,
                autoClose: false);
        }
    }

    private async Task LaunchArenaPlaytestAsync(
        FusionArenaPlaytestSettings settings,
        FusionArenaPlaytestProfile profile)
    {
        var viewModel = ViewModel ??
            throw new InvalidOperationException("Il documento Fusion Boss Battle non è più disponibile.");
        var arena = viewModel.SelectedArena ??
            throw new InvalidOperationException("Nessuna arena selezionata.");

        _isLaunching = true;
        ShowPlaytestMessage(
            "Sto avviando il gioco…",
            "RPG Maker MZ si apre direttamente su questo scontro.",
            InfoBarSeverity.Informational,
            autoClose: false);
        try
        {
            var launch = await _arenaPlaytestService.LaunchAsync(
                viewModel.ProjectPath,
                arena.EncounterId,
                settings,
                profile);
            ShowPlaytestMessage(
                "La prova è partita",
                $"Il gioco è aperto in modalità «{PlaytestModeText(profile.Mode)}» (processo {launch.ProcessId}). " +
                "Quando finisci, aggiorna le prove registrate nella sezione Arena per confrontarle.",
                InfoBarSeverity.Success,
                autoClose: true);
        }
        finally
        {
            _isLaunching = false;
        }
    }

    private void ShowPlaytestMessage(
        string title,
        string message,
        InfoBarSeverity severity,
        bool autoClose)
    {
        PlaytestInfoBar.Title = title;
        PlaytestInfoBar.Message = message;
        PlaytestInfoBar.Severity = severity;
        PlaytestInfoBar.IsOpen = true;
        ViewModel?.SetPlaytestStatus($"{title}. {message}", severity == InfoBarSeverity.Error);

        _infoBarTimer?.Stop();
        if (!autoClose)
        {
            return;
        }
        _infoBarTimer ??= DispatcherQueue.CreateTimer();
        _infoBarTimer.Interval = TimeSpan.FromSeconds(10);
        _infoBarTimer.IsRepeating = false;
        _infoBarTimer.Tick -= InfoBarTimer_Tick;
        _infoBarTimer.Tick += InfoBarTimer_Tick;
        _infoBarTimer.Start();
    }

    private void InfoBarTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        PlaytestInfoBar.IsOpen = false;
    }

    private static FusionArenaPlaytestMapOption CreatePlaytestMapOption(
        FusionBossMapSceneViewModel mapViewModel)
    {
        var map = mapViewModel.Scene;
        var bossSpawn = map.Markers.FirstOrDefault(marker =>
            marker.Kind == FusionBossMapMarkerKind.Anchor &&
            marker.Id.Equals("bossSpawn", StringComparison.OrdinalIgnoreCase));
        var suggestedX = bossSpawn is null
            ? Math.Max(0, map.Width / 2)
            : (int)Math.Round(bossSpawn.X);
        var suggestedY = bossSpawn is null
            ? Math.Max(0, map.Height / 2)
            : (int)Math.Round(bossSpawn.Y) + 8;
        suggestedX = Math.Clamp(suggestedX, 0, Math.Max(0, map.Width - 1));
        suggestedY = Math.Clamp(suggestedY, 0, Math.Max(0, map.Height - 1));
        return new FusionArenaPlaytestMapOption(
            map.MapId,
            mapViewModel.DisplayName,
            map.Width,
            map.Height,
            suggestedX,
            suggestedY);
    }

    private static string ArenaPlaytestProfileKey(string arenaId, int mapId) =>
        $"{arenaId}@{mapId}";

    private static string PlaytestModeText(FusionArenaPlaytestLaunchMode mode) => mode switch
    {
        FusionArenaPlaytestLaunchMode.Direct => "battaglia diretta",
        FusionArenaPlaytestLaunchMode.Narrative => "ingresso narrativo",
        FusionArenaPlaytestLaunchMode.MapOnly => "sola mappa",
        _ => mode.ToString(),
    };
}
