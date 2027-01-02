namespace BeautyGit;

public sealed partial class MainPage
{
    sealed partial class PatchReader
    {
        const int HeaderHeight = 36;
        PatchLayout? layout;
        readonly SourceHighlighter plain = new("patch.txt");
        readonly Dictionary<int, (SourceHighlighter Old, SourceHighlighter Next)> checkpoints = [];
        int widest;
        int? wrapAnchor;
        bool initial = true;

        // Leave the Git row numbers stable across folding, switching views and finding text.
        sealed class PatchLayout
        {
            public readonly List<(int File, int Line)> Rows = [];
            public readonly int[] Starts;
            public readonly double[] Top;

            public PatchLayout(FullPatch source, bool raw, HashSet<int> folded, FontPreferences fonts)
            {
                Starts = new int[source.Files.Length];
                for (var i = 0; i < source.Files.Length; i++)
                {
                    var f = source.Files[i];
                    Starts[i] = Rows.Count;
                    if (!raw)
                        Rows.Add((i, -1));
                    if (raw || !folded.Contains(i))
                        for (var j = raw ? f.Start : f.Body; j < f.End; j++)
                            Rows.Add((i, j));
                }
                var rowHeight = Math.Round(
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
                Top = new double[Rows.Count + 1];
                for (var i = 0; i < Rows.Count; i++)
                    Top[i + 1] = Top[i] + (Rows[i].Line < 0 ? HeaderHeight : rowHeight);
            }

            public int RowAt(double y)
            {
                var i = Array.BinarySearch(Top, y);
                return Math.Clamp(i >= 0 ? i : ~i - 1, 0, Rows.Count - 1);
            }
        }

        int HitFile(int line)
        {
            int lo = 0,
                hi = patch.Files.Length;
            while (lo + 1 < hi)
            {
                var mid = (lo + hi) / 2;
                if (patch.Files[mid].Start <= line)
                    lo = mid;
                else
                    hi = mid;
            }
            return lo;
        }

        // Recover multiline strings and comments when the viewport begins mid-hunk.
        (SourceHighlighter, SourceHighlighter) SyntaxAt(int file, int line)
        {
            var f = patch.Files[file];
            var start = line;
            while (start > f.Body && patch.Lines[start - 1].Kind != '@' && !checkpoints.ContainsKey(start))
                start--;
            var old = checkpoints.TryGetValue(start, out var saved) ? saved.Old.Copy() : new SourceHighlighter(f.Path);
            var next = saved.Next?.Copy() ?? new SourceHighlighter(f.Path);
            for (; start < line; start++)
            {
                var entry = patch.Lines[start];
                if (entry.Kind is ' ' or '-')
                    old.Advance(patch.Text(start, false));
                if (entry.Kind is ' ' or '+')
                    next.Advance(patch.Text(start, false));
                if ((start + 1) % 128 == 0)
                    checkpoints[start + 1] = (old.Copy(), next.Copy());
            }
            return (old, next);
        }

