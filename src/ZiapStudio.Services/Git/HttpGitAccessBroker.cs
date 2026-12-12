using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Authentication;

namespace ZiapStudio.Services.Git;

/// <summary>
/// Chiede al backend myZenkai un token GitHub a breve scadenza.
/// Il backend verifica identità, ruolo e certificazione del dev, poi emette un
/// installation token di una GitHub App limitato a repository e permessi richiesti.
/// Contratto: POST {endpoint} con Bearer ID token, body {repository, access}.
/// </summary>
public sealed class HttpGitAccessBroker : IGitAccessBroker
{
    private static readonly TimeSpan CacheMargin = TimeSpan.FromMinutes(5);
    private readonly HttpClient _httpClient;
    private readonly Uri _endpoint;
    private readonly IIdTokenProvider _idTokenProvider;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<(string, GitAccessLevel), GitAccessGrant> _cache = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public HttpGitAccessBroker(
        HttpClient httpClient,
        Uri endpoint,
        IIdTokenProvider idTokenProvider,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(idTokenProvider);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("Il broker Git richiede un endpoint HTTPS.", nameof(endpoint));
        }

        _httpClient = httpClient;
        _endpoint = endpoint;
        _idTokenProvider = idTokenProvider;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public async Task<GitAccessGrant> RequestAccessAsync(
        string repository,
        GitAccessLevel level,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(repository) || repository.Count(c => c == '/') != 1)
        {
            throw new ArgumentException("Repository atteso nel formato owner/nome.", nameof(repository));
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            // Un grant Write copre anche una richiesta Read.
            foreach (var candidate in new[] { level, GitAccessLevel.Write })
            {
                if (_cache.TryGetValue((repository, candidate), out var cached) &&
                    !cached.IsExpired(_clock(), CacheMargin))
                {
                    return cached;
                }
            }

            var idToken = await _idTokenProvider.GetValidIdTokenAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(idToken))
            {
                throw new GitAccessDeniedException("Accedi con myZenkai per usare Git.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
            {
                Content = JsonContent.Create(new BrokerRequest(repository, level == GitAccessLevel.Write ? "write" : "read")),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", idToken);

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new GitAccessDeniedException(
                    "Il tuo account myZenkai non ha i permessi Git richiesti per questo repository.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new GitAccessDeniedException(
                    $"Il broker Git ha risposto con stato {(int)response.StatusCode}.");
            }

            BrokerResponse? body;
            try
            {
                body = await response.Content.ReadFromJsonAsync<BrokerResponse>(cancellationToken);
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or NotSupportedException)
            {
                // Pagina di errore HTML, risposta troncata o vuota: mai un'eccezione grezza fino all'interfaccia.
                throw new GitAccessDeniedException("Il broker Git ha restituito una risposta non valida.", exception);
            }

            if (body is null || string.IsNullOrWhiteSpace(body.Token) || body.ExpiresAt <= _clock())
            {
                throw new GitAccessDeniedException("Il broker Git ha restituito una risposta non valida.");
            }

            var grant = new GitAccessGrant(body.Token, body.ExpiresAt, repository, level);
            _cache[(repository, level)] = grant;
            return grant;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Dimentica i token in memoria (da chiamare al logout).</summary>
    public void Clear()
    {
        _gate.Wait();
        try { _cache.Clear(); }
        finally { _gate.Release(); }
    }

    private sealed record BrokerRequest(
        [property: JsonPropertyName("repository")] string Repository,
        [property: JsonPropertyName("access")] string Access);

    private sealed record BrokerResponse(
        [property: JsonPropertyName("token")] string? Token,
        [property: JsonPropertyName("expiresAt")] DateTimeOffset ExpiresAt);
}
