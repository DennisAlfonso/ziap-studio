using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ZiapStudio.Services.Authentication;

namespace ZiapStudio.Services.Updates;

public interface IStudioBuildClient
{
    Task<StudioBuildCatalog> GetCatalogAsync(string channel, CancellationToken cancellationToken);
    Task<StudioDownloadGrant> GetDownloadAsync(StudioBuildManifest release, StudioBuildPackage package, CancellationToken cancellationToken);
}

public sealed class HttpStudioBuildClient(HttpClient http, Uri catalogEndpoint, Uri downloadEndpoint, IIdTokenProvider tokens) : IStudioBuildClient
{
    public async Task<StudioBuildCatalog> GetCatalogAsync(string channel, CancellationToken cancellationToken)
    {
        if (channel is not ("stable" or "preview")) throw new ArgumentException("Canale non valido.", nameof(channel));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(catalogEndpoint + "?channel=" + channel));
        using var response = await SendAsync(request, cancellationToken);
        var catalog = JsonSerializer.Deserialize(await ReadSmallResponseAsync(response, cancellationToken), StudioUpdateJsonContext.Default.StudioBuildCatalog)
            ?? throw new StudioUpdateException("Il catalogo delle versioni è vuoto.");
        if (catalog.Releases is null || catalog.Releases.Length > 51) throw new StudioUpdateException("Catalogo delle versioni non valido.");
        foreach (var release in catalog.Releases)
        {
            if (release?.Manifest is null) throw new StudioUpdateException("Versione priva di manifest.");
            release.Manifest.Validate();
            if (release.SignedManifest is not null) StudioReleaseTrust.Default.Verify(release.SignedManifest, release.Manifest);
            if (release.Manifest.Channel != channel) throw new StudioUpdateException("Il catalogo contiene una versione di un altro canale.");
        }
        if (catalog.Releases.Select(r => r.Manifest.Build).Distinct().Count() != catalog.Releases.Length || catalog.Releases.Count(r => r.IsCurrent) > 1)
            throw new StudioUpdateException("Il catalogo contiene versioni duplicate.");
        return catalog;
    }

    public async Task<StudioDownloadGrant> GetDownloadAsync(StudioBuildManifest release, StudioBuildPackage package, CancellationToken cancellationToken)
    {
        release.Validate();
        using var request = new HttpRequestMessage(HttpMethod.Post, downloadEndpoint)
        {
            Content = JsonContent.Create(new StudioDownloadRequest(release.Build, release.Channel, package.Rid), StudioUpdateJsonContext.Default.StudioDownloadRequest),
        };
        using var response = await SendAsync(request, cancellationToken);
        var grant = JsonSerializer.Deserialize(await ReadSmallResponseAsync(response, cancellationToken), StudioUpdateJsonContext.Default.StudioDownloadGrant);
        if (grant is null || grant.Build != release.Build || grant.Rid != package.Rid || grant.FileName != package.FileName ||
            grant.Size != package.Size || grant.Sha256 != package.Sha256 || grant.ExpiresAt <= DateTimeOffset.UtcNow ||
            !Uri.TryCreate(grant.Url, UriKind.Absolute, out var url) || !IsStorageUrl(url))
            throw new StudioUpdateException("L'autorizzazione al download non corrisponde alla versione selezionata. Controlla di nuovo le versioni.");
        return grant;
    }

    internal static bool IsStorageUrl(Uri url) => url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort &&
        string.IsNullOrEmpty(url.UserInfo) && (url.Host == "storage.googleapis.com" || url.Host.EndsWith(".storage.googleapis.com", StringComparison.OrdinalIgnoreCase));

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.Scheme != Uri.UriSchemeHttps) throw new StudioUpdateException("Il servizio aggiornamenti richiede HTTPS.");
        var token = await tokens.GetValidIdTokenAsync(cancellationToken);
        if (string.IsNullOrEmpty(token)) throw new StudioUpdateException("Accedi con myZenkai per controllare e scaricare le versioni.");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw new StudioUpdateException(status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "La sessione myZenkai non è più autorizzata. Accedi nuovamente.",
            HttpStatusCode.NotFound => "Il servizio aggiornamenti o la versione richiesta non è ancora disponibile.",
            _ => $"Il servizio aggiornamenti ha risposto con stato {(int)status}. Riprova più tardi.",
        });
    }

    private static async Task<byte[]> ReadSmallResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        const int limit = 20 * 1024 * 1024; // 51 manifests plus their exact signed bytes (base64).
        if (response.Content.Headers.ContentLength > limit) throw new StudioUpdateException("Risposta del servizio aggiornamenti troppo grande.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var memory = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (memory.Length + read > limit) throw new StudioUpdateException("Risposta del servizio aggiornamenti troppo grande.");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }
}