        Node Content()
        {
            var scroll = search.Scroll;
            var hit = search.FindJump;
            var file = hit is int n ? HitFile(n) : pendingFile ?? current;
            if (hit != null && !raw && folded.Remove(file))
                layout = null;
            var rows = layout ??= new(patch, raw, folded, page.prefs.Fonts);
            var top = rows.Top;
            // The pinned heading is a sibling of the scroll view. Reserve its height
            // in logical coordinates, but keep the scrollbar track entirely accessible.
            var pinned = raw ? 0 : HeaderHeight;
            var height = scroll.ViewportSize.Height > 0 ? scroll.ViewportSize.Height + pinned : page.HostWindow!.ClientSize.Height;
            double? jump = pendingFile != null || initial ? top[rows.Starts[file]] : null;
            if (wrapAnchor is int saved && saved < rows.Rows.Count)
                jump = top[saved];
            wrapAnchor = null;
            initial = false;
            pendingFile = null;
            search.FindJump = null;
            if (hit is int match)
            {
                var f = patch.Files[file];
                var row = rows.Starts[file] + (raw ? match - f.Start : 1 + match - f.Body);
                jump = Math.Max(top[rows.Starts[file]], top[row] - Math.Max(HeaderHeight, height / 3));
            }
            var y = jump ?? scroll.OffsetY;
            current = rows.Rows[rows.RowAt(y)].File;
            var anchor = rows.RowAt(y);
            var first = Math.Max(raw ? 0 : 1, anchor - 18);
            var end = Math.Min(rows.Rows.Count, rows.RowAt(y + height) + 20);
            var canvas = Box("column grow patchScroll" + (wrap ? " patchWrapped" : ""));
            canvas.ScrollController = scroll;
            canvas.TabIndex = 0;
            canvas.Key = "patchScroll";
            void Space(double size, string key)
            {
                if (size > 0)
                    canvas.Children.Add(new Div { Key = key, Style = FormattableString.Invariant($"height:{size}px") });
            }
            Space(top[first] - pinned, "before");
            var childOffset = canvas.Children.Count - first;
            SourceHighlighter? old = null,
                next = null;
            for (var i = first; i < end; i++)
            {
                var (section, line) = rows.Rows[i];
                Div node;
                if (line < 0)
                    node = Header(section, false);
                else
                {
                    var entry = patch.Lines[line];
                    if (raw || !entry.Code)
                    {
                        if (entry.Kind == '@')
                            old = null;
                        node = CodeLine(line, plain);
                    }
                    else
                    {
                        if (old == null)
                            (old, next) = SyntaxAt(section, line);
                        if (entry.Kind == ' ')
                            old.Advance(patch.Text(line, false));
                        node = CodeLine(line, entry.Kind == '-' ? old : next!);
                    }
                }
                node.Key = i;
                canvas.Children.Add(node);
            }
            // A short last file must still be reachable at the top via the picker.
            double Tail() => Math.Max(0, scroll.ViewportSize.Height + pinned - (top[^1] - top[rows.Starts[^1]]));
            var tail = Tail();
            Space(top[^1] - top[end] + tail, "after");
            if (!wrap && widest > 0)
                canvas.Style = $"--patch-width:{widest}px";
            canvas.OnScroll = e =>
            {
                if (e.Target != e.CurrentTarget || layout != rows)
                    return;
                var at = rows.RowAt(e.Offset.Y);
                if (
                    current != rows.Rows[at].File
                    || first > (raw ? 0 : 1) && at < first + 6
                    || end < rows.Rows.Count && rows.RowAt(e.Offset.Y + scroll.ViewportSize.Height + pinned) >= end - 6
                )
                    page.Invalidate();
            };
            page.Root!.RequestAfterLayout(() =>
            {
                if (page.visiblePatch != this || layout != rows || scroll.Element is not { } panel)
                    return;
                var resize = Math.Abs(Tail() - tail) > .5;
                var above = 0d;
                if (wrap && panel.Children.Count >= end + childOffset)
                {
                    var shift = 0d;
                    for (var i = first; i < end; i++)
                    {
                        var measured = panel.Children[i + childOffset].BoundingRect.Height;
                        if (measured <= 0)
                            return;
                        shift = top[i] + measured - top[i + 1];
                        top[i + 1] += shift;
                        if (i < anchor)
                            above = shift;
                    }
                    if (Math.Abs(shift) > .5)
                    {
                        for (var i = end + 1; i < top.Length; i++)
                            top[i] += shift;
                        resize = true;
                    }
                }
                if (jump != null || Math.Abs(above) > .5)
                {
                    var x = 0d;
                    if (!wrap && hit is int target)
                    {
                        var value = patch.Text(target, raw).ToString().Replace("\t", "    ");
                        var column = search.Hits[search.MatchAt].Offset;
                        x = Math.Max(0, page.CodeTextWidth(value[..Math.Min(column, value.Length)]) - scroll.ViewportSize.Width / 3);
                    }
                    scroll.JumpTo(x, Math.Max(0, y + above));
                    if (resize && jump != null && Math.Abs(scroll.OffsetY - y - above) > 1)
                    {
                        if (hit.HasValue)
                            search.FindJump = hit;
                        else
                            pendingFile = file;
                    }
                }
                if (resize || current != rows.Rows[rows.RowAt(scroll.OffsetY)].File)
                    page.Invalidate();
            });
            return Box("column grow patchViewport", raw ? null : Header(current, true), canvas);
        }

        Div CodeLine(int index, SourceHighlighter syntax)
        {
            var entry = patch.Lines[index];
            var source = patch.Text(index, raw).ToString();
            var code = page.MarkedLine(search, source, syntax, index, 0);
            var gutter = raw ? 40 : 2 * page.prefs.Fonts.CodeSize * 4 + 58;
            if (!wrap && (long)source.Length * page.prefs.Fonts.CodeSize * 4 + gutter > widest)
                widest = Math.Max(widest, page.CodeTextWidth(source.Replace("\t", "    ")) + gutter);
            var css = entry.Kind switch
            {
                '+' => " plusCell",
                '-' => " minusCell",
                '@' => " patchChunk",
                '\0' => " patchMeta",
                _ => "",
            };
            var sign = entry.Kind switch
            {
                '+' => "+",
                '-' => "−",
                _ => "",
            };
            return Box(
                "line patchRow" + css + (raw ? " patchOriginal" : ""),
                raw ? null : T(entry.Before > 0 ? entry.Before.ToString() : "", "lineNo"),
                raw ? null : T(entry.After > 0 ? entry.After.ToString() : "", "lineNo"),
                raw ? null : T(sign, "sign"),
                code
            );
        }
    }
}
