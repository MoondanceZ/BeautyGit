namespace BeautyGit;

public sealed partial class MainPage
{
    enum ContextRow
    {
        None,
        Extra,
        Above,
        Below,
    }

    readonly record struct CodeRow(int Hunk, DiffLine? Left = null, DiffLine? Right = null, string? File = null, ContextRow Context = ContextRow.None)
    {
        public bool Header => Context == ContextRow.None && Left == null && Right == null && File == null;
        public int Change => (Left ?? Right)?.ChangeIndex ?? -1;
    }

    // Both layouts use the same pairing. Compare only lines actually displayed.
    sealed class Replacement(DiffLine old, DiffLine next)
    {
        LineEdit[]? edits;
        public LineEdit[] Edits => edits ??= LineEdit.Highlights(old.Text.Replace("\t", "    "), next.Text.Replace("\t", "    "));
    }

    // Separate logical lines from visual elements. Code lines stay single-line
    // with horizontal scrolling, while hunk headers keep their own fixed height.
    sealed class DiffRows
    {
        public readonly List<CodeRow> Rows = [];
        public readonly List<int> Changes = [];
        public readonly Dictionary<int, Replacement> Replacements = [];
        public readonly bool Split;
        public readonly FullFile? File;
        public readonly bool PlainFile;
        public readonly string Path;
        public readonly FontPreferences Fonts;
        public readonly int NumberWidth,
            Digits;
        public bool? SupportsPartial;
        public Dictionary<int, (SourceHighlighter Old, SourceHighlighter New)> Syntax { get; private set; } = [];
        public double[] Top { get; private set; }
        public int Start,
            End;
        public int TargetRow = -1;
        public bool ActiveRight,
            AllSelected;
        public bool Virtual => Rows.Count > 96;
        readonly List<(int Columns, string Text)> leftCandidates = [];
        readonly List<(int Columns, string Text)> rightCandidates = [];
        public int? LeftTextWidth { get; private set; }
        public int? RightTextWidth { get; private set; }
        public double LeftOffsetX,
            RightOffsetX;
        public int ViewportWidth,
            VerticalBarWidth;
        public HorizontalDrag? HDrag;

        public sealed class HorizontalDrag(bool right, Element source, long pointer, double startX, double initialOffset, double maxOffset, double travel)
        {
            public readonly bool Right = right;
            public readonly Element Source = source;
            public readonly long Pointer = pointer;
            public readonly double StartX = startX;
            public readonly double InitialOffset = initialOffset;
            public readonly double MaxOffset = maxOffset;
            public readonly double Travel = travel;
        }

        // A cached layout is an unmeasured template. Share its logical rows,
        // but keep scroll state, measured width and syntax checkpoints local to the view.
        public DiffRows NewView()
        {
            var copy = (DiffRows)MemberwiseClone();
            copy.Top = (double[])Top.Clone();
            copy.Syntax = [];
            copy.LeftOffsetX = 0;
            copy.RightOffsetX = 0;
            copy.ViewportWidth = 0;
            copy.VerticalBarWidth = 0;
            copy.HDrag = null;
            return copy;
        }

        static int VisualColumns(string text)
        {
            var columns = 0;
            foreach (var ch in text)
                columns +=
                    ch == '\t' ? 4
                    : ch >= 0x1100 ? 2
                    : 1;
            return columns;
        }

        static void TrackCandidate(List<(int Columns, string Text)> list, string? text)
        {
            if (string.IsNullOrEmpty(text))
                return;
            var columns = VisualColumns(text);
            if (list.Count < 4)
            {
                list.Add((columns, text));
                return;
            }
            var minIndex = 0;
            for (var i = 1; i < list.Count; i++)
                if (list[i].Columns < list[minIndex].Columns)
                    minIndex = i;
            if (columns > list[minIndex].Columns)
                list[minIndex] = (columns, text);
        }

