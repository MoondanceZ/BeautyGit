using System.Text;

namespace BeautyGit;

public sealed partial class MainPage
{
    const int RowHeight = 32;
    Revision[]? rendered;
    GraphRow[] graph = [];

    // Look up the drawing before allocating path strings. Repeated rows can
    // share artwork even when they belong to different commits or tabs.
    readonly record struct GraphKey(GraphRow Row, int Pitch, int Primary, string Accent, bool Dark, bool Active)
    {
        public bool Equals(GraphKey other) =>
            Pitch == other.Pitch
            && Primary == other.Primary
            && Dark == other.Dark
            && Active == other.Active
            && Accent == other.Accent
            && (
                ReferenceEquals(Row, other.Row)
                || Row.Lane == other.Row.Lane && Row.Color == other.Row.Color && Row.Incoming == other.Row.Incoming && Row.Edges.AsSpan().SequenceEqual(other.Row.Edges)
            );

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Pitch);
            hash.Add(Primary);
            hash.Add(Dark);
            hash.Add(Active);
            hash.Add(Accent);
            hash.Add(Row.Lane);
            hash.Add(Row.Color);
            hash.Add(Row.Incoming);
            foreach (var edge in Row.Edges)
                hash.Add(edge);
            return hash.ToHashCode();
        }
    }

    readonly Dictionary<GraphKey, SvgDocument> graphArt = [];
    Dictionary<string, int> branchHues = new(StringComparer.Ordinal);

    sealed record GraphLayout(GraphRow[] Rows, Dictionary<string, int> Hues, int Pitch, int Primary);

    int pitch,
        primaryLine;
    static readonly int[] LinePalette = [0, 1, 2, 4, 5, 6, 3];

    int LineHue(int color)
    {
        var slot = color % LinePalette.Length;
        return LinePalette[
            slot == primaryLine ? 0
            : slot == 0 ? primaryLine
            : slot
        ];
    }

    void PrepareGraph(Revision[] revisions)
    {
        if (ReferenceEquals(rendered, revisions))
            return;
        var layout =
            ActiveSnapshot?.FirstGraph is { } warm && ActiveSnapshot.State.History == revisions
                ? warm
                : BuildGraph(revisions, data!.Head, rendered == null ? null : HistoryGraph.Reuse(rendered, graph, revisions));
        if (ActiveSnapshot is { } tab)
            tab.FirstGraph = null;
        (graph, branchHues, pitch, primaryLine) = (layout.Rows, layout.Hues, layout.Pitch, layout.Primary);
        rendered = revisions;
    }

    static GraphLayout BuildGraph(Revision[] revisions, string? sha, GraphRow[]? reused = null)
    {
        var rows = reused ?? HistoryGraph.Trace(revisions);
        var head = Array.FindIndex(revisions, r => r.Id == sha);
        var primary = head < 0 ? 0 : rows[head].Color % LinePalette.Length;
        Dictionary<string, int> hues = new(StringComparer.Ordinal);
        for (var i = 0; i < revisions.Length; i++)
        {
            var slot = rows[i].Color % LinePalette.Length;
            foreach (var label in revisions[i].Labels)
                hues[label.Reference] = LinePalette[
                    slot == primary ? 0
                    : slot == 0 ? primary
                    : slot
                ];
        }
        var width = rows.Length == 0 ? 1 : rows.Max(r => r.LaneCount);
        return new(rows, hues, Math.Clamp(115 / Math.Max(1, width - 1), 1, 13), primary);
    }

    Node DrawGraph(int index, bool active)
    {
        var r = graph[index];
        int X(int lane) => 8 + lane * pitch;
        var width = X(r.LaneCount - 1) + 8;
        var key = new GraphKey(r, pitch, primaryLine, palette.Accent, palette.Dark, active);
        if (graphArt.TryGetValue(key, out var image))
            return new Svg(image) { Width = width, Height = RowHeight };
        string Ink(int i) => palette.LineColor(LineHue(i));
        var svg = new StringBuilder($"""<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="32" viewBox="0 0 {width} 32">""");
        void Line(string d, int color) => svg.Append($"""<path d="{d}" stroke="{Ink(color)}" fill="none" stroke-width="1.8"/>""");
        var center = X(r.Lane);
        if (r.Incoming)
            Line($"M{center} 0V16", r.Color);
        foreach (var edge in r.Edges)
        {
            int x = X(edge.From),
                y = X(edge.To);
            if (edge.From != r.Lane)
                Line($"M{x} 0V16", edge.Color);
            Line(x == y ? $"M{x} 16V32" : $"M{x} 16C{x} 25 {y} 23 {y} 32", edge.Color);
        }
        var surface = key.Dark ? "#182233" : "#ffffff";
        if (active)
            svg.Append(
                $"""<circle cx="{center}" cy="16" r="6" stroke="{Ink(r.Color)}" stroke-width="2" fill="{surface}"/><circle cx="{center}" cy="16" r="3" fill="{Ink(r.Color)}"/>"""
            );
        else
            svg.Append($"""<circle cx="{center}" cy="16" r="3.5" stroke="{surface}" stroke-width="1" fill="{Ink(r.Color)}"/>""");
        svg.Append("</svg>");
        if (graphArt.Count >= 256)
            graphArt.Clear();
        graphArt[key] = image = SvgDocument.Parse(svg.ToString());
        return new Svg(image) { Width = width, Height = RowHeight };
    }
}
