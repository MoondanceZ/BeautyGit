namespace BeautyGit;

public sealed partial class MainPage
{
    DiffState? visibleDiff;

    readonly record struct CodeMatch(int Row, int Side, int Offset);

    bool DiffKey(KeyEvent e)
    {
        if (visibleDiff is not { } state || dialog != null && dialogKind != DialogKind.Compare || state.Layout == null)
            return false;
        var layout = state.Layout;
        var codeFocused = state.ActiveScroll.Element?.IsFocused == true;
        if (codeFocused && e.Modifiers == KeyModifiers.Control && e.PhysicalKey == PhysicalKey.KeyA)
        {
            Root!.Selection.Clear();
            Update(() => layout.AllSelected = true);
        }
        else if (codeFocused && layout.AllSelected && e.Modifiers == KeyModifiers.Control && e.PhysicalKey == PhysicalKey.KeyC)
        {
            if (layout.SelectedCode() is { } text)
                RunReadOnly(Strings.CopyCode, () => CopyToClipboard(text));
        }
        else if (codeFocused && layout.AllSelected && e.Key == "Escape")
            Update(() => layout.AllSelected = false);
        else if (e.Modifiers == KeyModifiers.Control && (e.PhysicalKey == PhysicalKey.KeyG || e.Key.Equals("f", StringComparison.OrdinalIgnoreCase)))
        {
            Update(() =>
            {
                if (!state.FindOpen)
                    state.BeforeFind = Root!.FocusManager.FocusedElement is { } source ? new(source) : null;
                state.FindOpen = true;
                if (e.PhysicalKey == PhysicalKey.KeyG)
                {
                    state.GoTo ??= new(state.Full?.Lines.Length);
                    state.Hits.Clear();
                    state.FindJump = null;
                    return;
                }
                state.GoTo = null;
                layout.TargetRow = -1;
                if (state.Full == null && state.Collapsed.Count > 0)
                {
                    state.Collapsed.Clear();
                    state.Layout = new(state, sideBySide, prefs.Fonts);
                }
                FindCode(state, state.Query);
            });
            Root!.RequestAfterLayout(() =>
            {
                if (state.FindOpen && state.Input.Current is InputElement input && input.Focus())
                    input.SelectAll();
            });
        }
        else if (e.Key == "Escape" && state.FindOpen)
            CloseFind(state);
        else if (e.Key == "Escape" && state.Selected.Count > 0)
            Update(() =>
            {
                state.Selected.Clear();
                state.Anchor = -1;
            });
        else if (e.Key == "Escape" && DismissContext(state))
            Invalidate();
        else if (state.FindOpen && e.Key == "F3")
            StepFind(state, e.Modifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
        else
            return false;
        e.StopPropagation();
        e.PreventDefault();
        return true;
    }

    void CloseFind(DiffState state) =>
        Update(() =>
        {
            if (
                state.Input.Current?.Parent is { } bar
                && Root!.FocusManager.FocusedElement is { } focused
                && bar.IsInclusiveAncestorOf(focused)
                && state.BeforeFind?.TryGetTarget(out var source) == true
                && source.Root == Root
            )
                source.Focus(new FocusOptions { PreventScroll = true });
            state.ResetFind();
        });

    sealed class LinePrompt(int? count)
    {
        public string Query = "";
        public int? Count = count;
        public int Line => TargetLine(Query, Count);
    }

    void JumpToLine(DiffState state, LinePrompt prompt)
    {
        var line = prompt.Line;
        if (line == 0 || state.GoTo != prompt || state.Layout is not { } layout)
            return;
        void Reveal(int row)
        {
            state.ResetFind();
            state.Current = -1;
            state.JumpPending = false;
            state.FindJump = layout.TargetRow = row;
            Invalidate();
            Root!.RequestAfterLayout(() =>
            {
                if (visibleDiff == state && state.Layout == layout && !state.FindOpen)
                    state.ActiveScroll.Element?.Focus(new FocusOptions { PreventScroll = true });
            });
        }
        var version = state.Version!;
        void RevealFileLine()
        {
            var row = layout.PlainFile ? line - 1 : layout.Rows.FindIndex(row => (version.Deleted ? row.Left?.Before : row.Left?.After) == line);
            if (row >= 0)
                Reveal(row);
        }
        if (state.Full != null)
        {
            RevealFileLine();
            return;
        }

        var patch = state.Patch!;
        // Use source line numbers, not visual rows (headers and paired edits change the index).
        int? Number(DiffLine? item) => version.Deleted ? item?.Before : item?.After;
        var folded = state.Collapsed.FirstOrDefault(h => patch.Hunks[h].Lines.Any(item => Number(item) == line), -1);
        if (folded >= 0)
        {
            state.Collapsed.Remove(folded);
            layout = state.Layout = new(state, sideBySide, prefs.Fonts);
        }
        var index = layout.Rows.FindIndex(row => Number(version.Deleted ? row.Left : row.Right ?? row.Left) == line);
        if (index >= 0)
        {
            Reveal(index);
            return;
        }

        // Only read the snapshot when the requested line is outside the patch.
        ReadView(
            (source, ct) => source.ReadFile(version, ct),
            result =>
            {
                if (visibleDiff != state || state.GoTo != prompt || prompt.Line != line || state.Layout != layout)
                    return;
                if (result.Message != null)
                {
                    NotifyError(result.Message);
                    return;
                }
                var full = new FullFile(result, state.Scroll.OffsetY);
                prompt.Count = full.Lines.Length;
                if (line > full.Lines.Length)
                    return;
                state.Full = full;
                layout = state.Layout = new(state, sideBySide, prefs.Fonts);
                RevealFileLine();
            }
        );
    }

    Node DiffLineBar(DiffState state, LinePrompt prompt)
    {
        var valid = prompt.Line > 0;
        var input = new Input
        {
            Key = "diffLine",
            Ref = state.Input,
            Class = "searchInput grow codeFindInput",
            Placeholder = Strings.GoToLine,
            AriaLabel = Strings.GoToLine,
            Value = prompt.Query,
            OnInput = e => Update(() => prompt.Query = e.Value),
            OnKeyDown = e =>
            {
                if (e.IsComposing || e.Key != "Enter")
                    return;
                e.PreventDefault();
                e.StopPropagation();
                JumpToLine(state, prompt);
            },
        };
        var hint =
            prompt.Count is { } count ? $"1 – {count}"
            : state.Version!.Deleted ? Strings.OldLineNumber
            : Strings.NewLineNumber;
        return Box(
            "line diffTools lineSearch",
            input,
            T(hint, !valid && prompt.Query.Length > 0 ? "tiny error" : "tiny muted"),
            valid ? Tool(L.Check, Strings.GoEnter, () => JumpToLine(state, prompt), "goToLine") : Box("tool disabledJump", Icon(L.Check, 16)),
            Tool(L.X, Strings.CancelEsc, () => CloseFind(state), "closeLine")
        );
    }

    static void ScanCode(DiffState state, ReadOnlySpan<char> source, int row, int side)
    {
        var query = state.Query;
        if (query.Length == 0)
            return;
        // Columns are displayed with four spaces per tab. For ordinary
        // searches only count tabs preceding a hit, without expanding lines.
        var tabs = source.Contains('\t');
        if (tabs && (query.Contains(' ') || query.Contains('\t')))
        {
            source = source.ToString().Replace("\t", "    ");
            tabs = false;
        }
        var column = 0;
        while (source.Length >= query.Length)
        {
            var found = source.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
                break;
            column += found + (tabs ? 3 * source[..found].Count('\t') : 0);
            state.Hits.Add(new(row, side, column));
            column += query.Length;
            source = source[(found + query.Length)..];
        }
    }

    void FindCode(DiffState state, string query)
    {
        state.Query = query;
        state.Hits.Clear();
        state.MatchAt = 0;
        state.FindJump = null;
        if (string.IsNullOrEmpty(query) || state.Layout == null)
            return;
        var rows = state.Layout.Rows;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.File != null)
                ScanCode(state, row.File, i, 0);
            else if (row.Left != null)
                ScanCode(state, row.Left.Characters, i, 0);
            if (row.Right != null && row.Right != row.Left)
                ScanCode(state, row.Right.Characters, i, 1);
        }
        if (state.Hits.Count > 0)
            state.FindJump = state.Hits[0].Row;
    }

    void StepFind(DiffState state, int delta) =>
        Update(() =>
        {
            var count = state.Hits.Count;
            if (count == 0)
                return;
            state.MatchAt = (state.MatchAt + delta + count) % count;
            state.FindJump = state.Hits[state.MatchAt].Row;
        });

    Node FindBar(DiffState state, Action<string>? searchPatch = null)
    {
        if (state.GoTo != null)
            return DiffLineBar(state, state.GoTo);
        var input = new Input
        {
            Key = "diffFind",
            Ref = state.Input,
            Class = "searchInput grow codeFindInput",
            Placeholder = searchPatch == null ? Strings.FindInCode : Strings.PatchSearch,
            Value = state.Query,
            OnInput = e =>
                Update(() =>
                {
                    if (searchPatch == null)
                        FindCode(state, e.Value);
                    else
                        searchPatch(e.Value);
                }),
        };
        input.OnKeyDown = e =>
        {
            if (e.IsComposing || e.Key != "Enter")
                return;
            e.PreventDefault();
            e.StopPropagation();
            StepFind(state, e.Modifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
        };
        var count = state.Hits.Count;
        return Box(
            "line diffTools",
            Icon(L.Search, 14, "muted"),
            input,
            T(
                count > 0 ? $"{state.MatchAt + 1} / {count}"
                    : state.Query.Length > 0 ? Strings.NoResults
                    : "",
                "tiny muted"
            ),
            Tool(L.ArrowUp, Strings.PreviousMatch, () => StepFind(state, -1), "prevMatch"),
            Tool(L.ArrowDown, Strings.NextMatch, () => StepFind(state, 1), "nextMatch"),
            Tool(L.X, Strings.CloseFind, () => CloseFind(state), "closeFind")
        );
    }

    static readonly Color AddedEdit = Color.Parse("#a7ead0"),
        RemovedEdit = Color.Parse("#ffc2cc"),
        NightAddedEdit = Color.Parse("#23564c"),
        NightRemovedEdit = Color.Parse("#6a3345");
    static readonly Color FindHit = Color.Parse("#ffe79b"),
        FindCurrent = Color.Parse("#ffb761"),
        FindInk = Color.Parse("#342412");

    Text MarkedLine(DiffState state, string source, SourceHighlighter syntax, int row, int side, DiffLine? line = null)
    {
        var edits = line is { Number: >= 0 } ? state.Layout!.Replacements.GetValueOrDefault(line.Number)?.Edits : null;
        var find = state.FindOpen && state.Hits.Count > 0 && state.Query.Length > 0;
        if (!find && edits is not { Length: > 0 })
            return SourceLine(source, syntax);

        var value = source.Replace("\t", "    ");
        var text = T(value.Length == 0 ? " " : value, "sourceLine");
        var tokens = syntax.Highlight(value);
        var marks = new List<TextHighlightSpan>();
        var deletion = line?.Kind == '-';
        int token = 0,
            edit = 0,
            pos = 0;
        int Hit(int from) => find ? value.IndexOf(state.Query, from, StringComparison.OrdinalIgnoreCase) : -1;
        var hit = Hit(0);
        // The renderer accepts non-overlapping spans. Search wins only inside a match.
        while (pos < value.Length)
        {
            if (hit == pos)
            {
                var end = pos + state.Query.Length;
                var current = state.Hits[state.MatchAt] == new CodeMatch(row, side, pos);
                marks.Add(new(pos, end, current ? FindCurrent : FindHit, FindInk));
                pos = end;
                hit = Hit(pos);
                continue;
            }
            var next = hit < 0 ? value.Length : hit;
            Color? ink = null,
                background = null;
            while (token < tokens.Count && tokens[token].End <= pos)
                token++;
            if (token < tokens.Count)
            {
                var t = tokens[token];
                if (t.Start <= pos)
                    ink = TokenColors[t.Kind];
                next = Math.Min(next, t.Start > pos ? t.Start : t.End);
            }
            while (edits != null && edit < edits.Length)
            {
                var e = edits[edit];
                int a = deletion ? e.OldStart : e.NewStart,
                    b = deletion ? e.OldEnd : e.NewEnd;
                if (b <= pos || a == b)
                {
                    edit++;
                    continue;
                }
                if (a <= pos)
                    background = palette.Dark ? (deletion ? NightRemovedEdit : NightAddedEdit) : (deletion ? RemovedEdit : AddedEdit);
                next = Math.Min(next, a > pos ? a : b);
                break;
            }
            if (ink != null || background != null)
                marks.Add(new(pos, next, background, ink));
            pos = next;
        }
        if (marks.Count > 0)
            text.HighlightSpans = marks;
        return text;
    }

    Node CodeCell(DiffState state, DiffLine? line, bool? right, SourceHighlighter syntax, int row, bool partial)
    {
        var style = line?.Kind switch
        {
            '+' => " plusCell",
            '-' => " minusCell",
            '\\' => " noteCell",
            _ => line == null ? " blankCell" : "",
        };
        var selectable = partial && line is { Number: >= 0 };
        var n = line?.Number ?? -1;
        var selected = selectable && state.Selected.Contains(n);
        void Choose(bool range) =>
            Update(() =>
            {
                if (range && state.Anchor >= 0)
                    for (var i = Math.Min(n, state.Anchor); i <= Math.Max(n, state.Anchor); i++)
                        state.Selected.Add(i);
                else
                {
                    if (!state.Selected.Add(n))
                        state.Selected.Remove(n);
                    state.Anchor = n;
                }
            });
        Node Gutter(string text, string css)
        {
            var item = T(text, css + (selectable ? " selectableLine" : ""));
            if (selectable)
            {
                item.AriaLabel = selected ? Strings.DeselectLine : Strings.SelectLineShiftSelectsARange;
                item.OnClick = e =>
                {
                    e.StopPropagation();
                    if (e.Button is PointerButtons.Left or PointerButtons.None)
                        Choose(e.Modifiers.HasFlag(KeyModifiers.Shift));
                };
            }
            return item;
        }
        Node Number(int? value) => Gutter(value?.ToString() ?? "", "lineNo");
        var sign = line?.Kind switch
        {
            '-' => "−",
            '+' => "+",
            _ => "",
        };
        var cell = Box(
            "codeCell"
                + style
                + (
                    right == false ? " leftCell"
                    : right == true ? " rightCell"
                    : ""
                )
                + (selected ? " pickedLine" : ""),
            selected ? Gutter("✓", "lineCheck") : null,
            right != true ? Number(line?.Before) : null,
            right != false ? Number(line?.After) : null,
            Gutter(sign, "sign"),
            line == null ? null : Box("codeClip", line.Kind == '\\' ? T(line.Text, "sourceLine") : MarkedLine(state, line.Text, syntax, row, right == true ? 1 : 0, line))
        );
        return cell;
    }

    Node LineActions(DiffState state, Change file)
    {
        var reverse = stagedSide;
        var label = reverse ? Strings.UnstageLines : Strings.StageLines;
        void ApplyLines() => ChangeFiles(label, async source =>
            {
                await source.StageLines(file, reverse, state.Source!, state.Selected.ToArray(), lifetime.Token);
                state.Selected.Clear();
                state.Anchor = -1;
            });
        return Box(
            "line diffTools",
            T(Strings.LinesSelected(state.Selected.Count), "small accent medium"),
            Gap(),
            Btn(label, ApplyLines, reverse ? L.Minus : L.Plus, "flat accent stageLines"),
            Tool(
                L.X,
                Strings.Deselect,
                () =>
                    Update(() =>
                    {
                        state.Selected.Clear();
                        state.Anchor = -1;
                    }),
                "clearLines"
            )
        );
    }
}
