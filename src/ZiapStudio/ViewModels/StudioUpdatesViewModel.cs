using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ZiapStudio.Services.Updates;

namespace ZiapStudio.ViewModels;

public sealed record StudioReleaseOption(StudioBuildManifest Manifest, bool IsCurrent, int InstalledBuild, string InstalledVersion, StudioSignedManifest? SignedManifest = null)
{
    public string Title => $"{Manifest.Version} · build {Manifest.Build}";
    public string Detail => $"{(Manifest.Channel == "stable" ? "Stabile" : "Anteprima")} · {Manifest.PublishedAt.ToLocalTime():dd/MM/yyyy}" +
        (Manifest.Build == InstalledBuild && Manifest.Version == InstalledVersion ? " · Versione in uso" : IsCurrent ? " · Ultima pubblicata" : " · Versione precedente");
}

public sealed class StudioUpdatesViewModel : INotifyPropertyChanged
{
    private readonly StudioUpdateSettingsStore _store;
    private readonly IStudioBuildClient _client;
    private readonly StudioBuildDownloader _downloader;
    private readonly Func<bool> _isAuthenticated;
    private readonly string _rid;
    private readonly int _windowsBuild;
    private StudioUpdateSettings _settings;
    private CancellationTokenSource? _operation;
    private bool _initialized;
    private bool _busy;
    private bool _downloading;
    private bool _installing;
    private string _message = "Controlla le versioni quando vuoi. L'installazione rimane sempre una tua scelta.";
    private string _preferencesMessage = "";
    private DateTimeOffset? _lastChecked;
    private StudioReleaseOption? _selected;
    private double _progress;

