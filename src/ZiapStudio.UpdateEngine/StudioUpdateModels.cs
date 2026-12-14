using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ZiapStudio.Services.Updates;

public sealed record StudioBuildPackage
{
    public string Rid { get; init; } = "";
    public string Format { get; init; } = "";
    public string FileName { get; init; } = "";
    public long Size { get; init; }
    public string Sha256 { get; init; } = "";
    public string ArchiveRoot { get; init; } = "";
}

public sealed record StudioBuildManifest
{
    public int SchemaVersion { get; init; }
    public string AppId { get; init; } = "";
    public string Channel { get; init; } = "";
    public string Version { get; init; } = "";
    public int Build { get; init; }
    public DateTimeOffset PublishedAt { get; init; }
    public string ReleaseNotes { get; init; } = "";
    public int MinimumWindowsBuild { get; init; }
    public string MinimumUpdaterVersion { get; init; } = "";
    public StudioBuildPackage[] Packages { get; init; } = [];

    public static bool IsSemVer(string value) => Regex.IsMatch(value,
        @"\A(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-(0|[1-9]\d*|\d*[A-Za-z-][\dA-Za-z-]*)(\.(0|[1-9]\d*|\d*[A-Za-z-][\dA-Za-z-]*))*)?(\+[\dA-Za-z-]+(\.[\dA-Za-z-]+)*)?\z",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public void Validate()
    {
        if (string.IsNullOrEmpty(Version) || string.IsNullOrEmpty(MinimumUpdaterVersion) || Packages is null || Packages.Any(p =>
            p is null || p.Rid is null || p.Format is null || p.FileName is null || p.Sha256 is null || p.ArchiveRoot is null))
            throw new StudioUpdateException("Il manifest contiene metadati incompleti.");
        if (SchemaVersion != 1 || AppId != "ziap-studio" || Channel is not ("stable" or "preview") ||
            Version.Length > 128 || MinimumUpdaterVersion.Length > 128 || !IsSemVer(Version) || !IsSemVer(MinimumUpdaterVersion) ||
            Build < 1 || PublishedAt == default || PublishedAt.Offset != TimeSpan.Zero ||
            MinimumWindowsBuild < 19041 || string.IsNullOrWhiteSpace(ReleaseNotes) || ReleaseNotes.Length > 20000 ||
            Packages.Length is < 1 or > 3 || Packages.Select(p => p.Rid).Distinct().Count() != Packages.Length ||
            Channel == "stable" && Version.Split('+')[0].Contains('-'))
            throw new StudioUpdateException("Il manifest della versione non è valido o non è supportato.");
        foreach (var package in Packages)
        {
            if (package.Rid is not ("win-x64" or "win-x86" or "win-arm64") || package.Format != "zip" ||
                package.Size is < 1 or > int.MaxValue || package.FileName.Length > 180 ||
                !Regex.IsMatch(package.FileName, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\.zip\z") ||
                !Regex.IsMatch(package.Sha256, @"\A[a-f0-9]{64}\z") || package.ArchiveRoot.Length > 180 ||
                !Regex.IsMatch(package.ArchiveRoot, @"\A([A-Za-z0-9]([A-Za-z0-9._-]*[A-Za-z0-9_-])?)?\z"))
                throw new StudioUpdateException("I metadati del pacchetto non sono validi.");
        }
    }
}

public sealed record StudioManifestSignature(int SchemaVersion, string Algorithm, string KeyId, string ManifestSha256, string Signature);
public sealed record StudioSignedManifest(string ManifestBase64, StudioManifestSignature Signature);
public sealed record StudioBuildRelease(StudioBuildManifest Manifest, bool IsCurrent, StudioSignedManifest? SignedManifest = null);
public sealed record StudioBuildCatalog(StudioBuildRelease[] Releases);
public sealed record StudioDownloadRequest(int Build, string Channel, string Rid);
public sealed record StudioDownloadGrant(int Build, string Rid, string FileName, long Size, string Sha256, string Url, DateTimeOffset ExpiresAt);
public sealed record StudioDownloadProgress(long ReceivedBytes, long TotalBytes)
{
    public double Percent => TotalBytes > 0 ? ReceivedBytes * 100d / TotalBytes : 0;
}

public sealed class StudioUpdateException(string message, Exception? inner = null) : Exception(message, inner);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(StudioBuildCatalog))]
[JsonSerializable(typeof(StudioBuildManifest))]
[JsonSerializable(typeof(StudioDownloadGrant))]
[JsonSerializable(typeof(StudioDownloadRequest))]
[JsonSerializable(typeof(StudioSignedManifest))]
[JsonSerializable(typeof(StudioUpdateJob))]
[JsonSerializable(typeof(StudioUpdateJournal))]
[JsonSerializable(typeof(StudioInstalledFiles))]
public sealed partial class StudioUpdateJsonContext : JsonSerializerContext;
