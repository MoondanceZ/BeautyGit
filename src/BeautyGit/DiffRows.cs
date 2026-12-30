namespace BeautyGit;

public sealed partial class MainPage
{
    readonly record struct CodeRow(int Hunk, DiffLine? Left = null, DiffLine? Right = null, string? File = null)
    {
        public bool Header => Left == null && Right == null && File == null;
        public int Change => (Left ?? Right)?.ChangeIndex ?? -1;
    }

    // Both layouts use the same pairing. Compare only lines actually displayed.
    sealed class Replacement(DiffLine old, DiffLine next)
    {
        LineEdit[]? edits;
        public LineEdit[] Edits => edits ??= LineEdit.Between(old.Text.Replace("\t", "    "), next.Text.Replace("\t", "    "));
    }

    // Separate logical lines from visual elements. A row can grow after wrapping.
    // Its measured height replaces the estimate without moving the visible anchor.
    sealed class DiffRows
    {
        public readonly List<CodeRow> Rows = [];
        public readonly List<int> Changes = [];
        public readonly Dictionary<int, Replacement> Replacements = [];
        public readonly bool Split;
        public readonly FullFile? File;
        public readonly string Path;
        public readonly FontPreferences Fonts;
        public readonly int NumberWidth,
            Digits;
        public bool? SupportsPartial;
        public Dictionary<int, (SourceHighlighter Old, SourceHighlighter New)> Syntax { get; private set; } = [];
        public double[] Top { get; private set; }
        public int Start,
            End;
        public bool Virtual => Rows.Count > 96;

        // A cached layout is an unmeasured template. Share its logical rows,
        // but keep wrapping, scroll range and syntax checkpoints local to the view.
        public DiffRows NewView()
        {
            var copy = (DiffRows)MemberwiseClone();
            copy.Top = (double[])Top.Clone();
            copy.Syntax = [];
            return copy;
        }

        public int ElementIndex(int row) => row - Start + (Start == 0 ? 0 : 1);

        public int RowAt(double y)
        {
            int index = Array.BinarySearch(Top, y);
            return Math.Clamp(index < 0 ? ~index - 1 : index, 0, Rows.Count - 1);
        }

        public DiffRows(DiffState state, bool parallel, FontPreferences fonts)
            : this(state.Version!, state.Patch!, state.Full, state.Collapsed, parallel, fonts) { }

        public DiffRows(FileVersion version, PatchView patch, FullFile? full, HashSet<int>? collapsed, bool parallel, FontPreferences fonts)
        {
            Path = version.Path;
            Fonts = fonts;
            File = full;
            Split = parallel && File == null;
            if (File != null)
            {
                foreach (string text in File.Lines)
                    Rows.Add(new(-1, File: text));
                if (Rows.Count > 0)
                    foreach (var change in patch.Changes)
                        Changes.Add(FileRow(change, version.Deleted, Rows.Count));
            }
            else
                for (int i = 0; i < patch.Hunks.Length; i++)
                {
                    var hunk = patch.Hunks[i];
                    int header = Rows.Count;
                    Rows.Add(new(i));
                    if (collapsed?.Contains(i) == true)
                    {
                        while (Changes.Count < patch.Changes.Length && patch.Changes[Changes.Count].Hunk == i)
                            Changes.Add(header);
                        continue;
                    }
                    void Add(CodeRow row)
                    {
                        if (row.Change == Changes.Count)
                            Changes.Add(Rows.Count);
                        Rows.Add(row);
                    }
                    if (Split || patch.Added > 0 && patch.Deleted > 0)
                        foreach (var pair in hunk.SideBySide())
                        {
                            if (pair is { Left.Kind: '-', Right.Kind: '+' })
                                Replacements[pair.Left.Number] = Replacements[pair.Right.Number] = new(pair.Left, pair.Right);
                            if (Split)
                                Add(new(i, pair.Left, pair.Right));
                        }
                    if (!Split)
                        foreach (var line in hunk.Lines)
                            Add(new(i, line));
                }
            Top = new double[Rows.Count + 1];
            int last = File?.Lines.Length ?? patch.Hunks.SelectMany(h => h.Lines.TakeLast(3)).Select(l => Math.Max(l.After ?? 0, l.Before ?? 0)).DefaultIfEmpty(0).Max();
            int digits = Digits = last.ToString().Length;
            NumberWidth = Math.Max(fonts.CodeSize * 5 / 2 + 9, (int)Math.Ceiling(fonts.CodeSize * .66 * digits) + 13);
            var height = Math.Round(
                fonts.CodeSize
                    * (
                        fonts.Spacing switch
                        {
                            CodeSpacing.Compact => 1.45,
                            CodeSpacing.Relaxed => 2,
                            _ => 1.7,
                        }
                    )
            );
            // Keep virtual scroll offsets in sync with .chunkHead in Changes.css.
            for (int i = 0; i < Rows.Count; i++)
                Top[i + 1] = Top[i] + (Rows[i].Header ? 30 : height);
        }

