using System.Text;

namespace BeautyGit;

public sealed partial class MainPage
{
    const int RowHeight=32;
    Revision[]? rendered;
    GraphRow[] graph=[];
    readonly Dictionary<string,SvgDocument> graphArt=[];
    Dictionary<string,int> branchHues=new(StringComparer.Ordinal);
    sealed record GraphLayout(GraphRow[] Rows,Dictionary<string,int> Hues,int Pitch,int Primary);
    int pitch,primaryLine;
    static readonly int[] LinePalette=[0,1,2,4,5,6,3];
    int LineHue(int color)
    {
        int slot=color%LinePalette.Length;
        return LinePalette[slot==primaryLine?0:slot==0?primaryLine:slot];
    }

    void PrepareGraph(Revision[] revisions)
    {
        if(ReferenceEquals(rendered,revisions))return;
        var layout=ActiveSnapshot?.FirstGraph is {} warm&&ActiveSnapshot.State.History==revisions
            ?warm:BuildGraph(revisions,data!.Head,rendered==null?null:HistoryGraph.Reuse(rendered,graph,revisions));
        if(ActiveSnapshot is {} tab)tab.FirstGraph=null;
        (graph,branchHues,pitch,primaryLine)=(layout.Rows,layout.Hues,layout.Pitch,layout.Primary);
        // SVG keys include geometry and colors, so repeated rows can be shared
        // across tab switches without tying a rendered control to a repository.
        if(graphArt.Count>256)graphArt.Clear();
        rendered=revisions;
    }

    static GraphLayout BuildGraph(Revision[] revisions,string? sha,GraphRow[]? reused=null)
    {
        var rows=reused??HistoryGraph.Trace(revisions);
        int head=Array.FindIndex(revisions,r=>r.Id==sha);
        int primary=head<0?0:rows[head].Color%LinePalette.Length;
        Dictionary<string,int> hues=new(StringComparer.Ordinal);
        for(int i=0;i<revisions.Length;i++)
        {
            int slot=rows[i].Color%LinePalette.Length;
            foreach(var label in revisions[i].Labels)
                hues[label.Reference]=LinePalette[slot==primary?0:slot==0?primary:slot];
        }
        int width=rows.Length==0?1:rows.Max(r=>r.LaneCount);
        return new(rows,hues,Math.Clamp(115/Math.Max(1,width-1),1,13),primary);
    }

    Node DrawGraph(int index,bool active)
    {
        var r=graph[index];
        int X(int lane)=>8+lane*pitch;
        int width=X(r.LaneCount-1)+8;
        string Ink(int i)
        {
            int hue=LineHue(i);
            return hue==0?AccentColor:Colors[hue];
        }
        var svg=new StringBuilder($"""<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="32" viewBox="0 0 {width} 32">""");
        void Line(string d,int color)=>svg.Append($"""<path d="{d}" stroke="{Ink(color)}" fill="none" stroke-width="1.8"/>""");
        int center=X(r.Lane);
        if(r.Incoming)Line($"M{center} 0V16",r.Color);
        foreach(var edge in r.Edges)
        {
            int x=X(edge.From),y=X(edge.To);
            if(edge.From!=r.Lane)Line($"M{x} 0V16",edge.Color);
            Line(x==y?$"M{x} 16V32":$"M{x} 16C{x} 25 {y} 23 {y} 32",edge.Color);
        }
        if(active)
            svg.Append($"""<circle cx="{center}" cy="16" r="6" stroke="{Ink(r.Color)}" stroke-width="2" fill="white"/><circle cx="{center}" cy="16" r="3" fill="{Ink(r.Color)}"/>""");
        else svg.Append($"""<circle cx="{center}" cy="16" r="3.5" stroke="white" stroke-width="1" fill="{Ink(r.Color)}"/>""");
        svg.Append("</svg>");
        string key=svg.ToString();
        if(!graphArt.TryGetValue(key,out var image))graphArt[key]=image=SvgDocument.Parse(key);
        return new Svg(image){Width=width,Height=RowHeight};
    }
}
