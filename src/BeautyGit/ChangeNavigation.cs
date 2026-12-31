namespace BeautyGit;

public sealed partial class MainPage
{
    // A pure deletion points at the gap before the next line (or after the last one).
    static int FileRow(DiffChange change, bool deleted, int count) => Math.Clamp((deleted ? change.Before : change.After) - 1, 0, count - 1);

    Node ChangeNavigation(DiffState state)
    {
        var count = state.Patch!.Changes.Length;
        Node Arrow(bool next)
        {
            var title = next ? "下一个更改" : "上一个更改";
            return Tool(
                next ? L.ArrowDown : L.ArrowUp,
                title,
                () =>
                    Update(() =>
                    {
                        if (state.Full != null)
                            state.Full.Navigated = true;
                        RevealChange(state, AdjacentChange(state, next));
                    }),
                "changeJump " + (next ? "nextChange" : "prevChange")
            );
        }
        var position = state.Current < 0 ? count.ToString() : $"{state.Current + 1} / {count}";
        var counter = T(position, "tiny changePosition");
        return Box("line changeNav", Hint($"共 {count} 处更改", counter), Arrow(false), Arrow(true));
    }

    static int AdjacentChange(DiffState state, bool next)
    {
        var count = state.Patch!.Changes.Length;
        var current = state.Current;
        var rows = state.ChangeRows;
        // After manual scrolling, resume at the viewport instead of a previous off-screen selection.
        if (!state.JumpPending && state.ActiveScroll.Element is { } panel)
        {
            if (state.Layout is { Virtual: true } layout)
            {
                double top = state.ActiveScroll.OffsetY,
                    bottom = top + panel.BoundingRect.Height;
                if (current < 0 || current >= rows.Count || layout.Top[rows[current] + 1] <= top || layout.Top[rows[current]] >= bottom)
                {
                    var at = rows.FindIndex(i => layout.Top[i + 1] > top);
                    if (at < 0)
                        at = 0;
                    return next ? at : (at + count - 1) % count;
                }
                return next ? (current + 1) % count : (current + count - 1) % count;
            }
            var view = panel.BoundingRect;
            bool Visible(int row)
            {
                if (row >= panel.Children.Count)
                    return false;
                var rect = panel.Children[row].BoundingRect;
                return rect.Bottom > view.Top && rect.Top < view.Bottom;
            }
            if (current < 0 || current >= rows.Count || !Visible(rows[current]))
            {
                var first = 0;
                while (first < rows.Count && rows[first] < panel.Children.Count && panel.Children[rows[first]].BoundingRect.Bottom <= view.Top)
                    first++;
                return next ? first % count : (first + count - 1) % count;
            }
        }
        if (current < 0)
            return next ? 0 : count - 1;
        return next ? (current + 1) % count : (current + count - 1) % count;
    }

    void RevealChange(DiffState state, int index)
    {
        var patch = state.Patch!;
        var target = patch.Changes[index];
        if (state.Layout != null)
            state.Layout.TargetRow = -1;
        state.Current = index;
        if (state.Full is { } full)
        {
            var row = FileRow(target, state.Version!.Deleted, full.Lines.Length);
            full.Limit = Math.Max(full.Limit, row + 100);
        }
        else
        {
            if (state.Collapsed.Remove(target.Hunk))
                state.Layout = null;
            // An inline row count also bounds the shorter parallel layout.
            var row = target.LineIndex;
            for (var i = 0; i < target.Hunk; i++)
                if (!state.Collapsed.Contains(i))
                    row += patch.Hunks[i].Lines.Length;
            state.Limit = Math.Max(state.Limit, row + 100);
        }
        var scroll = state.ActiveScroll;
        // Repeated key presses can advance several changes before the next layout.
        state.JumpPending = true;
        Root!.RequestAfterLayout(() =>
        {
            if (state.Current != index)
                return;
            state.JumpPending = false;
            if (!IsMounted || scroll != state.ActiveScroll || scroll.Element is not { } panel || index >= state.ChangeRows.Count || state.Layout == null)
                return;
            var visual = state.Layout.ElementIndex(state.ChangeRows[index]);
            if (visual < 0 || visual >= panel.Children.Count)
                return;
            // Use the measured position: wrapped source lines and hunk headers vary in height.
            var targetRow = panel.Children[visual].BoundingRect;
            var view = panel.BoundingRect;
            var y = scroll.OffsetY + targetRow.Top - view.Top - Math.Min(66, view.Height / 4);
            scroll.JumpTo(0, Math.Clamp(y, 0, Math.Max(0, scroll.MaxOffset.Y)));
        });
    }
}
