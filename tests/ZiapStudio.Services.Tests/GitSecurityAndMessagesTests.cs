using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Authentication;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

/// <summary>Dove può andare il token, come si traducono gli errori e come si costruisce l'identità degli autori.</summary>
public sealed class GitSecurityAndMessagesTests
{
    // ---------- il token va solo a github.com ----------

    [Theory]
    [InlineData("https://github.com/DennisAlfonso/fusion-hexella-dive.git", "DennisAlfonso/fusion-hexella-dive")]
    [InlineData("https://github.com/DennisAlfonso/fusion-hexella-dive", "DennisAlfonso/fusion-hexella-dive")]
    [InlineData("https://github.com/DennisAlfonso/fusion-hexella-dive/", "DennisAlfonso/fusion-hexella-dive")]
    [InlineData("https://github.com/o/repo.with.dots.git", "o/repo.with.dots")]
    [InlineData("https://github.com/o/repo_name-1", "o/repo_name-1")]
    [InlineData("https://github.com/Org-1/My.Repo", "Org-1/My.Repo")]
    public void GitHubRemotes_AreAccepted(string url, string slug) =>
        Assert.Equal(slug, GitRemoteResolver.GitHub.SlugFromUrl(url));

    [Theory]
    [InlineData("http://github.com/o/r.git")]                         // niente HTTP in chiaro
    [InlineData("https://github.com.evil.com/o/r.git")]               // sottodominio ingannevole
    [InlineData("https://evil.com/github.com/o/r.git")]               // github.com solo nel percorso
    [InlineData("https://github.com@evil.com/o/r.git")]               // trucco con user@host
    [InlineData("https://github.com:evil@evil.com/o/r.git")]
    [InlineData("https://user:pass@github.com/o/r.git")]              // credenziali nell'URL: mai
    [InlineData("https://github.com:8443/o/r.git")]                   // porta diversa
    [InlineData("https://githu\u0431.com/o/r.git")]                   // lettera cirillica al posto della b
    [InlineData("https://github.com/o/r/extra")]                      // percorso più profondo
    [InlineData("https://github.com/o")]
    [InlineData("https://github.com/")]
    [InlineData("https://github.com/o/r.git?x=1")]
    [InlineData("https://github.com/o/r.git#frag")]
    [InlineData("https://github.com/o/r.git extra")]
    [InlineData(" https://github.com/o/r.git")]
    [InlineData("https://github.com/o/r.git\n")]
    [InlineData("https://github.com/../r.git")]                       // traversal
    [InlineData("https://github.com/./r.git")]
    [InlineData("https://github.com/o/..")]
    [InlineData("https://github.com//r.git")]
    [InlineData("git@github.com:o/r.git")]                            // SSH: non supportato
    [InlineData("ssh://git@github.com/o/r.git")]
    [InlineData("git://github.com/o/r.git")]
    [InlineData("file:///C:/repo")]
    [InlineData("C:\\repo\\origin.git")]
    [InlineData("\\\\server\\share\\repo.git")]
    [InlineData("")]
    public void AnythingElse_IsRefused(string url) =>
        Assert.Null(GitRemoteResolver.GitHub.SlugFromUrl(url));

    [Fact]
    public async Task ProductionService_RefusesALocalRemote_AndNeverAsksForAToken()
    {
        using var lab = new GitLab();
        var clone = lab.Clone("c");
        var broker = new ScriptedBroker();
        var production = new LibGit2GitSyncService(broker); // resolver di produzione

        await Assert.ThrowsAsync<GitOperationException>(() => production.FetchAsync(clone));
        await Assert.ThrowsAsync<GitOperationException>(() => production.PullAsync(clone, GitLab.Dev));
        await Assert.ThrowsAsync<GitOperationException>(() => production.PushAsync(clone));
        Assert.Empty(broker.Requests);
    }