        public (SourceHighlighter, SourceHighlighter) SyntaxAt(int first)
        {
            // Retain lexical state, never the generated controls or token lists.
            int i = first / 128 * 128;
            while (i > 0 && !Syntax.ContainsKey(i))
                i -= 128;
            var old = Syntax.TryGetValue(i, out var saved) ? saved.Old.Copy() : new SourceHighlighter(Path);
            var next = saved.New?.Copy() ?? new SourceHighlighter(Path);
            for (; i < first; i++)
            {
                var row = Rows[i];
                if (row.Header)
                {
                    old = new(Path);
                    next = new(Path);
                }
                else if (row.File != null)
                    next.Advance(row.File);
                else
                {
                    if (row.Left is { Kind: '-' or ' ' } left)
                        old.Advance(left.Characters);
                    if ((Split ? row.Right : row.Left) is { Kind: '+' or ' ' } right)
                        next.Advance(right.Characters);
                }
                if ((i + 1) % 128 == 0)
                    Syntax[i + 1] = (old.Copy(), next.Copy());
            }
            return (old, next);
        }
    }

    Node CodeBody(DiffState state, Change? file)
    {
        var full = state.Full;
        if (full?.Message is { } message)
            return Box("empty", Icon(L.File, 28), T(message, "muted"));
        if (state.Layout == null || state.Layout.File != full || state.Layout.Split != (sideBySide && full == null) || state.Layout.Fonts != prefs.Fonts)
            state.Layout = new(state, sideBySide, prefs.Fonts);
        var layout = state.Layout;
        var rows = layout.Rows;
        var scroll = state.ActiveScroll;
        var diff = state.Patch!;
        var body = Box("column grow scroll codeScroll" + (full != null ? " fullFileBody" : ""));
        body.Key = full == null ? layout.Path + "|" + stagedSide : "fullFile";
        bool compact = sideBySide && full == null && state.Width is > 0 and < 650;
        if (compact)
            body.Class += " tightCode";
        int gutter = compact ? Math.Max(28, layout.NumberWidth - 13) : layout.NumberWidth;
        if (file != null && full == null)
        {
            int numberSize = compact ? Math.Max(11, prefs.Fonts.UiSize - 2) : prefs.Fonts.CodeSize;
            gutter = Math.Max(gutter, (int)Math.Ceiling(numberSize * .63 * layout.Digits) + (compact ? 17 : 24));
        }
        body.Style = $"--number-width:{gutter}px;--file-number-width:{Math.Max(layout.NumberWidth, prefs.Fonts.CodeSize * 4 + 6)}px";
        body.ScrollController = scroll;
        int jump = state.FindJump ?? (state.JumpPending && state.Current >= 0 && state.Current < layout.Changes.Count ? layout.Changes[state.Current] : -1);
        int start = 0,
            end = rows.Count;
        void Space(double height, string key)
        {
            if (height > 0)
                body.Children.Add(new Div { Key = key, Style = FormattableString.Invariant($"height:{height}px;flex-shrink:0") });
        }
        if (layout.Virtual)
        {
            double y = jump >= 0 && jump < rows.Count ? layout.Top[jump] : scroll.OffsetY;
            int first = layout.RowAt(y);
            // Materialise a small overscan on the first paint. A larger
            // buffer is useful only once scrolling has actually started.
            int overscan = first == 0 ? 12 : 36;
            start = Math.Max(0, first - overscan);
            double viewport = scroll.ViewportSize.Height > 0 ? scroll.ViewportSize.Height : HostWindow!.ClientSize.Height;
            end = Math.Min(rows.Count, layout.RowAt(y + viewport) + overscan);
            Space(layout.Top[start], "above");
            state.Limit = rows.Count;
            body.OnScroll = e =>
            {
                if (e.Target != e.CurrentTarget || layout != state.Layout)
                    return;
                if (start > 0 && e.Offset.Y < layout.Top[start + 10] || end < rows.Count && e.Offset.Y + scroll.ViewportSize.Height > layout.Top[end - 10])
                    Invalidate();
            };
        }
        layout.Start = start;
        layout.End = end;
        state.ChangeRows.Clear();
        state.ChangeRows.AddRange(layout.Changes);
        int current = state.Current < 0 || state.Current >= layout.Changes.Count ? -1 : layout.Changes[state.Current];
        var target = state.Current < 0 ? default : diff.Changes[state.Current];
        bool deleted = state.Version!.Deleted;
        int length = deleted ? target.Deleted : target.Added;
        var (before, after) = layout.SyntaxAt(start);
        bool canStage = file != null && full == null && (stagedSide ? file.Index : file.Tree) == 'M' && (layout.SupportsPartial ??= state.Original?.SupportsPartial == true);
        bool partial = canStage && !state.IgnoreSpace;
        for (int i = start; i < end; i++)
        {
            var row = rows[i];
            Div view;
            if (row.File is { } text)
            {
                bool active = current >= 0 && i >= current && i < current + Math.Max(1, length);
                string style =
                    !active ? ""
                    : length == 0 ? (target.After > rows.Count ? " deletedBelow" : " deletedAbove")
                    : deleted ? " minusCell"
                    : " selectedFileLine";
                view = Box("codePair" + (active ? " currentChange" : "") + style, Box("codeCell fileLine", T((i + 1).ToString(), "lineNo"), MarkedLine(state, text, after, i, 0)));
            }
            else if (row.Header)
            {
                int h = row.Hunk;
                bool folded = state.Collapsed.Contains(h);
                view = Box(
                    "chunkHead",
                    Hit(
                        "line grow foldChunk",
                        () =>
                            Update(() =>
                            {
                                if (!state.Collapsed.Add(h))
                                    state.Collapsed.Remove(h);
                                state.Layout = null;
                                state.FindOpen = false;
                                state.Hits.Clear();
                                state.FindJump = null;
                            }),
                        Icon(folded ? L.ChevronRight : L.ChevronDown, 13),
                        T(diff.Hunks[h].Label, "mono grow")
                    ),
                    partial ? Btn(stagedSide ? "取消暂存此块" : "暂存此块", () => StageChunk(file!, h), stagedSide ? L.Minus : L.Plus, "flat accent stageChunk")
                        : canStage ? Btn("仅预览 · 恢复操作", () => ToggleSpace(state), null, "flat accent restoreSpace")
                        : null
                );
                before = new(layout.Path);
                after = new(layout.Path);
            }
            else
            {
                var style = row.Change >= 0 && row.Change == state.Current ? "codePair currentChange" : "codePair";
                // In a narrow split, print identical context once across both columns.
                // Keep the two versions side by side for every actual change.
                if (layout.Split && !(compact && row.Left == row.Right))
                    view = Box(style, Cell(row.Left, false, before), Cell(row.Right, true, after));
                else
                {
                    if (row.Left!.Kind == ' ')
                        before.Advance(row.Left.Characters);
                    view = Box(style, Cell(row.Left, null, row.Left.Kind == '-' ? before : after));
                }
                Node Cell(DiffLine? line, bool? right, SourceHighlighter syntax) => CodeCell(state, line, right, syntax, i, partial);
            }
            if ((i + 1) % 128 == 0)
                layout.Syntax[i + 1] = (before.Copy(), after.Copy());
            view.Key = i;
            body.Children.Add(view);
        }
        if (layout.Virtual)
        {
            Space(layout.Top[^1] - layout.Top[end], "below");
            Root!.RequestAfterLayout(() =>
            {
                if (
                    !IsMounted
                    || state.Layout != layout
                    || layout.Start != start
                    || layout.End != end
                    || scroll.Element is not { } panel
                    || panel.Children.Count <= layout.ElementIndex(end - 1)
                )
                    return;
                int anchor = layout.RowAt(scroll.OffsetY);
                double shift = 0,
                    above = 0;
                for (int i = start; i < end; i++)
                {
                    double height = panel.Children[layout.ElementIndex(i)].BoundingRect.Height;
                    if (height <= 0)
                        return;
                    shift = layout.Top[i] + height - layout.Top[i + 1];
                    layout.Top[i + 1] += shift;
                    if (i < anchor)
                        above = shift;
                }
                if (Math.Abs(shift) > .5)
                {
                    for (int i = end + 1; i < layout.Top.Length; i++)
                        layout.Top[i] += shift;
                    Invalidate();
                }
                if (jump < 0 && Math.Abs(above) > .5)
                    scroll.JumpTo(0, Math.Clamp(scroll.OffsetY + above, 0, Math.Max(0, scroll.MaxOffset.Y)));
            });
        }
        if (state.FindJump is { } result)
        {
            state.FindJump = null;
            ScrollToRow(state, layout, result, state.AnchorOffset);
            state.AnchorOffset = null;
        }
        return body;
    }

    void ScrollToRow(DiffState state, DiffRows layout, int row, double? offset = null)
    {
        var scroll = state.ActiveScroll;
        Root!.RequestAfterLayout(() =>
        {
            if (!IsMounted || state.Layout != layout || scroll.Element is not { } panel || row < layout.Start || row >= layout.End)
                return;
            int index = layout.ElementIndex(row);
            if (index >= panel.Children.Count)
                return;
            double top = scroll.OffsetY + panel.Children[index].BoundingRect.Top - panel.BoundingRect.Top;
            scroll.JumpTo(0, Math.Clamp(top - (offset ?? Math.Min(66, panel.BoundingRect.Height / 4)), 0, Math.Max(0, scroll.MaxOffset.Y)));
        });
    }
}
