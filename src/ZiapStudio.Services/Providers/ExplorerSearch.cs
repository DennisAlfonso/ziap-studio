using System.Globalization;

namespace ZiapStudio.Services.Providers;

/// <summary>Ricerca in tutte le sezioni dell'explorer: senza maiuscole né accenti, con più parole in qualunque ordine.</summary>
public static class ExplorerSearch
{
    public static IReadOnlyList<(T Item, string Context)> Find<T>(
        IEnumerable<T> roots,
        string query,
        Func<T, string> name,
        Func<T, IReadOnlyList<T>> children,
        Func<T, string?> path,
        Func<T, object?> document)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        bool Has(string text, string word) => compare.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

        var all = new List<(T Item, string Context)>();
        void Walk(T item, string context)
        {
            var inside = children(item);
            if (document(item) is not null || inside.Count == 0) all.Add((item, context));
            var next = context.Length == 0 ? name(item) : context + " › " + name(item);
            foreach (var child in inside) Walk(child, next);
        }
        foreach (var root in roots) Walk(root, "");

        // Una voce che si apre nasconde il suo doppione fra i file.
        var documents = new HashSet<object>();
        var opened = all.Where(e => document(e.Item) is not null).Select(e => path(e.Item))
            .Where(p => p is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return all.Where(e =>
            {
                // Almeno una parola sul nome: cercare «plugin» non deve elencare tutta la cartella.
                if (!words.Any(w => Has(name(e.Item), w)) || !words.All(w => Has(name(e.Item), w) || Has(e.Context, w))) return false;
                if (document(e.Item) is { } d) return documents.Add(d);
                return path(e.Item) is not { } p || (!opened.Contains(p) && files.Add(p));
            })
            // Prima i nomi che iniziano come la ricerca; il resto resta nell'ordine delle sezioni.
            .OrderBy(e => name(e.Item).StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase) ? 0 : 1)
            .ToArray();
    }
}