        public void EnsureMeasured(Func<string, int> measure)
        {
            if (LeftTextWidth != null)
                return;
            int MaxOf(List<(int Columns, string Text)> items)
            {
                var max = 0;
                foreach (var (_, text) in items)
                    max = Math.Max(max, measure(text.Replace("\t", "    ")));
                return max;
            }
            LeftTextWidth = MaxOf(leftCandidates);
            RightTextWidth = Split ? MaxOf(rightCandidates) : 0;
        }

        public int ElementIndex(int row) => row - Start + (Start == 0 ? 0 : 1);

        public string? SelectedCode()
        {
            if (File != null)
                return string.Join(Environment.NewLine, File.Lines);
            var text = new System.Text.StringBuilder();
            var first = true;
            foreach (var row in Rows)
            {
                var line = ActiveRight ? row.Right : row.Left;
                if (line == null || line.Kind == '\\')
                    continue;
                if (!first)
                    text.AppendLine();
                text.Append(line.Characters);
                first = false;
            }
            return first ? null : text.ToString();
        }

        public int RowAt(double y)
        {
            var index = Array.BinarySearch(Top, y);
            return Math.Clamp(index < 0 ? ~index - 1 : index, 0, Rows.Count - 1);
        }

        public DiffRows(DiffState state, bool parallel, FontPreferences fonts)
            : this(state.Version!, state.Patch!, state.Full, state.Collapsed, parallel, fonts, state.Context) { }

        public DiffRows(FileVersion version, PatchView patch, FullFile? full, HashSet<int>? collapsed, bool parallel, FontPreferences fonts, HunkContext? context = null)
        {
            Path = version.Path;
            Fonts = fonts;
            File = full;
            Split = parallel && File == null;
            PlainFile = File != null && patch.Hunks.Length == 0;
            void Add(CodeRow row)
            {
                if (row.Change == Changes.Count)
                    Changes.Add(Rows.Count);
                Rows.Add(row);
                TrackCandidate(leftCandidates, row.Left?.Text ?? row.File);
                TrackCandidate(rightCandidates, row.Right?.Text);
            }
            var lastContextLine = 0;
            void AddContext(int index, DiffHunk hunk, bool above)
            {
                if (File != null || context == null)
                    return;
                var bounds = context.Bounds(hunk);
                if (!bounds.Expanded)
                    return;
                if (above && bounds.AvailableAbove > 0)
                    Rows.Add(new(index, Context: ContextRow.Above));
                foreach (var line in context.Lines(hunk, above))
                {
                    lastContextLine = Math.Max(lastContextLine, Math.Max(line.Before ?? 0, line.After ?? 0));
                    Add(new(index, line, Split ? line : null, Context: ContextRow.Extra));
                }
                if (!above && bounds.AvailableBelow > 0)
                    Rows.Add(new(index, Context: ContextRow.Below));
            }
            if (File != null)
            {
                if (PlainFile)
                    foreach (var text in File.Lines)
                        Add(new(-1, File: text));
                else
                    foreach (var line in patch.FullLines(File.Lines, version.Deleted))
                        Add(new(-1, line));
            }
            for (var i = 0; i < patch.Hunks.Length; i++)
            {
                var hunk = patch.Hunks[i];
                if (File == null)
                {
                    var header = Rows.Count;
                    Rows.Add(new(i));
                    if (collapsed?.Contains(i) == true)
                    {
                        while (Changes.Count < patch.Changes.Length && patch.Changes[Changes.Count].Hunk == i)
                            Changes.Add(header);
                        continue;
                    }
                }
                AddContext(i, hunk, above: true);
                if (Split || patch.Added > 0 && patch.Deleted > 0)
                    foreach (var pair in hunk.SideBySide())
                    {
                        if (pair is { Left.Kind: '-', Right.Kind: '+' })
                            Replacements[pair.Left.Number] = Replacements[pair.Right.Number] = new(pair.Left, pair.Right);
                        if (Split)
                            Add(new(i, pair.Left, pair.Right));
                    }
                if (!Split && File == null)
                    foreach (var line in hunk.Lines)
                        Add(new(i, line));
                AddContext(i, hunk, above: false);
            }
            Top = new double[Rows.Count + 1];
            var last = File != null ? Rows.Count : patch.Hunks.SelectMany(h => h.Lines.TakeLast(3)).Select(l => Math.Max(l.After ?? 0, l.Before ?? 0)).DefaultIfEmpty(0).Max();
            var digits = Digits = Math.Max(last, lastContextLine).ToString().Length;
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
            for (var i = 0; i < Rows.Count; i++)
                Top[i + 1] =
                    Top[i]
                    + (
                        Rows[i].Header ? 30
                        : Rows[i].Context is ContextRow.Above or ContextRow.Below ? 26
                        : height
                    );
        }

