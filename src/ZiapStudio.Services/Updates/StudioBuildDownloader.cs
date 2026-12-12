using System.Security.Cryptography;

namespace ZiapStudio.Services.Updates;

public sealed class StudioBuildDownloader(HttpClient http, IStudioBuildClient client)
{
    public static string GetPackagePath(string directory, StudioBuildManifest release, StudioBuildPackage package)
    {
        release.Validate();
        if (!release.Packages.Contains(package)) throw new StudioUpdateException("Il pacchetto non appartiene alla versione selezionata.");
        return Path.Combine(Path.GetFullPath(directory), release.Build.ToString(System.Globalization.CultureInfo.InvariantCulture), package.Rid, package.FileName);
    }

    public async Task<string> DownloadAsync(string directory, StudioBuildManifest release, StudioBuildPackage package,
        IProgress<StudioDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        var target = GetPackagePath(directory, release, package);
        var grant = await client.GetDownloadAsync(release, package, cancellationToken);
        if (!Uri.TryCreate(grant.Url, UriKind.Absolute, out var url) || !HttpStudioBuildClient.IsStorageUrl(url))
            throw new StudioUpdateException("Indirizzo di download non valido.");
        if (File.Exists(target) && new FileInfo(target).Length == package.Size)
        {
            await using var cached = File.OpenRead(target);
            if (string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(cached, cancellationToken)), package.Sha256, StringComparison.OrdinalIgnoreCase))
            { progress?.Report(new(package.Size, package.Size)); return target; }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            // Dedicated client: never send the Firebase Bearer to the signed Storage URL.
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode) throw new StudioUpdateException("Download non riuscito o autorizzazione scaduta. Riprova il download.");
            if (response.Content.Headers.ContentLength is long length && length != package.Size)
                throw new StudioUpdateException("La dimensione del download non corrisponde al manifest.");
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            var buffer = new byte[65536];
            await using (var destination = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer.Length, useAsync: true))
            {
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > package.Size) throw new StudioUpdateException("Il pacchetto scaricato supera la dimensione prevista.");
                    hash.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    progress?.Report(new(total, package.Size));
                }
                await destination.FlushAsync(cancellationToken);
            }
            if (total != package.Size || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), package.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new StudioUpdateException("Verifica del pacchetto fallita: il file non corrisponde al checksum pubblicato.");
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: true);
            return target;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
