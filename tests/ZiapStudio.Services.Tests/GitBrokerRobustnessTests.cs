using System.Net;
using System.Text;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Authentication;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>Il broker davanti a risposte strane, rete assente, scadenze e richieste in parallelo.</summary>
public sealed class GitBrokerRobustnessTests
{
    private static readonly Uri Endpoint = new("https://example.test/git");
    private const string Repo = "zenkai/proj";
    private const string GoodBody = "{\"token\":\"ghs_SECRET\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}";

    private static (HttpGitAccessBroker Broker, Handler Handler) Create(Handler handler, string? idToken = "id-token", Func<DateTimeOffset>? clock = null) =>
        (new HttpGitAccessBroker(new HttpClient(handler), Endpoint, new Tokens(idToken), clock), handler);

    // ---------- risposte del server ----------

    [Theory]
    [InlineData("")]
    [InlineData("non è json")]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"token\":\"\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}")]
    [InlineData("{\"token\":null,\"expiresAt\":\"2099-01-01T00:00:00Z\"}")]
    [InlineData("{\"token\":\"x\"}")]
    [InlineData("{\"token\":\"x\",\"expiresAt\":\"ieri\"}")]
    [InlineData("{\"token\":\"x\",\"expiresAt\":\"2001-01-01T00:00:00Z\"}")]
    public async Task MalformedOrUselessResponses_BecomeAFriendlyDeniedError(string body)
    {
        var (broker, _) = Create(new Handler(HttpStatusCode.OK, body));
        var error = await Assert.ThrowsAsync<GitAccessDeniedException>(() => broker.RequestAccessAsync(Repo, GitAccessLevel.Read));
        Assert.DoesNotContain("ghs_", error.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Unauthorized_SaysTheAccountLacksPermissions(HttpStatusCode status)
    {
        var (broker, _) = Create(new Handler(status, ""));
        var error = await Assert.ThrowsAsync<GitAccessDeniedException>(() => broker.RequestAccessAsync(Repo, GitAccessLevel.Write));
        Assert.Contains("permessi", error.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task OtherHttpErrors_AreReportedWithTheStatusAndNoSecrets(HttpStatusCode status)
    {
        var (broker, _) = Create(new Handler(status, "{\"error\":{\"message\":\"dettaglio interno\"}}"));
        var error = await Assert.ThrowsAsync<GitAccessDeniedException>(() => broker.RequestAccessAsync(Repo, GitAccessLevel.Read));
        Assert.Contains(((int)status).ToString(), error.Message);
        Assert.DoesNotContain("dettaglio interno", error.Message);
    }

    [Fact]
    public async Task SuccessfulResponse_NeverLeaksTheTokenInDescriptions()
    {
        var (broker, _) = Create(new Handler(HttpStatusCode.OK, GoodBody));
        var grant = await broker.RequestAccessAsync(Repo, GitAccessLevel.Write);
        Assert.Equal("ghs_SECRET", grant.Token);
        Assert.DoesNotContain("ghs_SECRET", grant.ToString());
        Assert.DoesNotContain("ghs_SECRET", $"{grant}");
    }

    // ---------- richiesta inviata ----------

    [Fact]
    public async Task Request_IsPostJsonWithBearerAndOnlyRepositoryAndAccess()
    {
        var (broker, handler) = Create(new Handler(HttpStatusCode.OK, GoodBody));
        await broker.RequestAccessAsync(Repo, GitAccessLevel.Write);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal("Bearer id-token", handler.LastAuthorization);
        Assert.Equal("{\"repository\":\"zenkai/proj\",\"access\":\"write\"}", handler.LastBody);
        Assert.Equal("https://example.test/git", handler.LastUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("solo")]
    [InlineData("a/b/c")]
    [InlineData(" ")]
    public async Task InvalidRepositoryNames_AreRejectedBeforeAnyRequest(string name)
    {
        var (broker, handler) = Create(new Handler(HttpStatusCode.OK, GoodBody));
        await Assert.ThrowsAsync<ArgumentException>(() => broker.RequestAccessAsync(name, GitAccessLevel.Read));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task NotSignedIn_AsksToSignInWithoutCallingTheServer()
    {
        var (broker, handler) = Create(new Handler(HttpStatusCode.OK, GoodBody), idToken: null);
        var error = await Assert.ThrowsAsync<GitAccessDeniedException>(() => broker.RequestAccessAsync(Repo, GitAccessLevel.Read));
        Assert.Contains("Accedi", error.Message);
        Assert.Equal(0, handler.Calls);
    }

    // ---------- rete ----------

    [Fact]
    public async Task NetworkDown_SurfacesAsHttpRequestException_ForTheCallerToHandle()
    {
        var (broker, _) = Create(new Handler(HttpStatusCode.OK, "") { Throw = new HttpRequestException("rete assente") });
        await Assert.ThrowsAsync<HttpRequestException>(() => broker.RequestAccessAsync(Repo, GitAccessLevel.Read));
    }

    [Fact]
    public async Task Timeout_SurfacesAsCancellation_ForTheCallerToHandle()
    {
        var (broker, _) = Create(new Handler(HttpStatusCode.OK, "") { Throw = new TaskCanceledException("timeout") });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => broker.RequestAccessAsync(Repo, GitAccessLevel.Read));
    }

    [Fact]
    public async Task AfterAFailure_TheNextCallTriesAgain()
    {
        var handler = new Handler(HttpStatusCode.ServiceUnavailable, "");
        var (broker, _) = Create(handler);
        await Assert.ThrowsAsync<GitAccessDeniedException>(() => broker.RequestAccessAsync(Repo, GitAccessLevel.Read));

        handler.Status = HttpStatusCode.OK;
        handler.Body = GoodBody;

        Assert.NotNull(await broker.RequestAccessAsync(Repo, GitAccessLevel.Read));
        Assert.Equal(2, handler.Calls);
    }

    // ---------- cache ----------

    [Fact]
    public async Task Cache_ReusesAGrantUntilItIsAboutToExpire()
    {
        var now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var handler = new Handler(HttpStatusCode.OK, "{\"token\":\"t\",\"expiresAt\":\"2026-12-06T13:00:00Z\"}");
        var (broker, _) = Create(handler, clock: () => now);

        await broker.RequestAccessAsync(Repo, GitAccessLevel.Read);
        now = now.AddMinutes(50); // mancano 10 minuti: ancora valido
        await broker.RequestAccessAsync(Repo, GitAccessLevel.Read);
        Assert.Equal(1, handler.Calls);

        now = now.AddMinutes(6);  // mancano 4 minuti: sotto il margine, se ne chiede uno nuovo
        handler.Body = "{\"token\":\"t2\",\"expiresAt\":\"2026-12-06T14:00:00Z\"}";
        var fresh = await broker.RequestAccessAsync(Repo, GitAccessLevel.Read);
        Assert.Equal("t2", fresh.Token);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Cache_WriteCoversReadButReadNeverCoversWrite()
    {
        var handler = new Handler(HttpStatusCode.OK, GoodBody);
        var (broker, _) = Create(handler);

        await broker.RequestAccessAsync(Repo, GitAccessLevel.Read);
        await broker.RequestAccessAsync(Repo, GitAccessLevel.Write); // serve un grant nuovo
        Assert.Equal(2, handler.Calls);

        await broker.RequestAccessAsync(Repo, GitAccessLevel.Read);  // coperto dal grant Write
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Cache_IsPerRepository()
    {
        var handler = new Handler(HttpStatusCode.OK, GoodBody);
        var (broker, _) = Create(handler);
        await broker.RequestAccessAsync("zenkai/uno", GitAccessLevel.Read);
        await broker.RequestAccessAsync("zenkai/due", GitAccessLevel.Read);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Clear_ForgetsEverything_AtLogout()
    {
        var handler = new Handler(HttpStatusCode.OK, GoodBody);
        var (broker, _) = Create(handler);
        await broker.RequestAccessAsync(Repo, GitAccessLevel.Write);
        broker.Clear();
        await broker.RequestAccessAsync(Repo, GitAccessLevel.Write);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task ParallelRequests_ForTheSameRepository_ProduceASingleServerCall()
    {
        var handler = new Handler(HttpStatusCode.OK, GoodBody) { Delay = TimeSpan.FromMilliseconds(150) };
        var (broker, _) = Create(handler);

        var grants = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => broker.RequestAccessAsync(Repo, GitAccessLevel.Read)));

        Assert.Equal(1, handler.Calls);
        Assert.All(grants, g => Assert.Equal("ghs_SECRET", g.Token));
    }

    [Fact]
    public async Task CancellationWhileWaiting_IsHonoured()
    {
        var handler = new Handler(HttpStatusCode.OK, GoodBody) { Delay = TimeSpan.FromSeconds(5) };
        var (broker, _) = Create(handler);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => broker.RequestAccessAsync(Repo, GitAccessLevel.Read, cts.Token));
    }

    [Fact]
    public void ExpiredGrantReportsExpiry_WithTheMargin()
    {
        var grant = new GitAccessGrant("t", new DateTimeOffset(2026, 1, 1, 1, 0, 0, TimeSpan.Zero), Repo, GitAccessLevel.Read);
        var now = new DateTimeOffset(2026, 1, 1, 0, 56, 0, TimeSpan.Zero);
        Assert.True(grant.IsExpired(now, TimeSpan.FromMinutes(5)));
        Assert.False(grant.IsExpired(now, TimeSpan.FromMinutes(3)));
    }

    // ---------- credenziali verso libgit2 ----------

    [Fact]
    public void CredentialsHandler_AnswersOnceThenStopsLibgit2FromLooping()
    {
        var grant = new GitAccessGrant("secret", DateTimeOffset.UtcNow.AddHours(1), Repo, GitAccessLevel.Read);
        var handler = LibGit2GitSyncService.Credentials(grant);

        var first = Assert.IsType<LibGit2Sharp.UsernamePasswordCredentials>(handler("url", null, default));
        Assert.Equal("x-access-token", first.Username);
        Assert.Equal("secret", first.Password);

        var error = Assert.Throws<GitOperationException>(() => handler("url", null, default));
        Assert.DoesNotContain("secret", error.Message);
    }

    private sealed class Tokens(string? token) : IIdTokenProvider
    {
        public Task<string?> GetValidIdTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(token);
    }

    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = status;
        public string Body { get; set; } = body;
        public Exception? Throw { get; init; }
        public TimeSpan Delay { get; init; }
        public int Calls;
        public HttpMethod? LastMethod { get; private set; }
        public string? LastAuthorization { get; private set; }
        public string? LastBody { get; private set; }
        public string? LastUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            LastMethod = request.Method;
            LastAuthorization = request.Headers.Authorization?.ToString();
            LastUri = request.RequestUri?.ToString();
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            if (Throw is not null)
            {
                throw Throw;
            }

            return new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
        }
    }
}