        public (SourceHighlighter, SourceHighlighter) SyntaxAt(int first)
        {
            // Retain lexical state, never the generated controls or token lists.
            var i = first / 128 * 128;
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

    int CodeTextWidth(string text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;
        var style = new AwAUI.Text.ParagraphStyle
        {
            WhiteSpace = AwAUI.Text.WhiteSpace.Pre,
            TextStyle = new AwAUI.Text.TextStyle
            {
                FontFamilies = Family(prefs.Fonts.CodeFamily, true) is { Length: > 0 } face ? [face, "Consolas", "Microsoft YaHei UI"] : ["Consolas", "Microsoft YaHei UI"],
                FontSize = prefs.Fonts.CodeSize,
            },
        };
        return (int)Math.Ceiling(Root!.TextEngine!.CreateLayout(text, style, float.PositiveInfinity).MaxIntrinsicWidth);
    }

    // AwAUI's default SelectAll spans the whole window. Keep the selection on
    // logical rows so scrolling a virtualized diff cannot drop offscreen lines.
    void BindCodeSelection(Div body, DiffRows layout)
    {
        body.TabIndex = 0;
        if (layout.AllSelected)
            body.Class +=
                !layout.Split ? " allCode"
                : layout.ActiveRight ? " allRight"
                : " allLeft";

        void Clear()
        {
            if (layout.AllSelected)
                Update(() => layout.AllSelected = false);
        }
        body.OnBlur = _ => Clear();
        body.OnPointerDownCapture = e =>
        {
            if (e.Button != PointerButtons.Left)
                return;
            if (layout.TargetRow >= 0)
                Update(() => layout.TargetRow = -1);
            Clear();
            for (var el = e.Target; el != null && el != e.CurrentTarget; el = el.Parent)
                if (el.HasClass("codeCell"))
                {
                    layout.ActiveRight = el.HasClass("rightCell");
                    break;
                }
        };
    }

    Node CodeBody(DiffState state, Change? file)
    {
        var full = state.Full;
        if (full?.Message is { } message)
            return Box("empty", Icon(L.File, 28), T(message, "muted"));
        visibleDiff = state;
        if (state.Layout == null || state.Layout.File != full || state.Layout.Split != (sideBySide && full == null) || state.Layout.Fonts != prefs.Fonts)
            state.Layout = new(state, sideBySide, prefs.Fonts);
        var layout = state.Layout;
        if (full is { RevealFirst: true })
        {
            full.RevealFirst = false;
            if (layout.Changes.Count > 0)
                state.FindJump = layout.Changes[0];
        }
        layout.EnsureMeasured(CodeTextWidth);
        var rows = layout.Rows;
        var scroll = state.ActiveScroll;
        var diff = state.Patch!;
        var body = Box("column grow scroll codeScroll" + (full != null ? " fullFileBody" : ""));
        BindCodeSelection(body, layout);
        body.Key = full == null ? layout.Path + "|" + stagedSide : "fullFile";
        var compact = sideBySide && full == null && state.Width is > 0 and < 650;
        if (compact)
            body.Class += " tightCode";
        var gutter = compact ? Math.Max(28, layout.NumberWidth - 13) : layout.NumberWidth;
        if (file != null && full == null)
        {
            var numberSize = compact ? Math.Max(11, prefs.Fonts.UiSize - 2) : prefs.Fonts.CodeSize;
            gutter = Math.Max(gutter, (int)Math.Ceiling(numberSize * .63 * layout.Digits) + (compact ? 17 : 24));
        }
        var fileGutter = Math.Max(layout.NumberWidth, prefs.Fonts.CodeSize * 4 + 6);
        var totalWidth = layout.ViewportWidth > 0 ? layout.ViewportWidth : Math.Max(1, state.Width > 0 ? state.Width : 600);
        var leftWidth = layout.Split ? DiffSplitWidth(totalWidth) : totalWidth;
        var rightWidth = layout.Split ? Math.Max(1, totalWidth - leftWidth) : 0;
        var signWidth = compact ? 14 : (NarrowWindow ? 17 : 23);
        var padRight = compact ? 2 : 6;
        const int TextTailPadding = 20;
        var leftClip = layout.Split
            ? Math.Max(1, leftWidth - 1 - gutter - signWidth - padRight)
            : Math.Max(1, totalWidth - (layout.PlainFile ? fileGutter + 10 + padRight : gutter * 2 + signWidth + padRight));
        var rightClip = layout.Split ? Math.Max(1, rightWidth - gutter - signWidth - padRight) : 0;
        var leftOverflow = Math.Max(0, (layout.LeftTextWidth ?? 0) + TextTailPadding - leftClip);
        var rightOverflow = layout.Split ? Math.Max(0, (layout.RightTextWidth ?? 0) + TextTailPadding - rightClip) : 0;
        layout.LeftOffsetX = Math.Clamp(layout.LeftOffsetX, 0, leftOverflow);
        layout.RightOffsetX = Math.Clamp(layout.RightOffsetX, 0, rightOverflow);
        bool SyncHorizontal(double target)
        {
            var nextLeft = Math.Clamp(Math.Round(target), 0, leftOverflow);
            var nextRight = layout.Split ? Math.Clamp(Math.Round(target), 0, rightOverflow) : 0;
            if (Math.Abs(nextLeft - layout.LeftOffsetX) < 0.5 && Math.Abs(nextRight - layout.RightOffsetX) < 0.5)
                return false;
            layout.LeftOffsetX = nextLeft;
            layout.RightOffsetX = nextRight;
            return true;
        }
        body.Style = FormattableString.Invariant(
            $"--number-width:{gutter}px;--file-number-width:{fileGutter}px;--diff-left-width:{leftWidth}px;--diff-scroll-left:{-layout.LeftOffsetX:0.##}px;--diff-scroll-right:{-layout.RightOffsetX:0.##}px"
        );
        body.ScrollController = scroll;
        body.OnWheel = e =>
        {
            if (e.DefaultPrevented || panelDrag != null)
                return;
            var horizontal = Math.Abs(e.DeltaX) > 0.01 || (e.Modifiers.HasFlag(KeyModifiers.Shift) && Math.Abs(e.DeltaY) > 0.01);
            if (!horizontal)
                return;
            var max = layout.Split ? Math.Max(leftOverflow, rightOverflow) : leftOverflow;
            if (max <= 0)
                return;
            double raw = Math.Abs(e.DeltaX) > Math.Abs(e.DeltaY) ? e.DeltaX : e.DeltaY;
            if (raw == 0 || !double.IsFinite(raw))
                return;
            var rightSide = layout.Split && scroll.Element is { } view && e.Position.X >= view.BoundingRect.Left + leftWidth;
            double scale = e.DeltaMode switch
            {
                WheelDeltaMode.Line => WheelDeltas.PixelsPerLine,
                WheelDeltaMode.Page => rightSide ? rightClip : leftClip,
                _ => 1,
            };
            var currentX = layout.Split ? Math.Max(layout.LeftOffsetX, layout.RightOffsetX) : layout.LeftOffsetX;
            var nextX = Math.Clamp(Math.Round(currentX + raw * scale), 0, max);
            e.PreventDefault();
            e.StopPropagation();
            if (SyncHorizontal(nextX))
                Invalidate();
        };
        var jump = state.FindJump ?? (state.JumpPending && state.Current >= 0 && state.Current < layout.Changes.Count ? layout.Changes[state.Current] : -1);
        int start = 0,
            end = rows.Count;
        void Space(double height, string key)
        {
            if (height > 0)
                body.Children.Add(new Div { Key = key, Style = FormattableString.Invariant($"height:{height}px;flex-shrink:0") });
        }
        if (layout.Virtual)
        {
            var y = jump >= 0 && jump < rows.Count ? layout.Top[jump] : scroll.OffsetY;
            var first = layout.RowAt(y);
            // Materialise a small overscan on the first paint. A larger
            // buffer is useful only once scrolling has actually started.
            var overscan = first == 0 ? 12 : 36;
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
        var (before, after) = layout.SyntaxAt(start);
        var canStage = file != null && full == null && (stagedSide ? file.Index : file.Tree) == 'M' && (layout.SupportsPartial ??= state.Original?.SupportsPartial == true);
        var partial = canStage && !state.IgnoreSpace;
        for (var i = start; i < end; i++)
        {
            var row = rows[i];
            Div view;
            if (row.File is { } text)
            {
                view = Box("codePair", Box("codeCell fileLine", T((i + 1).ToString(), "lineNo"), Box("codeClip", MarkedLine(state, text, after, i, 0))));
            }
            else if (row.Context is ContextRow.Above or ContextRow.Below)
                view = ContextEdge(state, row.Hunk, row.Context);
            else if (row.Header)
            {
                var h = row.Hunk;
                var folded = state.Collapsed.Contains(h);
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
                                state.ResetFind();
                            }),
                        Icon(folded ? L.ChevronRight : L.ChevronDown, 13),
                        T(diff.Hunks[h].Label, "mono grow")
                    ),
                    folded ? null : ContextButtons(state, h),
                    partial ? Btn(stagedSide ? Strings.UnstageHunk : Strings.StageHunk, () => StageChunk(file!, h), stagedSide ? L.Minus : L.Plus, "flat accent stageChunk")
                        : canStage ? Btn(Strings.PreviewOnlyEnableActions, () => ToggleSpace(state), null, "flat accent restoreSpace")
                        : null
                );
                before = new(layout.Path);
                after = new(layout.Path);
            }
            else
            {
                var style = row.Change >= 0 && row.Change == state.Current ? "codePair currentChange" : "codePair";
                if (row.Context == ContextRow.Extra)
                    style += " contextCode";
                if (layout.Split)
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
            if (layout.TargetRow == i)
                view.Class += " currentChange lineTarget" + (full != null ? " selectedFileLine" : "");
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
                var anchor = layout.RowAt(scroll.OffsetY);
                double shift = 0,
                    above = 0;
                for (var i = start; i < end; i++)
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
                    for (var i = end + 1; i < layout.Top.Length; i++)
                        layout.Top[i] += shift;
                    Invalidate();
                }
                if (jump < 0 && Math.Abs(above) > .5)
                    scroll.JumpTo(0, Math.Clamp(scroll.OffsetY + above, 0, Math.Max(0, scroll.MaxOffset.Y)));
            });
        }
        Root!.RequestAfterLayout(() =>
        {
            if (!IsMounted || state.Layout != layout || scroll.Element is not { } panel)
                return;
            var viewport = (int)Math.Round(scroll.ViewportSize.Width);
            if (viewport <= 0)
                viewport = (int)Math.Round(panel.BoundingRect.Width);
            var verticalBar = Math.Max(0, (int)Math.Round(panel.BoundingRect.Width - scroll.ViewportSize.Width));
            if (viewport > 0 && (Math.Abs(viewport - layout.ViewportWidth) >= 1 || verticalBar != layout.VerticalBarWidth))
            {
                layout.ViewportWidth = viewport;
                layout.VerticalBarWidth = verticalBar;
                Invalidate();
            }
            if (layout.HDrag is { } drag && !drag.Source.HasPointerCapture(drag.Pointer))
            {
                layout.HDrag = null;
                Invalidate();
            }
        });
        if (state.FindJump is { } result)
        {
            state.FindJump = null;
            ScrollToRow(state, layout, result, state.AnchorOffset);
            state.AnchorOffset = null;
            if (state.FindOpen && state.MatchAt >= 0 && state.MatchAt < state.Hits.Count)
            {
                var hit = state.Hits[state.MatchAt];
                if (hit.Row == result && hit.Row >= 0 && hit.Row < rows.Count)
                {
                    var rightSide = layout.Split && hit.Side == 1;
                    var rowText = rows[hit.Row].File ?? (rightSide ? rows[hit.Row].Right?.Text : rows[hit.Row].Left?.Text);
                    if (rowText != null)
                    {
                        var expanded = rowText.Replace("\t", "    ");
                        var prefixLen = Math.Clamp(hit.Offset, 0, expanded.Length);
                        var hitStart = CodeTextWidth(expanded[..prefixLen]);
                        var hitEnd = CodeTextWidth(expanded[..Math.Min(expanded.Length, prefixLen + state.Query.Length)]);
                        var clip = rightSide ? rightClip : leftClip;
                        var max = rightSide ? rightOverflow : leftOverflow;
                        var currentX = rightSide ? layout.RightOffsetX : layout.LeftOffsetX;
                        if (max > 0 && (hitStart < currentX || hitEnd > currentX + clip))
                        {
                            double nextX = Math.Clamp(Math.Max(0, hitStart - Math.Min(80, clip / 4)), 0, max);
                            SyncHorizontal(nextX);
                            body.Style = FormattableString.Invariant(
                                $"--number-width:{gutter}px;--file-number-width:{fileGutter}px;--diff-left-width:{leftWidth}px;--diff-scroll-left:{-layout.LeftOffsetX:0.##}px;--diff-scroll-right:{-layout.RightOffsetX:0.##}px"
                            );
                        }
                    }
                }
            }
        }
        Div HorizontalBar(string css, int barWidth, int clipWidth, int overflow, bool rightSide)
        {
            const double Pad = 4;
            var inner = Math.Max(0, barWidth - Pad * 2);
            var offset = rightSide ? layout.RightOffsetX : layout.LeftOffsetX;
            void SetOffset(double next)
            {
                if (SyncHorizontal(Math.Clamp(next, 0, overflow)))
                    Invalidate();
            }
            Div? thumb = null;
            double thumbWidth = 0,
                travel = 0;
            if (overflow > 0 && inner > 16)
            {
                double totalContent = clipWidth + overflow;
                thumbWidth = Math.Clamp(Math.Round(inner * clipWidth / totalContent), Math.Min(28, inner), inner);
                travel = Math.Max(0, inner - thumbWidth);
                var thumbLeft = Pad + (travel > 0 ? travel * (offset / overflow) : 0);
                var dragging = layout.HDrag is { } d && d.Right == rightSide;
                thumb = new Div
                {
                    Class = "diffHThumb " + (rightSide ? "rightHThumb" : "leftHThumb") + (dragging ? " dragging" : ""),
                    Style = FormattableString.Invariant($"left:{thumbLeft:0.##}px;width:{thumbWidth:0.##}px"),
                };
                thumb.OnPointerDown = e =>
                {
                    if (e.Button != PointerButtons.Left || busy != "" || panelDrag != null || travel <= 0)
                        return;
                    var source = e.CurrentTarget!;
                    layout.HDrag = new(rightSide, source, e.PointerId, e.Position.X, rightSide ? layout.RightOffsetX : layout.LeftOffsetX, overflow, travel);
                    source.SetPointerCapture(e.PointerId);
                    e.StopPropagation();
                    Invalidate();
                };
                void MoveThumb(PointerEvent e, bool finish)
                {
                    if (layout.HDrag is not { } drag || drag.Pointer != e.PointerId || drag.Right != rightSide)
                        return;
                    var delta = (e.Position.X - drag.StartX) * drag.MaxOffset / drag.Travel;
                    SetOffset(drag.InitialOffset + delta);
                    if (finish)
                    {
                        layout.HDrag = null;
                        if (drag.Source.HasPointerCapture(drag.Pointer))
                            drag.Source.ReleasePointerCapture(drag.Pointer);
                        Invalidate();
                    }
                    e.StopPropagation();
                }
                thumb.OnPointerMove = e => MoveThumb(e, false);
                thumb.OnPointerUp = e => MoveThumb(e, true);
                thumb.OnPointerCancel = e =>
                {
                    if (layout.HDrag is { } drag && drag.Pointer == e.PointerId)
                    {
                        layout.HDrag = null;
                        if (drag.Source.HasPointerCapture(drag.Pointer))
                            drag.Source.ReleasePointerCapture(drag.Pointer);
                        Invalidate();
                    }
                };
            }
            var track = Box("diffHTrack " + css, thumb);
            track.Key = (full == null ? layout.Path + "|" + stagedSide + "|" + layout.Split : "fullFile") + (rightSide ? "|R" : "|L");
            track.OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Left || overflow <= 0 || travel <= 0 || e.CurrentTarget is not { } el)
                    return;
                var localX = e.Position.X - el.BoundingRect.Left - Pad - thumbWidth / 2;
                SetOffset(localX * overflow / travel);
                e.StopPropagation();
            };
            track.OnWheel = e =>
            {
                var max = layout.Split ? Math.Max(leftOverflow, rightOverflow) : leftOverflow;
                if (max <= 0 || e.DefaultPrevented)
                    return;
                double raw = Math.Abs(e.DeltaX) > Math.Abs(e.DeltaY) ? e.DeltaX : e.DeltaY;
                if (raw == 0 || !double.IsFinite(raw))
                    return;
                double scale = e.DeltaMode switch
                {
                    WheelDeltaMode.Line => WheelDeltas.PixelsPerLine,
                    WheelDeltaMode.Page => clipWidth,
                    _ => 1,
                };
                var currentX = layout.Split ? Math.Max(layout.LeftOffsetX, layout.RightOffsetX) : layout.LeftOffsetX;
                if (SyncHorizontal(Math.Clamp(currentX + raw * scale, 0, max)))
                    Invalidate();
                e.PreventDefault();
                e.StopPropagation();
            };
            return track;
        }
        Div? scrollRow = null;
        if (leftOverflow > 0 || rightOverflow > 0)
        {
            var corner = layout.VerticalBarWidth > 0 ? new Div { Class = "diffHCorner", Style = $"width:{layout.VerticalBarWidth}px" } : null;
            scrollRow = layout.Split
                ? Box(
                    "diffScrollRow",
                    HorizontalBar("leftHScroll", Math.Max(1, leftWidth - 1), leftClip, leftOverflow, false),
                    HorizontalBar("rightHScroll", rightWidth, rightClip, rightOverflow, true),
                    corner
                )
                : Box("diffScrollRow", HorizontalBar("singleHScroll", totalWidth, leftClip, leftOverflow, false), corner);
            scrollRow.Style = $"--diff-left-width:{leftWidth}px";
        }
        Div? splitter = null;
        if (layout.Split)
        {
            splitter = Splitter(Panel.DiffSplit);
            splitter.Style = $"left:{leftWidth}px";
        }
        var stage = Box("column grow splitStage", body, splitter);
        return Box("column grow diffBody", stage, scrollRow);
    }

    void ScrollToRow(DiffState state, DiffRows layout, int row, double? offset = null)
    {
        var scroll = state.ActiveScroll;
        Root!.RequestAfterLayout(() =>
        {
            if (!IsMounted || state.Layout != layout || scroll.Element is not { } panel || row < layout.Start || row >= layout.End)
                return;
            var index = layout.ElementIndex(row);
            if (index >= panel.Children.Count)
                return;
            var top = scroll.OffsetY + panel.Children[index].BoundingRect.Top - panel.BoundingRect.Top;
            scroll.JumpTo(0, Math.Clamp(top - (offset ?? Math.Min(66, panel.BoundingRect.Height / 4)), 0, Math.Max(0, scroll.MaxOffset.Y)));
        });
    }
}
