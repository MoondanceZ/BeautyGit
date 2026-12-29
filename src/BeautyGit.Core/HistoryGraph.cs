namespace BeautyGit.Core;

public readonly record struct GraphEdge(int From,int To,int Color);
public record GraphRow(int Lane,int Color,bool Incoming,GraphEdge[] Edges)
{
    // A line can pass to the right of this commit or bend into a new lane on this row.
    public int LaneCount {get;}=1+Edges.Select(e=>Math.Max(e.From,e.To)).Append(Lane).Max();
}

/// <summary>Maintains open ancestry lines in the same topological order as git log --date-order.</summary>
public static class HistoryGraph
{
    // Decorations do not affect lanes. A linear prefix introduces exactly
    // the same lane and next colour as starting at the old first commit.
    // Reorders, shallow boundaries and merge prefixes require a new trace.
    public static GraphRow[]? Reuse(Revision[] old,GraphRow[] rows,Revision[] fresh)
    {
        if(old.Length==0||rows.Length!=old.Length||fresh.Length==0)return null;
        int prefix=0;
        while(fresh[prefix].Id!=old[0].Id)
        {
            if(prefix+1>=fresh.Length||fresh[prefix].Parents is not [var parent]||parent!=fresh[prefix+1].Id)
                return null;
            prefix++;
        }
        int overlap=fresh.Length-prefix;
        if(overlap>old.Length)return null;
        for(int i=0;i<overlap;i++)
        {
            var next=fresh[i+prefix];
            if(old[i].Id!=next.Id||!old[i].Parents.SequenceEqual(next.Parents))return null;
        }
        if(prefix==0&&overlap==old.Length)return rows;
        var result=new GraphRow[fresh.Length];
        Array.Copy(rows,0,result,prefix,overlap);
        if(prefix>0)
        {
            for(int i=0;i<prefix;i++)result[i]=new(0,0,i>0,[new(0,0,0)]);
            result[prefix]=rows[0] with{Incoming=true};
        }
        return result;
    }

    public static GraphRow[] Trace(Revision[] revisions)
    {
        List<(string Id,int Color)> lanes=[];
        List<GraphRow> trace=[];
        int nextColor=0;
        foreach(var commit in revisions)
        {
            int lane=lanes.FindIndex(l=>l.Id==commit.Id);
            bool incoming=lane>=0;
            var before=lanes.ToArray();
            if(!incoming)
            {
                lane=lanes.Count;
                lanes.Add((commit.Id,nextColor++));
            }
            int color=lanes[lane].Color;
            lanes.RemoveAt(lane);
            int insert=lane;
            for(int p=0;p<commit.Parents.Length;p++)
            {
                string parent=commit.Parents[p];
                int existing=lanes.FindIndex(l=>l.Id==parent);
                if(existing>=0)
                {
                    // When two paths meet, keep the leftmost first-parent line straight.
                    if(p==0&&existing>=lane)
                    {
                        lanes.RemoveAt(existing);
                        lanes.Insert(insert++,(parent,color));
                    }
                    continue;
                }
                lanes.Insert(insert++,(parent,p==0?color:nextColor++));
            }
            List<GraphEdge> edges=[];
            for(int j=0;j<before.Length;j++)
            {
                if(j==lane)continue;
                int dst=lanes.FindIndex(l=>l.Id==before[j].Id);
                edges.Add(new(j,dst,before[j].Color));
            }
            for(int j=0;j<commit.Parents.Length;j++)
            {
                int dst=lanes.FindIndex(l=>l.Id==commit.Parents[j]);
                edges.Add(new(lane,dst,j==0?color:lanes[dst].Color));
            }
            trace.Add(new(lane,color,incoming,[..edges]));
        }
        return trace.ToArray();
    }
}
