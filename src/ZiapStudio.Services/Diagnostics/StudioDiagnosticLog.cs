using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ZiapStudio.Services.Diagnostics;

/// <summary>Diagnostica locale best effort: non invia dati e non deve mai causare un altro errore.</summary>
public sealed partial class StudioDiagnosticLog
{
    private readonly object _gate = new();
    private readonly string _directory;
    private readonly string _version;
    private readonly int _build;
    private readonly Queue<string> _recent = new();
    private readonly string _sessionId = $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}-{Guid.NewGuid():N}";
    private int _firstChanceSequence;
    [ThreadStatic] private static bool _reportingFirstChance;

    public StudioDiagnosticLog(string directory, string version, int build)
    {
        _directory = Path.GetFullPath(directory);
        _version = version;
        _build = build;
        SessionPath = Path.Combine(_directory, $"session-{_sessionId}.log");
        Record($"Session.Start · Studio {version} · build {build} · {RuntimeInformation.FrameworkDescription} · {RuntimeInformation.OSDescription} · {RuntimeInformation.ProcessArchitecture}");
    }

    public string SessionPath { get; }

    public void Record(string operation)
    {
        try
        {
            var line = $"{DateTimeOffset.UtcNow:O} · thread {Environment.CurrentManagedThreadId} · {Redact(operation)}";
            lock (_gate)
            {
                _recent.Enqueue(line);
                while (_recent.Count > 32) _recent.Dequeue();
                Directory.CreateDirectory(_directory);
                File.AppendAllText(SessionPath, line + Environment.NewLine, new UTF8Encoding(false));
            }
        }
        catch { /* Il logging non cambia l'esito dell'operazione dell'applicazione. */ }
    }

    public string? WriteException(Exception exception, string source) =>
        WriteExceptionCore(exception, source, $"error-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}-{Guid.NewGuid():N}.log");

    /// <summary>Solo nelle build diagnostiche: WinRT può terminare il processo prima degli handler globali.</summary>
    public string? WriteFirstChance(Exception exception)
    {
        if (exception is not InvalidOperationException || _reportingFirstChance) return null;
        _reportingFirstChance = true;
        try
        {
            var slot = (Interlocked.Increment(ref _firstChanceSequence) - 1) & 7;
            return WriteExceptionCore(exception, "FirstChance.InvalidOperationException · può essere gestita e non causare un crash",
                $"firstchance-{_sessionId}-{slot}.log");
        }
        finally { _reportingFirstChance = false; }
    }

    private string? WriteExceptionCore(Exception exception, string source, string fileName)
    {
        try
        {
            var report = new StringBuilder();
            report.AppendLine("ZIAP Studio · rapporto di errore locale");
            report.AppendLine($"UTC: {DateTimeOffset.UtcNow:O}");
            report.AppendLine($"Versione: {_version} · build {_build}");
            report.AppendLine($"Origine: {Redact(source)}");
            report.AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription}");
            report.AppendLine($"Sistema: {RuntimeInformation.OSDescription} · {RuntimeInformation.ProcessArchitecture}");
            report.AppendLine($"HRESULT: 0x{exception.HResult:X8}");
            report.AppendLine($"Thread: {Environment.CurrentManagedThreadId}");
            report.AppendLine();
            report.AppendLine("Ultimi passaggi:");
            lock (_gate) foreach (var line in _recent) report.AppendLine(line);
            report.AppendLine();
            var detail = exception.ToString();
            if (detail.Length > 128 * 1024) detail = detail[..(128 * 1024)] + "\n[rapporto troncato]";
            report.AppendLine(Redact(detail));
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, fileName);
            File.WriteAllText(path, report.ToString(), new UTF8Encoding(false));
            Record($"Exception.Recorded · {exception.GetType().FullName} · {source}");
            return path;
        }
        catch { return null; }
    }

    internal static string Redact(string text)
    {
        var result = BearerCredential().Replace(text, "$1[redacted]");
        result = QueryCredential().Replace(result, "$1[redacted]");
        result = GitCredential().Replace(result, "[redacted]");
        return PrivateKey().Replace(result, "[private key redacted]");
    }

    [GeneratedRegex(@"(?i)(\bBearer\s+)[A-Za-z0-9._~+/-]+=*", RegexOptions.CultureInvariant, 100)]
    private static partial Regex BearerCredential();

    [GeneratedRegex(@"(?i)((?:[?&]|\b)(?:access_token|refresh_token|id_token|token|key|api_key|signature|x-goog-signature)\s*[=:]\s*)[^\s&\""'<>]+", RegexOptions.CultureInvariant, 100)]
    private static partial Regex QueryCredential();

    [GeneratedRegex(@"\b(?:gh[pousr]_[A-Za-z0-9_]+|github_pat_[A-Za-z0-9_]+)\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex GitCredential();

    [GeneratedRegex(@"-----BEGIN (?:RSA |EC |ENCRYPTED )?PRIVATE KEY-----[\s\S]*?-----END (?:RSA |EC |ENCRYPTED )?PRIVATE KEY-----", RegexOptions.CultureInvariant, 100)]
    private static partial Regex PrivateKey();
}

public static class StudioDiagnostics
{
    private static StudioDiagnosticLog? _log;

    public static string LogDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Zenkaiverse", "ZIAP Studio", "logs");

    public static void Initialize(string version, int build)
    {
        try { Interlocked.CompareExchange(ref _log, new StudioDiagnosticLog(LogDirectory, version, build), null); }
        catch { /* Anche una cartella non accessibile deve lasciare avviare l'app. */ }
    }

    public static void Record(string operation) => _log?.Record(operation);

    public static string? WriteException(Exception exception, string source) => _log?.WriteException(exception, source);

    public static void RecordFirstChance(Exception exception) => _log?.WriteFirstChance(exception);
}
