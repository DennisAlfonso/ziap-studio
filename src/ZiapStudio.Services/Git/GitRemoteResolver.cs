using System.Text.RegularExpressions;

namespace ZiapStudio.Services.Git;

/// <summary>
/// Decide quali remote sono ammessi e come si costruisce l'indirizzo di clone. In produzione esiste
/// una sola regola, <see cref="GitHub"/>: il token del broker non viene mai inviato a un altro host.
/// I test possono usare un resolver diverso (visibilità interna) per lavorare su repository locali.
/// </summary>
internal sealed partial class GitRemoteResolver
{
    private readonly Func<string, string?> _slugFromUrl;
    private readonly Func<string, string> _cloneUrl;

    public GitRemoteResolver(Func<string, string?> slugFromUrl, Func<string, string> cloneUrl)
    {
        _slugFromUrl = slugFromUrl;
        _cloneUrl = cloneUrl;
    }

    public static GitRemoteResolver GitHub { get; } = new(
        url =>
        {
            var match = GitHubUrl().Match(url ?? string.Empty);
            return match.Success ? $"{match.Groups["owner"].Value}/{match.Groups["repo"].Value}" : null;
        },
        slug => $"https://github.com/{slug}.git");

    /// <summary>owner/nome del repository se l'indirizzo è ammesso, altrimenti null.</summary>
    public string? SlugFromUrl(string url) => _slugFromUrl(url);

    public string CloneUrl(string slug) => _cloneUrl(slug);

    [GeneratedRegex(@"^https://github\.com/(?<owner>[A-Za-z0-9_-][A-Za-z0-9_.-]*)/(?<repo>[A-Za-z0-9_-][A-Za-z0-9_.-]*?)(\.git)?/?\z")]
    private static partial Regex GitHubUrl();
}