    [Fact]
    public async Task ProductionService_RefusesARemoteSwitchedToAnotherHostAfterClone()
    {
        using var lab = new GitLab();
        var clone = lab.Clone("c");
        using (var repo = new Repository(clone))
        {
            repo.Network.Remotes.Update("origin", r => r.Url = "https://github.com.evil.example/o/r.git");
        }

        var broker = new ScriptedBroker();
        await Assert.ThrowsAsync<GitOperationException>(() => new LibGit2GitSyncService(broker).PushAsync(clone));
        Assert.Empty(broker.Requests);
    }

    [Fact]
    public async Task ProductionClone_BuildsOnlyAGitHubUrl()
    {
        var broker = new ScriptedBroker { Handler = (_, _) => throw new GitAccessDeniedException("stop dopo la richiesta") };
        var production = new LibGit2GitSyncService(broker);
        var parent = Path.Combine(Path.GetTempPath(), "ziap-sec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        try
        {
            await Assert.ThrowsAsync<GitAccessDeniedException>(() => production.CloneAsync("Owner/Repo", parent));
            Assert.Equal(("Owner/Repo", GitAccessLevel.Read), Assert.Single(broker.Requests));
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }

    // ---------- messaggi ----------

    public static IEnumerable<object[]> Failures() =>
    [
        [new GitOperationException("messaggio nostro"), "messaggio nostro"],
        [new GitAccessDeniedException("permessi nostri"), "permessi nostri"],
        [new AuthenticationException("scaduta"), "sessione myZenkai"],
        [new TaskCanceledException(), "troppo tempo"],
        [new OperationCanceledException(), "troppo tempo"],
        [new HttpRequestException("x"), "raggiungere il server"],
        [new LockedFileException("locked"), "altro programma"],
        [new LibGit2SharpException("errore interno libgit2"), "Operazione Git non riuscita"],
        [new IOException("file in uso"), "Windows"],
        [new UnauthorizedAccessException("negato"), "Windows"],
        [new InvalidOperationException("boh"), "Errore imprevisto"],
    ];

    [Theory]
    [MemberData(nameof(Failures))]
    public void Describe_GivesAReadableMessageForEveryKindOfFailure(Exception failure, string expectedFragment)
    {
        var message = GitErrorMessages.Describe(failure);
        Assert.Contains(expectedFragment, message);
        Assert.DoesNotContain("   at ", message); // mai stack trace
        Assert.DoesNotContain("\n", message);
    }

    [Fact]
    public void Describe_TruncatesVeryLongDetails()
    {
        var message = GitErrorMessages.Describe(new IOException(new string('x', 5000)));
        Assert.True(message.Length < 400);
    }

    // ---------- identità degli autori ----------

    [Fact]
    public void Identity_UsesNicknameAndEmail_Trimmed()
    {
        var identity = GitPanelFactory.ToIdentity(new AuthenticationAccount("uid1", "  Mario ", " mario@zenkaiverse.net "));
        Assert.Equal(new GitIdentity("Mario", "mario@zenkaiverse.net"), identity);
    }

    [Theory]
    [InlineData(null, null, "uid1", "uid1@users.noreply.zenkaiverse.net")]
    [InlineData("", "", "uid1", "uid1@users.noreply.zenkaiverse.net")]
    [InlineData("   ", "a@b.c", "a@b.c", "a@b.c")]
    public void Identity_NeverProducesEmptyNameOrEmail(string? nick, string? email, string expectedName, string expectedEmail)
    {
        var identity = GitPanelFactory.ToIdentity(new AuthenticationAccount("uid1", nick, email))!;
        Assert.Equal(expectedName, identity.Name);
        Assert.Equal(expectedEmail, identity.Email);
        Assert.False(string.IsNullOrWhiteSpace(identity.Name));
    }

    [Fact]
    public void Identity_WhenSignedOut_IsNull() => Assert.Null(GitPanelFactory.ToIdentity(null));
}
