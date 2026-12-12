using ZiapStudio.Core.Models;
using ZiapStudio.Core.Preflight;
using ZiapStudio.Services.Diagnostics;

namespace ZiapStudio.Services.Fusion.Preflight;

public sealed class PreflightScanner
{
    private readonly IReadOnlyList<IPreflightProvider> _providers;

    public PreflightScanner(IEnumerable<IPreflightProvider> providers)
    {
        _providers = providers.ToArray();
    }

    public async Task<PreflightScanResult> ScanAsync(
        ZiapProject project,
        IReadOnlyList<PreflightSuppression> suppressions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(suppressions);

        var issues = new List<PreflightIssue>();
        foreach (var provider in _providers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                issues.AddRange(await provider.ScanAsync(project, cancellationToken));
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // Pre-Flight è un controllo del progetto: un modulo guasto deve diventare
                // un errore visibile, senza impedire l'apertura o gli altri controlli.
                StudioDiagnostics.WriteException(exception, $"Preflight.{provider.Scope}");
                issues.Add(new PreflightIssue
                {
                    RuleId = "preflight.provider-failed",
                    Scope = provider.Scope,
                    RecordId = 0,
                    RecordName = provider.Scope,
                    Severity = PreflightSeverity.Error,
                    Message = $"Il controllo {provider.Scope} non è stato completato. Il progetto rimane aperto.",
                    Details = exception.Message,
                });
            }
        }

        var orderedIssues = issues
            .OrderByDescending(issue => issue.Severity)
            .ThenBy(issue => issue.Scope, StringComparer.OrdinalIgnoreCase)
            .ThenBy(issue => issue.RecordId)
            .ThenBy(issue => issue.RuleId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var active = new List<PreflightIssue>();
        var ignored = new List<SuppressedPreflightIssue>();
        foreach (var issue in orderedIssues)
        {
            var suppression = suppressions.FirstOrDefault(candidate =>
                candidate.Identity.Matches(issue.Identity));
            if (suppression is null)
            {
                active.Add(issue);
            }
            else
            {
                ignored.Add(new SuppressedPreflightIssue(issue, suppression));
            }
        }

        var obsolete = suppressions
            .Where(suppression => !orderedIssues.Any(issue =>
                suppression.Identity.Matches(issue.Identity)))
            .OrderByDescending(suppression => suppression.IgnoredAt)
            .ToArray();

        return new PreflightScanResult
        {
            ActiveIssues = active,
            IgnoredIssues = ignored,
            ObsoleteSuppressions = obsolete,
            ScannedAt = DateTimeOffset.Now,
        };
    }
}
