using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using ZiapStudio.Core.Git;

namespace ZiapStudio.Services.Git;

/// <summary>Trasforma l'avanzamento grezzo di libgit2 in testo leggibile: percentuale, peso, velocità, tempo.</summary>
public sealed class GitCloneProgressModel : INotifyPropertyChanged
{
    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");
    private static readonly TimeSpan SpeedWindow = TimeSpan.FromSeconds(4);
    private const double MinimumFractionForEstimate = 0.05;
    private readonly List<(TimeSpan At, long Bytes)> _samples = [];
    private string _title = "Connessione a GitHub…";
    private double _percent;
    private bool _isIndeterminate = true;
    private string _percentText = string.Empty;
    private string _sizeText = string.Empty;
    private string _speedText = string.Empty;
    private string _etaText = string.Empty;
    private bool _canCancel = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title => _title;

    public double Percent => _percent;

    public bool IsIndeterminate => _isIndeterminate;

    public string PercentText => _percentText;

    public string SizeText => _sizeText;

    public string SpeedText => _speedText;

    public string EtaText => _etaText;

    public bool CanCancel => _canCancel;

    /// <param name="elapsed">Tempo monotono dall'inizio del download (serve a calcolare la velocità).</param>
    public void Apply(GitTransferProgress progress, TimeSpan elapsed)
    {
        if (progress.Phase == GitTransferPhase.CheckingOut)
        {
            ApplyCheckout(progress);
            return;
        }

        _canCancel = true;
        if (progress.TotalObjects <= 0)
        {
            Set(ref _title, "Connessione a GitHub…", nameof(Title));
            Set(ref _isIndeterminate, true, nameof(IsIndeterminate));
            return;
        }

        var fraction = Math.Clamp((double)progress.ReceivedObjects / progress.TotalObjects, 0, 1);
        Set(ref _isIndeterminate, false, nameof(IsIndeterminate));
        Set(ref _percent, fraction * 100, nameof(Percent));
        Set(ref _percentText, $"{fraction:P0}".Replace(" ", string.Empty), nameof(PercentText));

        var speed = UpdateSpeed(progress.ReceivedBytes, elapsed);
        var finished = progress.ReceivedObjects >= progress.TotalObjects;
        Set(ref _title, finished ? "Verifica dei dati scaricati…" : "Download in corso", nameof(Title));

        if (fraction >= MinimumFractionForEstimate && progress.ReceivedBytes > 0)
        {
            var estimatedTotal = progress.ReceivedBytes / fraction;
            Set(ref _sizeText, $"{FormatBytes(progress.ReceivedBytes)} di circa {FormatBytes((long)estimatedTotal)}", nameof(SizeText));
            Set(ref _etaText, speed > 0 && !finished
                ? "Tempo rimasto: circa " + FormatDuration(TimeSpan.FromSeconds((estimatedTotal - progress.ReceivedBytes) / speed))
                : string.Empty, nameof(EtaText));
        }
        else
        {
            Set(ref _sizeText, $"{FormatBytes(progress.ReceivedBytes)} scaricati", nameof(SizeText));
            Set(ref _etaText, "Stima del tempo in corso…", nameof(EtaText));
        }

        Set(ref _speedText, speed > 0 ? $"{FormatBytes((long)speed)}/s" : string.Empty, nameof(SpeedText));
    }

    private void ApplyCheckout(GitTransferProgress progress)
    {
        _canCancel = false;
        OnPropertyChanged(nameof(CanCancel));
        var fraction = progress.TotalFiles > 0
            ? Math.Clamp((double)progress.CompletedFiles / progress.TotalFiles, 0, 1)
            : 0;
        Set(ref _title, "Estrazione dei file del progetto", nameof(Title));
        Set(ref _isIndeterminate, progress.TotalFiles <= 0, nameof(IsIndeterminate));
        Set(ref _percent, fraction * 100, nameof(Percent));
        Set(ref _percentText, $"{fraction:P0}".Replace(" ", string.Empty), nameof(PercentText));
        Set(ref _sizeText, $"{progress.CompletedFiles.ToString("N0", Italian)} di {progress.TotalFiles.ToString("N0", Italian)} file", nameof(SizeText));
        Set(ref _speedText, string.Empty, nameof(SpeedText));
        Set(ref _etaText, "Quasi finito: non chiudere l'app.", nameof(EtaText));
    }

    /// <summary>Byte al secondo su una finestra mobile: la media istantanea sarebbe troppo ballerina.</summary>
    private double UpdateSpeed(long receivedBytes, TimeSpan elapsed)
    {
        _samples.Add((elapsed, receivedBytes));
        // Si tiene come base il campione più recente che sta ancora a inizio finestra o prima.
        while (_samples.Count > 1 && elapsed - _samples[1].At >= SpeedWindow)
        {
            _samples.RemoveAt(0);
        }

        var oldest = _samples[0];
        var seconds = (elapsed - oldest.At).TotalSeconds;
        return seconds >= 0.5 ? Math.Max(0, (receivedBytes - oldest.Bytes) / seconds) : 0;
    }

    public static string FormatBytes(long bytes)
    {
        const double MB = 1024d * 1024;
        const double GB = MB * 1024;
        return bytes >= GB
            ? (bytes / GB).ToString("0.00", Italian) + " GB"
            : bytes >= MB
                ? (bytes / MB).ToString("0.0", Italian) + " MB"
                : Math.Max(1, bytes / 1024).ToString("N0", Italian) + " KB";
    }

    public static string FormatDuration(TimeSpan time)
    {
        var seconds = (int)Math.Ceiling(time.TotalSeconds);
        return seconds switch
        {
            < 60 => $"{Math.Max(seconds, 1)} s",
            < 3600 => $"{seconds / 60} min {seconds % 60} s",
            _ => $"{seconds / 3600} h {seconds % 3600 / 60} min",
        };
    }

    private void Set<T>(ref T field, T value, string name)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            OnPropertyChanged(name);
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
