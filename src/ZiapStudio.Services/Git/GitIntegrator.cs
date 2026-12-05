using LibGit2Sharp;
using ZiapStudio.Core.Git;

namespace ZiapStudio.Services.Git;

/// <summary>Integra il branch remoto tracciato in quello locale, senza mai lasciare conflitti sul disco.</summary>
internal static class GitIntegrator
{
    public static GitPullOutcome Integrate(Repository repository, Signature signature)
    {
        var branch = repository.Head;
        var tracked = branch.TrackedBranch
            ?? throw new GitOperationException("Il branch corrente non traccia un branch remoto.");
        var details = branch.TrackingDetails;
        if (details.BehindBy is null or 0)
        {
            return GitPullOutcome.UpToDate;
        }

        if (details.AheadBy is null or 0)
        {
            try
            {
                var result = repository.Merge(
                    tracked.Tip,
                    signature,
                    new MergeOptions { FastForwardStrategy = FastForwardStrategy.FastForwardOnly });
                if (result.Status == MergeStatus.FastForward)
                {
                    return GitPullOutcome.FastForwarded;
                }

                throw new GitOperationException("Impossibile aggiornare il progetto dal remoto.");
            }
            catch (CheckoutConflictException exception)
            {
                throw new GitOperationException(
                    "Hai modifiche non committate sugli stessi file del remoto. Crea prima un commit, poi sincronizza.",
                    exception);
            }
        }

        // Divergenza: ognuno ha commit che l'altro non ha. Unione automatica solo se il disco è pulito,
        // così un eventuale reset non può perdere lavoro non committato.
        if (repository.RetrieveStatus(new StatusOptions { IncludeUntracked = false }).IsDirty)
        {
            throw new GitOperationException(
                "Qualcun altro ha modificato il progetto mentre lavoravi. Crea prima un commit con le tue modifiche, poi sincronizza.");
        }

        var merge = repository.ObjectDatabase.MergeCommits(
            branch.Tip,
            tracked.Tip,
            new MergeTreeOptions { FailOnConflict = false });
        if (merge.Status != MergeTreeStatus.Succeeded)
        {
            var files = merge.Conflicts
                .Select(c => (c.Ours ?? c.Theirs ?? c.Ancestor)?.Path)
                .Where(path => path is not null)
                .Distinct()
                .Take(6)
                .ToList();
            throw new GitOperationException(
                "Tu e un'altra persona avete modificato le stesse parti di: " + string.Join(", ", files) +
                ". Nulla è stato cambiato. Mettetevi d'accordo su quale versione tenere: uno dei due deve ripetere la modifica dopo la sincronizzazione.");
        }

        var mergeCommit = repository.ObjectDatabase.CreateCommit(
            signature,
            signature,
            $"Unisce {tracked.FriendlyName} in {branch.FriendlyName}",
            merge.Tree,
            [branch.Tip, tracked.Tip],
            prettifyMessage: false);
        repository.Reset(ResetMode.Hard, mergeCommit);
        return GitPullOutcome.Merged;
    }
}
