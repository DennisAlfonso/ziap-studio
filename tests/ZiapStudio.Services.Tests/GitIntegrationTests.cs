using System.Net;
using System.Text;
using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Authentication;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

public sealed class GitIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ziap-git-" + Guid.NewGuid().ToString("N"));

    public GitIntegrationTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
        Directory.Delete(_root, true);
    }

    [Fact]
    public void Status_OutsideRepository_ReportsNotARepository()
    {
        var status = new LibGit2GitRepositoryService().GetStatus(_root);
        Assert.False(status.IsRepository);
    }

    [Fact]
    public void Status_ReportsUntrackedAndModifiedFiles_AndHistory()
    {
        Repository.Init(_root);
        using (var repo = new Repository(_root))
        {
            File.WriteAllText(Path.Combine(_root, "Map001.json"), "{}");
            Commands.Stage(repo, "*");
            var sig = new Signature("Dev", "dev@example.test", DateTimeOffset.UtcNow);
            repo.Commit("Initial map", sig, sig);
        }

        File.WriteAllText(Path.Combine(_root, "Map001.json"), "{\"a\":1}");
        File.WriteAllText(Path.Combine(_root, "Map002.json"), "{}");

        var service = new LibGit2GitRepositoryService();
        var status = service.GetStatus(_root);

        Assert.True(status.IsRepository);
        Assert.Contains(status.Changes, c => c.Path == "Map001.json" && c.Kind == GitChangeKind.Modified);
        Assert.Contains(status.Changes, c => c.Path == "Map002.json" && c.Kind == GitChangeKind.Untracked);
        var commit = Assert.Single(service.GetHistory(_root));
        Assert.Equal("Initial map", commit.MessageShort);
    }

    [Fact]
    public async Task Broker_SendsBearerAndCachesGrant()
    {
        var handler = new StubHandler(HttpStatusCode.OK,
            "{\"token\":\"ghs_secret\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}");
        var broker = new HttpGitAccessBroker(
            new HttpClient(handler), new Uri("https://example.test/git"), new FixedToken("id-token"));

        var first = await broker.RequestAccessAsync("zenkai/proj", GitAccessLevel.Write);
        var second = await broker.RequestAccessAsync("zenkai/proj", GitAccessLevel.Read);

        Assert.Same(first, second);
        Assert.Equal(1, handler.Calls);
        Assert.Equal("Bearer id-token", handler.LastAuthorization);
        Assert.DoesNotContain("ghs_secret", first.ToString());
    }

    [Fact]
    public async Task Broker_ForbiddenMapsToAccessDenied()
    {
        var broker = new HttpGitAccessBroker(
            new HttpClient(new StubHandler(HttpStatusCode.Forbidden, "")),
            new Uri("https://example.test/git"), new FixedToken("id-token"));

        await Assert.ThrowsAsync<GitAccessDeniedException>(
            () => broker.RequestAccessAsync("zenkai/proj", GitAccessLevel.Write));
    }

    [Fact]
    public void Broker_RejectsNonHttpsEndpoint()
    {
        Assert.Throws<ArgumentException>(() => new HttpGitAccessBroker(
            new HttpClient(), new Uri("http://example.test/git"), new FixedToken("x")));
    }

    [Fact]
    public void Commit_UsesMyZenkaiIdentity_AndRejectsEmptyOrUnsafe()
    {
        Repository.Init(_root);
        var sync = new LibGit2GitSyncService(new NoBroker());
        var identity = new GitIdentity("Dev Zenkai", "dev@zenkaiverse.test");

        Assert.Throws<GitOperationException>(() => sync.Commit(_root, "vuoto", identity));

        File.WriteAllText(Path.Combine(_root, "Items.json"), "[]");
        Assert.Throws<GitOperationException>(() => sync.Commit(_root, " ", identity));
        Assert.Throws<GitOperationException>(() => sync.Commit(_root, "x", identity, new[] { "../fuori.txt" }));

        var sha = sync.Commit(_root, "Add items", identity);
        var commit = Assert.Single(new LibGit2GitRepositoryService().GetHistory(_root));
        Assert.Equal(sha, commit.Sha);
        Assert.Equal("Dev Zenkai", commit.AuthorName);
    }

    [Fact]
    public async Task Sync_RefusesNonGitHubRemote_WithoutAskingBrokerForToken()
    {
        Repository.Init(_root);
        using (var repo = new Repository(_root))
        {
            repo.Network.Remotes.Add("origin", "https://evil.example.test/owner/repo.git");
        }

        var broker = new NoBroker();
        var sync = new LibGit2GitSyncService(broker);
        await Assert.ThrowsAsync<GitOperationException>(() => sync.FetchAsync(_root));
        await Assert.ThrowsAsync<GitOperationException>(() => sync.PushAsync(_root));
        Assert.Equal(0, broker.Requests);
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("solo-nome")]
    [InlineData(".git/x")]
    [InlineData("a/b/c")]
    public async Task Clone_RejectsInvalidRepositoryNames_WithoutAskingBrokerForToken(string repository)
    {
        var broker = new NoBroker();
        var sync = new LibGit2GitSyncService(broker);
        await Assert.ThrowsAsync<GitOperationException>(() => sync.CloneAsync(repository, _root));
        Assert.Equal(0, broker.Requests);
    }

    [Fact]
    public async Task Clone_RefusesMissingParentAndNonEmptyTarget_WithoutTouchingFiles()
    {
        var broker = new NoBroker();
        var sync = new LibGit2GitSyncService(broker);
        await Assert.ThrowsAsync<GitOperationException>(
            () => sync.CloneAsync("zenkai/proj", Path.Combine(_root, "non-esiste")));

        var target = Path.Combine(_root, "proj");
        Directory.CreateDirectory(target);
        var existing = Path.Combine(target, "mio.txt");
        File.WriteAllText(existing, "importante");
        await Assert.ThrowsAsync<GitOperationException>(() => sync.CloneAsync("zenkai/proj", _root));

        Assert.Equal("importante", File.ReadAllText(existing));
        Assert.Equal(0, broker.Requests);
    }

    [Fact]
    public async Task Clone_WhenBrokerDenies_LeavesNoFolderBehindExceptEmptyOne()
    {
        var sync = new LibGit2GitSyncService(new DenyingBroker());
        await Assert.ThrowsAsync<GitAccessDeniedException>(() => sync.CloneAsync("zenkai/proj", _root));
        // La cartella creata prima della richiesta resta vuota (nessun file parziale).
        var target = Path.Combine(_root, "proj");
        Assert.True(!Directory.Exists(target) || !Directory.EnumerateFileSystemEntries(target).Any());
    }

    private sealed class DenyingBroker : IGitAccessBroker
    {
        public Task<GitAccessGrant> RequestAccessAsync(string repository, GitAccessLevel level, CancellationToken cancellationToken = default) =>
            throw new GitAccessDeniedException("Permessi Git insufficienti.");
    }

    private sealed class NoBroker : IGitAccessBroker
    {
        public int Requests { get; private set; }

        public Task<GitAccessGrant> RequestAccessAsync(string repository, GitAccessLevel level, CancellationToken cancellationToken = default)
        {
            Requests++;
            throw new InvalidOperationException("Non deve essere chiamato.");
        }
    }

    private sealed class FixedToken(string token) : IIdTokenProvider
    {
        public Task<string?> GetValidIdTokenAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(token);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string? LastAuthorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastAuthorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}