    public StudioUpdatesViewModel(StudioUpdateSettingsStore store, IStudioBuildClient client, StudioBuildDownloader downloader,
        Func<bool> isAuthenticated, string installedVersion, int installedBuild, string rid, int windowsBuild)
    {
        _store = store; _client = client; _downloader = downloader; _isAuthenticated = isAuthenticated;
        InstalledVersion = installedVersion; InstalledBuild = installedBuild; _rid = rid; _windowsBuild = windowsBuild;
        _settings = store.Defaults;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public Func<StudioReleaseOption, string, CancellationToken, Task<bool>>? InstallRequested { get; set; }
    public bool IsInstalling => _installing;
    public bool CanInstall => !IsBusy && HasSelectedDownload && SelectedRelease?.SignedManifest is not null &&
        SelectedPackage is not null && SelectedRelease.Manifest.MinimumWindowsBuild <= _windowsBuild && InstallRequested is not null;
    public string InstallationMessage => SelectedRelease?.SignedManifest is null
        ? "Questa release supporta il download e l'installazione manuale. Per installarla qui serve una release firmata."
        : "Dopo la conferma Studio controllerà le modifiche non salvate, installerà la versione in questa cartella e si riavvierà.";
    public ObservableCollection<StudioReleaseOption> Releases { get; } = [];
    public string InstalledVersion { get; }
    public int InstalledBuild { get; }
    public string InstalledVersionLabel => $"ZIAP Studio {InstalledVersion} · build {InstalledBuild} · {_rid}";
    public bool IsAuthenticated => _isAuthenticated();
    public bool IsSignedOut => !IsAuthenticated;
    public string AuthenticationMessage => IsAuthenticated ? "Account myZenkai collegato. Download disponibili con una sessione valida." : "Accedi con myZenkai per controllare e scaricare le versioni. Le preferenze restano modificabili.";
    public bool IsBusy => _busy;
    public bool CanChangeSelection => !IsBusy;
    public bool IsDownloading => _downloading;
    public bool CanCheck => IsAuthenticated && !IsBusy;
    public bool CanDownload => CanCheck && SelectedPackage is not null && SelectedRelease!.Manifest.MinimumWindowsBuild <= _windowsBuild;
    public bool CanManageSelected => !IsBusy && SelectedRelease is not null;
    public bool HasReleases => Releases.Count > 0;
    public bool HasNoReleases => !HasReleases;
    public string Message => _message;
    public string PreferencesMessage => _preferencesMessage;
    public double DownloadProgress => _progress;
    public string ProgressLabel => $"Download in corso · {_progress:0}%";
    public string LastCheckedLabel => _lastChecked is { } time ? $"Ultimo controllo: {time.ToLocalTime():dd/MM/yyyy HH:mm}" : "Nessun controllo eseguito";
    public string DownloadDirectory => _settings.DownloadDirectory;
    public string Channel
    {
        get => _settings.Channel;
        set
        {
            if (value is not ("stable" or "preview") || value == Channel || IsBusy) return;
            _settings = _settings with { Channel = value };
            Releases.Clear(); SelectedRelease = null;
            _message = "Canale cambiato. Premi Controlla versioni per vedere le release disponibili.";
            Refresh(); _ = SavePreferencesAsync();
        }
    }
    public bool CheckAutomatically
    {
        get => _settings.CheckAutomatically;
        set { _settings = _settings with { CheckAutomatically = value }; Refresh(); _ = SavePreferencesAsync(); }
    }
    public bool DownloadAutomatically
    {
        get => _settings.DownloadAutomatically;
        set { _settings = _settings with { DownloadAutomatically = value }; Refresh(); _ = SavePreferencesAsync(); }
    }
    public StudioReleaseOption? SelectedRelease
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; Refresh(); }
    }
    private StudioBuildPackage? SelectedPackage => SelectedRelease?.Manifest.Packages.FirstOrDefault(p => p.Rid == _rid);
    public string SelectedDescription => SelectedRelease is null ? "Scegli una versione per leggere le novità." :
        SelectedPackage is null ? $"Questa versione non offre un pacchetto per {_rid}." :
        SelectedRelease.Manifest.MinimumWindowsBuild > _windowsBuild ? $"Questa versione richiede Windows build {SelectedRelease.Manifest.MinimumWindowsBuild} o successiva." :
        $"{SelectedPackage.Size / 1048576d:0.0} MB · Windows build {SelectedRelease.Manifest.MinimumWindowsBuild} o successiva";
    public string SelectedReleaseNotes => SelectedRelease?.Manifest.ReleaseNotes ?? "";
    public bool IsSelectedIgnored => SelectedRelease is { } selected && _settings.IgnoredBuilds.Contains(selected.Manifest.Build);
    public string IgnoreButtonLabel => IsSelectedIgnored ? "Considera di nuovo questa versione" : "Ignora questa versione nei controlli automatici";
    public string SelectedPackagePath => SelectedRelease is { } selected && SelectedPackage is { } package
        ? StudioBuildDownloader.GetPackagePath(DownloadDirectory, selected.Manifest, package) : "";
    public bool HasSelectedDownload => !string.IsNullOrEmpty(SelectedPackagePath) && File.Exists(SelectedPackagePath);
    public bool CanRemoveDownload => !IsBusy && HasSelectedDownload;
    public bool HasNewVersion => Releases.Any(r => r.IsCurrent && r.Manifest.Build > InstalledBuild && !_settings.IgnoredBuilds.Contains(r.Manifest.Build));

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _settings = await _store.LoadAsync(); _initialized = true; Refresh();
        await CheckAsync(automatic: true);
    }

    public async Task AuthenticationChangedAsync()
    {
        if (!IsAuthenticated)
        {
            _operation?.Cancel(); Releases.Clear(); SelectedRelease = null;
            _message = "Accedi con myZenkai per accedere alle versioni disponibili.";
        }
        Refresh();
        if (_initialized && IsAuthenticated) await CheckAsync(automatic: true);
    }

    public async Task CheckAsync(bool automatic = false)
    {
        if (IsBusy || !IsAuthenticated || automatic && !CheckAutomatically) return;
        _operation = new CancellationTokenSource(); var cancellation = _operation;
        _busy = true; _message = "Controllo delle versioni disponibili…"; Refresh();
        StudioReleaseOption? automaticDownload = null;
        try
        {
            var catalog = await _client.GetCatalogAsync(Channel, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            Releases.Clear();
            foreach (var release in catalog.Releases.OrderByDescending(r => r.Manifest.Build))
                Releases.Add(new(release.Manifest, release.IsCurrent, InstalledBuild, InstalledVersion, release.SignedManifest));
            SelectedRelease = Releases.FirstOrDefault(r => r.IsCurrent) ?? Releases.FirstOrDefault();
            _lastChecked = DateTimeOffset.Now;
            _message = Releases.Count == 0 ? "Nessuna versione disponibile in questo canale." : HasNewVersion
                ? "È disponibile una nuova versione. Puoi scaricarla, ignorarla o continuare con quella in uso."
                : "Catalogo aggiornato. Puoi scaricare qualsiasi versione compatibile disponibile.";
            if (DownloadAutomatically && HasNewVersion && SelectedRelease is { IsCurrent: true } current && CanDownloadAfterCheck(current))
                automaticDownload = current;
        }
        catch (OperationCanceledException) { _message = "Controllo annullato."; }
        catch (Exception e) when (IsExpected(e)) { _message = FriendlyError(e); }
        finally { _busy = false; _operation = null; cancellation.Dispose(); Refresh(); }
        if (automaticDownload is not null && IsAuthenticated && DownloadAutomatically)
            await DownloadSelectedAsync();
    }

    private bool CanDownloadAfterCheck(StudioReleaseOption option) => option.Manifest.MinimumWindowsBuild <= _windowsBuild && option.Manifest.Packages.Any(p => p.Rid == _rid);

    public async Task DownloadSelectedAsync()
    {
        if (!CanDownload || SelectedRelease is not { } selected || SelectedPackage is not { } package) return;
        _operation = new CancellationTokenSource(); var cancellation = _operation;
        _busy = true; _downloading = true; _progress = 0;
        _message = $"Download di ZIAP Studio {selected.Manifest.Version}…"; Refresh();
        try
        {
            await _downloader.DownloadAsync(DownloadDirectory, selected.Manifest, package,
                new Progress<StudioDownloadProgress>(p => { if (_operation != cancellation) return; _progress = p.Percent; Changed(nameof(DownloadProgress)); Changed(nameof(ProgressLabel)); }), cancellation.Token);
            _message = selected.SignedManifest is null
                ? "ZIP scaricato e verificato. Questa release richiede l'estrazione manuale."
                : "ZIP scaricato e verificato. Premi Installa e riavvia quando sei pronto.";
        }
        catch (OperationCanceledException) { _message = "Download annullato. Puoi riprovare quando vuoi."; }
        catch (Exception e) when (IsExpected(e)) { _message = FriendlyError(e); }
        finally { _busy = false; _downloading = false; _operation = null; cancellation.Dispose(); Refresh(); }
    }

    public void Cancel() => _operation?.Cancel();

    public async Task InstallSelectedAsync()
    {
        if (!CanInstall || SelectedRelease is not { } selected || InstallRequested is not { } install) return;
        _operation = new CancellationTokenSource(); var cancellation = _operation;
        _busy = true; _installing = true; _message = "Preparazione dell'installazione…"; Refresh();
        try
        {
            _message = await install(selected, SelectedPackagePath, cancellation.Token)
                ? "Chiusura di Studio per completare l'aggiornamento…"
                : "Installazione rimandata. Puoi continuare a lavorare e riprovare quando vuoi.";
        }
        catch (OperationCanceledException) { _message = "Installazione annullata. Studio rimane aperto."; }
        catch (Exception e) when (IsExpected(e)) { _message = e is StudioUpdateException ? e.Message : "Installazione non riuscita: " + e.Message; }
        finally { _busy = false; _installing = false; _operation = null; cancellation.Dispose(); Refresh(); }
    }

    public async Task SetDownloadDirectoryAsync(string directory)
    {
        if (IsBusy || !Path.IsPathFullyQualified(directory)) return;
        _settings = _settings with { DownloadDirectory = Path.GetFullPath(directory) };
        Refresh(); await SavePreferencesAsync();
    }

    public async Task ToggleIgnoredAsync()
    {
        if (!CanManageSelected) return;
        var ignored = _settings.IgnoredBuilds.ToHashSet();
        if (!ignored.Add(SelectedRelease!.Manifest.Build)) ignored.Remove(SelectedRelease.Manifest.Build);
        _settings = _settings with { IgnoredBuilds = ignored.OrderDescending().Take(500).ToArray() };
        Refresh(); await SavePreferencesAsync();
    }

    public void RemoveSelectedDownload()
    {
        if (!CanRemoveDownload) return;
        try { File.Delete(SelectedPackagePath); _message = "Download rimosso. Puoi scaricare nuovamente questa versione."; }
        catch (Exception e) when (IsExpected(e)) { _message = FriendlyError(e); }
        Refresh();
    }

    private async Task SavePreferencesAsync()
    {
        if (!_initialized) return;
        var snapshot = _settings;
        try { await _store.SaveAsync(snapshot); _preferencesMessage = "Preferenze salvate su questo dispositivo."; }
        catch (Exception e) when (IsExpected(e)) { _preferencesMessage = "Impossibile salvare le preferenze: " + FriendlyError(e); }
        Changed(nameof(PreferencesMessage));
    }
    private static bool IsExpected(Exception e) => e is StudioUpdateException or HttpRequestException or IOException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception or ZiapStudio.Services.Authentication.AuthenticationException;
    private static string FriendlyError(Exception e) => e is StudioUpdateException or ZiapStudio.Services.Authentication.AuthenticationException ? e.Message :
        e is System.ComponentModel.Win32Exception ? "Impossibile leggere la sessione protetta myZenkai. Ripeti l'accesso." :
        e is HttpRequestException ? "Connessione al servizio aggiornamenti non riuscita. Controlla la rete e riprova." :
        e is JsonException ? "Il servizio aggiornamenti ha restituito dati non validi." : "Impossibile accedere alla cartella dei download. Scegli un'altra cartella e riprova.";
    private void Refresh() => Changed("");
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
