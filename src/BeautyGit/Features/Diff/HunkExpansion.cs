namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument ExpandHunkIcon = BranchIcon("M6 7l6-5 6 5M4 12h16M6 17l6 5 6-5");
    static readonly SvgDocument CollapseHunkIcon = BranchIcon("M6 3l6 5 6-5M4 12h16M6 21l6-5 6 5");

    Node? ContextButtons(DiffState state, int index)
    {
        if (state.Version is not { Before: not null, Binary: false } || state.Repository == null)
            return null;
        var bounds = state.Context?.Bounds(state.Patch!.Hunks[index]);
        if (bounds is { Expanded: false, CanExpand: false })
            return null;
        var loading = state.LoadingHunk == index;
        var exhausted = bounds?.CanExpand == false;
        const string style = "tool contextAction ";
        var hint =
            exhausted ? Strings.NoMoreHunkContext
            : loading ? Strings.Loading
            : Strings.ExpandHunkContextHint(HunkContext.Step);
        var icon = Icon(ExpandHunkIcon, 16);
        var more = exhausted ? Box(style + "hunkContext disabled", icon) : Hit(style + "hunkContext", () => ExpandContext(state, index), icon);
        more.AriaLabel = Strings.ExpandHunkContext;
        more.AriaDisabled = exhausted || loading;

        // Keep the more button in the same slot next to stage, including when
        // the gap runs out. Repeated clicks must never hit collapse or stage.
        var collapse =
            bounds?.Expanded == true
                ? Tool(CollapseHunkIcon, Strings.CollapseHunkContext, () => ResizeContext(state, index, ContextRow.None, collapse: true), "contextAction collapseContext")
                : null;
        return Box("line contextActions", Box("line", collapse), Hint(hint, more));
    }

    Div ContextEdge(DiffState state, int index, ContextRow direction)
    {
        var bounds = state.Context!.Bounds(state.Patch!.Hunks[index]);
        var above = direction == ContextRow.Above;
        var count = Math.Min(HunkContext.Step, above ? bounds.AvailableAbove : bounds.AvailableBelow);
        var button = Hit(
            "line contextEdge " + (above ? "contextAbove" : "contextBelow"),
            () => ResizeContext(state, index, direction),
            Icon(above ? L.ArrowUp : L.ArrowDown, 14),
            T(Strings.ExpandHunkContext, "tiny")
        );
        button.AriaLabel = above ? Strings.HunkMoreAbove(count) : Strings.HunkMoreBelow(count);
        return button;
    }

    async void ExpandContext(DiffState state, int index)
    {
        var patch = state.Patch!;
        if (state.Context == null)
        {
            if (state.LoadingHunk == index)
                return;
            if (state.ContextRequest != null)
                _ = state.ContextRequest.CancelAsync();
            var repository = state.Repository!;
            var version = state.Version!;
            var original = state.Original!;
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = request.Token;
            state.ContextRequest = request;
            state.LoadingHunk = index;
            Invalidate();
            bool Current() =>
                IsMounted
                && !token.IsCancellationRequested
                && visibleDiff == state
                && state.ContextRequest == request
                && state.Patch == patch
                && state.Full == null
                && !state.Collapsed.Contains(index);
            try
            {
                var context = await Task.Run(() => HunkContext.Read(repository, version, original, token), token);
                if (!Current())
                    return;
                state.Context = context;
                if (!context.Bounds(patch.Hunks[index]).CanExpand)
                {
                    Notify(ToastKind.Info, Strings.NoMoreHunkContext);
                    return;
                }
            }
            catch (Exception e)
            {
                if (Current())
                    NotifyError(e.Message);
                return;
            }
            finally
            {
                if (state.ContextRequest == request)
                {
                    state.ContextRequest = null;
                    state.LoadingHunk = -1;
                    if (IsMounted)
                        Invalidate();
                }
            }
        }
        ResizeContext(state, index, ContextRow.None);
    }

    bool DismissContext(DiffState state)
    {
        if (state.Full != null || state.Scroll.Element is not { } panel || Root!.FocusManager.FocusedElement is not { } focused || !panel.IsInclusiveAncestorOf(focused))
            return false;
        if (state.ContextRequest is { } request)
        {
            _ = request.CancelAsync();
            return true;
        }
        if (state.Context is not { } context || state.Layout is not { } layout || layout.Rows.Count == 0)
            return false;
        var at = layout.RowAt(state.Scroll.OffsetY);
        for (var i = layout.Start; i < layout.End; i++)
            if (layout.ElementIndex(i) < panel.Children.Count && panel.Children[layout.ElementIndex(i)].IsInclusiveAncestorOf(focused))
            {
                at = i;
                break;
            }
        var index = layout.Rows[at].Hunk;
        if (index < 0 || state.Collapsed.Contains(index) || !context.Bounds(state.Patch!.Hunks[index]).Expanded)
            return false;
        ResizeContext(state, index, ContextRow.None, collapse: true);
        return true;
    }

    // Rebuild only display rows. StageChunk and line selection retain the original
    // Git patch and IDs, even when the extra lines touch the next hunk.
    void ResizeContext(DiffState state, int index, ContextRow direction, bool collapse = false)
    {
        if (state.Context is not { } context || state.Layout is not { } previous || state.Full != null)
            return;
        var hunk = state.Patch!.Hunks[index];
        var scroll = state.Scroll;
        var height = scroll.ViewportSize.Height;
        var header = previous.Rows.FindIndex(row => row.Hunk == index && row.Header);
        if (header < 0)
            return;
        var offset = previous.Top[header] - scroll.OffsetY;
        var firstExpansion = !context.Bounds(hunk).Expanded;
        if (collapse)
            context.Collapse(hunk);
        else
            context.Expand(hunk, above: direction != ContextRow.Below, below: direction != ContextRow.Above);

        var layout = state.Layout = new DiffRows(state, sideBySide, prefs.Fonts)
        {
            LeftOffsetX = previous.LeftOffsetX,
            RightOffsetX = previous.RightOffsetX,
            ViewportWidth = previous.ViewportWidth,
            VerticalBarWidth = previous.VerticalBarWidth,
            ActiveRight = previous.ActiveRight,
        };
        if (state.FindOpen && state.GoTo == null)
            FindCode(state, state.Query);
        var target = layout.Rows.FindIndex(row => row.Hunk == index && row.Header);
        if (direction == ContextRow.Above)
            offset = 0;
        else if (direction == ContextRow.Below)
        {
            target = layout.Rows.FindLastIndex(row => row.Hunk == index);
            offset = Math.Max(0, height - 32);
        }
        else
        {
            // Keep the header under the pointer on successive expansions. On
            // the first click make room for the edit if it would fall below the viewport.
            offset = Math.Max(0, offset);
            if (firstExpansion)
            {
                var edit = layout.Rows.FindIndex(target, row => row.Hunk == index && row.Change >= 0);
                if (edit >= 0)
                    offset = Math.Min(offset, Math.Max(0, height - (layout.Top[edit + 1] - layout.Top[target])));
            }
        }
        state.FindJump = target;
        state.AnchorOffset = offset;
        Invalidate();
    }
}
