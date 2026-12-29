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
        graph=HistoryGraph.Trace(revisions);
        int head=Array.FindIndex(revisions,r=>r.Id==data!.Head);
        primaryLine=head<0?0:graph[head].Color%LinePalette.Length;
        branchHues=new(StringComparer.Ordinal);
        for(int i=0;i<revisions.Length;i++)
        {
            foreach(var label in revisions[i].Labels)
                branchHues[label.Reference]=LineHue(graph[i].Color);
        }
        int widest=graph.Length==0?1:graph.Max(r=>r.LaneCount);
        pitch=Math.Clamp(115/Math.Max(1,widest-1),1,13);
        // SVG keys include geometry and colors, so repeated rows can be shared
        // across tab switches without tying a rendered control to a repository.
        if(graphArt.Count>256)graphArt.Clear();
        rendered=revisions;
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
