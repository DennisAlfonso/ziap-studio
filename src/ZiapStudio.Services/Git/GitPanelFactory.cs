using ZiapStudio.Core.Git;
using ZiapStudio.Services.Authentication;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Git;

/// <summary>Collega servizi Git, broker myZenkai e identità dell'account al pannello di un progetto.</summary>
public sealed class GitPanelFactory
{
    private readonly IGitRepositoryService _repository;
    private readonly IGitSyncService _sync;
    private readonly HttpGitAccessBroker _broker;
    private readonly IRpgMakerProcessProvider _rpgMaker;
    private readonly Func<AuthenticationAccount?> _account;
    private readonly string _defaultRepository;

    public GitPanelFactory(
        IGitRepositoryService repository,
        IGitSyncService sync,
        HttpGitAccessBroker broker,
        IRpgMakerProcessProvider rpgMaker,
        Func<AuthenticationAccount?> account,
        string defaultRepository)
    {
        _defaultRepository = defaultRepository;
        _repository = repository;
        _sync = sync;
        _broker = broker;
        _rpgMaker = rpgMaker;
        _account = account;
    }

    public string DefaultRepository => _defaultRepository;

    /// <summary>Primo download del progetto di gioco in una nuova sottocartella di parentDirectory.</summary>
    public Task<string> CloneDefaultRepositoryAsync(
        string parentDirectory,
        IProgress<GitTransferProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        _sync.CloneAsync(_defaultRepository, parentDirectory, progress, cancellationToken);

    /// <summary>La scheda Git esiste solo per il progetto di gioco: lo riconosce dall'indirizzo di origin.</summary>
    public bool IsGameProject(string? projectRoot)
    {
        if (string.IsNullOrWhiteSpace(projectRoot)) return false;
        try
        {
            var path = LibGit2Sharp.Repository.Discover(projectRoot);
            if (path is null) return false;
            using var repository = new LibGit2Sharp.Repository(path);
            var url = repository.Network.Remotes["origin"]?.Url;
            var slug = url is null ? null : GitRemoteResolver.GitHub.SlugFromUrl(url);
            return string.Equals(slug, _defaultRepository, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is LibGit2Sharp.LibGit2SharpException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public GitPanelModel Create(string projectRoot) =>
        new(_repository, _sync, _rpgMaker, () => ToIdentity(_account()), projectRoot);

    /// <summary>Da chiamare al logout: dimentica i token Git in memoria.</summary>
    public void ClearAccess() => _broker.Clear();

    public static GitIdentity? ToIdentity(AuthenticationAccount? account)
    {
        if (account is null)
        {
            return null;
        }

        var name = string.IsNullOrWhiteSpace(account.Nickname) ? account.DisplayName : account.Nickname.Trim();
        var email = string.IsNullOrWhiteSpace(account.Email)
            ? $"{account.Uid}@users.noreply.zenkaiverse.net"
            : account.Email.Trim();
        return new GitIdentity(name, email);
    }
}
