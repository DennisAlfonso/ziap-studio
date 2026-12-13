using ZiapStudio.Core.Git;

namespace ZiapStudio.Services.Git;

public enum GitGraphHalf { Full, Top, Bottom }

/// <summary>Tratto di linea in una riga del grafo, da una colonna a un'altra.</summary>
public sealed record GitGraphSegment(int From, int To, GitGraphHalf Half);

public sealed record GitGraphRow(GitGraphCommit Commit, int Lane, int LaneCount, IReadOnlyList<GitGraphSegment> Segments)
{
    public string Message => Commit.MessageShort;
    public string Author => Commit.AuthorName;
    public string RefsLabel => string.Join("  ", Commit.Refs);
    public bool HasRefs => Commit.Refs.Count > 0;
    public bool IsIncoming => Commit.IsIncoming;

    public string Help => $"{Commit.MessageShort}\n{Commit.AuthorName} · {Commit.AuthoredAt.LocalDateTime:g}\n" +
        $"Codice: {Commit.Sha[..Math.Min(7, Commit.Sha.Length)]}\n" +
        (Commit.IsIncoming ? "Da scaricare: è sul server ma non ancora sul tuo computer."
            : Commit.IsOutgoing ? "Da inviare: è solo sul tuo computer." : "Già condiviso.");
}

/// <summary>Assegna ogni commit (figli prima dei genitori) a una colonna del grafo.</summary>
public static class GitGraphLayout
{
    public static IReadOnlyList<GitGraphRow> Build(IReadOnlyList<GitGraphCommit> commits)
    {
        var lanes = new List<string?>();
        var rows = new List<GitGraphRow>(commits.Count);
        foreach (var commit in commits)
        {
            var segments = new List<GitGraphSegment>();
            var lane = lanes.IndexOf(commit.Sha);
            if (lane < 0) lane = Allocate(lanes);
            var width = lanes.Count;

            for (var i = 0; i < lanes.Count; i++)
            {
                if (lanes[i] is null) continue;
                if (lanes[i] == commit.Sha)
                {
                    segments.Add(new(i, lane, GitGraphHalf.Top));
                    lanes[i] = null;
                }
                else
                {
                    segments.Add(new(i, i, GitGraphHalf.Full));
                }
            }

            for (var p = 0; p < commit.Parents.Count; p++)
            {
                var parent = commit.Parents[p];
                var target = lane;
                if (p > 0)
                {
                    target = lanes.IndexOf(parent);
                    if (target < 0) target = Allocate(lanes, lane);
                }

                lanes[target] = parent;
                segments.Add(new(lane, target, GitGraphHalf.Bottom));
            }

            width = Math.Max(width, lanes.Count);
            while (lanes.Count > 0 && lanes[^1] is null) lanes.RemoveAt(lanes.Count - 1);
            rows.Add(new GitGraphRow(commit, lane, Math.Max(width, lane + 1), segments));
        }

        return rows;
    }

    private static int Allocate(List<string?> lanes, int reserved = -1)
    {
        for (var i = 0; i < lanes.Count; i++)
        {
            if (lanes[i] is null && i != reserved) return i;
        }

        lanes.Add(null);
        return lanes.Count - 1;
    }
}
