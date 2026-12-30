namespace BeautyGit.Core;

public readonly record struct GraphEdge(int From, int To, int Color);

public record GraphRow(int Lane, int Color, bool Incoming, GraphEdge[] Edges)
{
    // A line can pass to the right of this commit or bend into a new lane on this row.
    public int LaneCount { get; } = Width(Lane, Edges);

    static int Width(int lane, GraphEdge[] edges)
    {
        foreach (var edge in edges)
            lane = Math.Max(lane, Math.Max(edge.From, edge.To));
        return lane + 1;
    }
}

/// <summary>Maintains open ancestry lines in the same topological order as git log --date-order.</summary>
public static class HistoryGraph
{
    // Decorations do not affect lanes. A linear prefix introduces exactly
    // the same lane and next colour as starting at the old first commit.
    // Reorders, shallow boundaries and merge prefixes require a new trace.
    public static GraphRow[]? Reuse(Revision[] old, GraphRow[] rows, Revision[] fresh)
    {
        if (old.Length == 0 || rows.Length != old.Length || fresh.Length == 0)
            return null;
        int prefix = 0;
        while (fresh[prefix].Id != old[0].Id)
        {
            if (prefix + 1 >= fresh.Length || fresh[prefix].Parents is not [var parent] || parent != fresh[prefix + 1].Id)
                return null;
            prefix++;
        }
        int overlap = fresh.Length - prefix;
        if (overlap > old.Length)
            return null;
        for (int i = 0; i < overlap; i++)
        {
            var next = fresh[i + prefix];
            if (old[i].Id != next.Id || !old[i].Parents.SequenceEqual(next.Parents))
                return null;
        }
        if (prefix == 0 && overlap == old.Length)
            return rows;
        var result = new GraphRow[fresh.Length];
        Array.Copy(rows, 0, result, prefix, overlap);
        if (prefix > 0)
        {
            for (int i = 0; i < prefix; i++)
                result[i] = new(0, 0, i > 0, [new(0, 0, 0)]);
            result[prefix] = rows[0] with { Incoming = true };
        }
        return result;
    }

    public static GraphRow[] Trace(Revision[] revisions)
    {
        // Keep each line's previous slot and colour through insertions. This
        // avoids cloning the lanes and searching them again for every edge.
        List<(string Id, int Color, int From, int PriorColor)> lanes = [];
        int Find(string id)
        {
            for (int i = 0; i < lanes.Count; i++)
                if (lanes[i].Id == id)
                    return i;
            return -1;
        }
        var trace = new GraphRow[revisions.Length];
        int nextColor = 0;
        for (int row = 0; row < revisions.Length; row++)
        {
            var commit = revisions[row];
            int lane = Find(commit.Id);
            bool incoming = lane >= 0;
            int color = incoming ? lanes[lane].Color : nextColor++;
            if (incoming)
                lanes.RemoveAt(lane);
            else
                lane = lanes.Count;
            int pass = lanes.Count;
            int insert = lane;
            for (int p = 0; p < commit.Parents.Length; p++)
            {
                string parent = commit.Parents[p];
                int existing = Find(parent);
                if (existing >= 0)
                {
                    // When two paths meet, keep the leftmost first-parent line straight.
                    if (p == 0 && existing >= lane)
                    {
                        var prior = lanes[existing];
                        lanes.RemoveAt(existing);
                        lanes.Insert(insert++, (parent, color, prior.From, prior.PriorColor));
                    }
                    continue;
                }
                lanes.Insert(insert++, (parent, p == 0 ? color : nextColor++, -1, 0));
            }
            var edges = new GraphEdge[pass + commit.Parents.Length];
            for (int dst = 0; dst < lanes.Count; dst++)
            {
                var line = lanes[dst];
                if (line.From >= 0)
                    edges[line.From > lane ? line.From - 1 : line.From] = new(line.From, dst, line.PriorColor);
                lanes[dst] = (line.Id, line.Color, dst, line.Color);
            }
            for (int j = 0; j < commit.Parents.Length; j++)
            {
                int dst = Find(commit.Parents[j]);
                edges[pass + j] = new(lane, dst, j == 0 ? color : lanes[dst].Color);
            }
            trace[row] = new(lane, color, incoming, edges);
        }
        return trace;
    }
}
