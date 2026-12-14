using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace ZiapStudio.Services.Updates;

public static class StudioUpdateFiles
{
    public const string InventoryName = "ziap-installed-files.json";
    public const string CapabilitiesName = "ziap-update-capabilities.json";
    public const string StateDirectoryName = ".ziap-update";
    public const string UpdaterVersion = "1.0.0";

    public static string Relative(string value)
    {
        var normalized = value.Replace('\\', '/');
        var segments = normalized.Split('/');
        if (normalized.Length is 0 or > 1024 || Path.IsPathRooted(normalized) || segments.Any(s =>
                s.Length is 0 or > 255 || s is "." or ".." || s.EndsWith('.') || s.EndsWith(' ') ||
                s.Any(c => c < 32 || "<>:\"|?*".Contains(c)) ||
                Regex.IsMatch(s, @"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) ||
            segments[0].Equals(StateDirectoryName, StringComparison.OrdinalIgnoreCase))
            throw new StudioUpdateException("Percorso non sicuro nel pacchetto o nel registro di aggiornamento.");
        return normalized;
    }

    public static string Under(string root, string relative)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var path = Path.GetFullPath(Path.Combine(fullRoot, Relative(relative).Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new StudioUpdateException("Un file dell'aggiornamento esce dalla cartella prevista.");
        RejectLinks(path);
        return path;
    }

    public static void RejectLinks(string path)
    {
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new StudioUpdateException("L'aggiornamento non può attraversare collegamenti simbolici o junction.");
        }
    }

    public static string InstallationKey(string directory) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).ToUpperInvariant())));

    public static string LockPath(string directory)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zenkaiverse", "ZIAP Studio", "installation-locks");
        Directory.CreateDirectory(root);
        return Path.Combine(root, InstallationKey(directory) + ".lock");
    }

    public static FileStream OpenApplicationLease(string directory) => new(LockPath(directory), FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);

    public static async Task<FileStream> OpenUpdateLeaseAsync(string directory, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return new FileStream(LockPath(directory), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (DateTime.UtcNow < until) { await Task.Delay(250, cancellationToken); }
        }
    }

    public static void WriteJson<T>(string path, T value, JsonTypeInfo<T> type)
    {
        var temporary = path + ".tmp";
        RejectLinks(path);
        RejectLinks(temporary);
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(stream, value, type);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }

    public static void CopyDurable(string source, string destination)
    {
        RejectLinks(source);
        RejectLinks(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough);
        input.CopyTo(output);
        output.Flush(flushToDisk: true);
    }
}
