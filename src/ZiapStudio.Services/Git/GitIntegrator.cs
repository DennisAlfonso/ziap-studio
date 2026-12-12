using System.Text;
using LibGit2Sharp;
using ZiapStudio.Core.Git;

namespace ZiapStudio.Services.Git;

/// <summary>Integra il branch remoto tracciato in quello locale, senza mai lasciare conflitti sul disco.</summary>
internal static class GitIntegrator
{
    /// <summary>
    /// Un index.lock indica un altro programma Git al lavoro (o un crash): libgit2 rifiuterebbe di scrivere l'indice
    /// ma solo dopo aver già toccato i file del progetto. Meglio fermarsi prima di cambiare qualsiasi cosa.
    /// </summary>
    public static void EnsureIndexNotLocked(Repository repository)
    {
        if (File.Exists(Path.Combine(repository.Info.Path, "index.lock")))
        {
            throw new GitOperationException(
                "Un altro programma sta usando Git su questo progetto (file .git/index.lock). " +
                "Chiudilo (per esempio Visual Studio o un terminale Git) e riprova; se non ne hai aperti, il file è rimasto da un crash e si può eliminare.");
        }
    }

    public static GitPullOutcome Integrate(Repository repository, Signature signature, bool allowMerge = true)
    {
        EnsureIndexNotLocked(repository);
        if (repository.Info.CurrentOperation != CurrentOperation.None || repository.Index.Conflicts.Any())
        {
            throw new GitOperationException("Completa prima l'operazione Git in corso o risolvi i conflitti.");
        }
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
                    "Hai modifiche non committate sugli stessi file del remoto. Crea prima un commit, poi riprova il pull.",
                    exception);
            }
        }

        if (!allowMerge)
        {
            throw new GitOperationException(
                "Il branch locale e quello remoto hanno commit diversi. Il pull non ha cambiato i file. " +
                "Controlla i commit e premi Unisci (merge) per unirli esplicitamente.");
        }

        // Senza un antenato in comune la cronologia sul server è stata sostituita (es. push forzato da riga di comando).
        // Unirla a quella locale farebbe ricomparire file che l'altra parte ha tolto di proposito: meglio fermarsi.
        if (repository.ObjectDatabase.FindMergeBase(branch.Tip, tracked.Tip) is null)
        {
            throw new GitOperationException(
                "La cronologia del progetto sul server è stata riscritta e non ha più nulla in comune con la tua copia. " +
                "Nulla è stato cambiato: avvisa chi gestisce il repository prima di sincronizzare.");
        }

        // Divergenza: ognuno ha commit che l'altro non ha. Unione automatica solo se il disco è pulito,
        // così un eventuale reset non può perdere lavoro non committato.
        if (repository.RetrieveStatus(new StatusOptions { IncludeUntracked = false }).IsDirty)
        {
            throw new GitOperationException(
                "Qualcun altro ha modificato il progetto mentre lavoravi. Crea prima un commit con le tue modifiche, poi riprova l'unione.");
        }

        var merge = repository.ObjectDatabase.MergeCommits(
            branch.Tip,
            tracked.Tip,
            new MergeTreeOptions { FailOnConflict = false });
        var tree = merge.Tree;
        if (merge.Status != MergeTreeStatus.Succeeded)
        {
            tree = ResolveEditorFiles(repository, branch.Tip, tracked.Tip, merge);
        }

        // Il reset finale riscrive il disco: un file non tracciato con lo stesso nome di uno in arrivo
        // verrebbe sovrascritto senza avviso. Si controlla prima, quando non è ancora cambiato nulla.
        var collisions = repository.Diff.Compare<TreeChanges>(branch.Tip.Tree, tree)
            .Where(change => change.Status is ChangeKind.Added or ChangeKind.Renamed or ChangeKind.Copied)
            .Select(change => change.Path)
            .Where(path => repository.Index[path] is null &&
                           File.Exists(Path.Combine(repository.Info.WorkingDirectory, path)))
            .Take(6)
            .ToList();
        if (collisions.Count > 0)
        {
            throw new GitOperationException(
                "Hai file non salvati con lo stesso nome di file in arrivo: " + string.Join(", ", collisions) +
                ". Nulla è stato cambiato. Rinominali o spostali fuori dal progetto, poi sincronizza.");
        }

        var mergeCommit = repository.ObjectDatabase.CreateCommit(
            signature,
            signature,
            $"Unisce {tracked.FriendlyName} in {branch.FriendlyName}",
            tree,
            [branch.Tip, tracked.Tip],
            prettifyMessage: false);
        repository.Reset(ResetMode.Hard, mergeCommit);
        return GitPullOutcome.Merged;
    }

    /// <summary>
    /// I file che l'editor di RPG Maker riscrive a ogni salvataggio (System.json, MapInfos.json) si uniscono
    /// con la logica dedicata. Qualunque altro conflitto, o un conflitto vero in quei file, ferma tutto.
    /// </summary>
    private static Tree ResolveEditorFiles(Repository repository, Commit ours, Commit theirs, MergeTreeResult merge)
    {
        var conflicts = merge.Conflicts
            .Select(c => (Conflict: c, Path: (c.Ours ?? c.Theirs ?? c.Ancestor)?.Path))
            .ToList();
        var blocking = conflicts
            .Where(c => c.Path is null || !GitJsonMerger.CanHandle(c.Path) ||
                        c.Conflict.Ours is null || c.Conflict.Theirs is null)
            .Select(c => c.Path)
            .Distinct()
            .ToList();
        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (conflict, path) in conflicts.Where(c => !blocking.Contains(c.Path)))
        {
            var text = GitJsonMerger.TryMerge(
                path!,
                conflict.Ancestor is null ? null : ReadBlob(repository, conflict.Ancestor),
                ReadBlob(repository, conflict.Ours!),
                ReadBlob(repository, conflict.Theirs!));
            if (text is null)
            {
                blocking.Add(path);
            }
            else
            {
                resolved[path!] = text;
            }
        }

        if (blocking.Count > 0)
        {
            throw new GitOperationException(
                "Tu e un'altra persona avete modificato le stesse parti di: " +
                string.Join(", ", blocking.Take(6)) +
                ". Nulla è stato cambiato. Mettetevi d'accordo su quale versione tenere: uno dei due deve ripetere la modifica dopo la sincronizzazione.");
        }

        // Stesso incrocio di prima, ma con i conflitti già risolti: poi si sostituiscono i file uniti.
        var favored = repository.ObjectDatabase.MergeCommits(
            ours,
            theirs,
            new MergeTreeOptions { MergeFileFavor = MergeFileFavor.Ours });
        var definition = TreeDefinition.From(favored.Tree);
        foreach (var (path, text) in resolved)
        {
            using var stream = new MemoryStream(new UTF8Encoding(false).GetBytes(text));
            definition.Add(path, repository.ObjectDatabase.CreateBlob(stream), Mode.NonExecutableFile);
        }

        return repository.ObjectDatabase.CreateTree(definition);
    }

    private static string ReadBlob(Repository repository, IndexEntry entry)
    {
        var blob = repository.Lookup<Blob>(entry.Id);
        using var reader = new StreamReader(blob.GetContentStream(), new UTF8Encoding(false));
        return reader.ReadToEnd();
    }
}
