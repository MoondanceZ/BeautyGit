namespace BeautyGit;

public sealed partial class MainPage
{
    // Handle only the focused row, never the nested file action buttons or a text field.
    bool ListKey(KeyEvent e, out bool all)
    {
        all = e.Modifiers == KeyModifiers.Control && e.PhysicalKey == PhysicalKey.KeyA;
        if (e.IsComposing || e.DefaultPrevented || e.CurrentTarget?.IsFocused != true)
            return false;
        if (!all && (e.Modifiers is not (KeyModifiers.None or KeyModifiers.Shift) || e.Key is not ("ArrowDown" or "ArrowUp" or "Home" or "End")))
            return false;
        e.StopPropagation();
        e.PreventDefault();
        Root!.Selection.Clear();
        return true;
    }

    static int ListPosition(string key, int position, int count) =>
        key switch
        {
            "Home" => 0,
            "End" => count - 1,
            "ArrowUp" => Math.Max(0, position - 1),
            "ArrowDown" => Math.Min(count - 1, position + 1),
            _ => position,
        };

    void FocusListRow(Element row, string id)
    {
        // Home/End may replace all the rendered children of a virtualized list.
        var list = row.Parent;
        Root!.RequestAfterLayout(() =>
        {
            if (!IsMounted || dialog != null || MenuVisible || list?.Root != Root || Root!.FocusManager.FocusedElement is { } other && other != row && other.Parent != list)
                return;
            list?.Children.FirstOrDefault(item => item.AriaLabel == id)
                ?.Focus(
                    new FocusOptions
                    {
                        Origin = FocusOrigin.Keyboard,
                        FocusVisible = true,
                        PreventScroll = true,
                    }
                );
        });
    }

    void MoveCommit(KeyEvent e, Revision current, bool all)
    {
        var rows = HistoryRows;
        var visible = VisibleHistory(rows);
        var at = visible.BinarySearch(ViewedCommit == current.Id ? selected : Array.IndexOf(rows, current));
        if (at < 0)
            return;
        var index = visible[ListPosition(e.Key, at, visible.Count)];
        var id = rows[index].Id;
        PickCommit(id, e.Modifiers, index, all);
        if (!all)
            FocusListRow(e.CurrentTarget!, id);
    }

    void MoveFile(KeyEvent e, Change current, WorkGroup group, bool index, bool all)
    {
        var files = group.Visible;
        var at = Array.IndexOf(files, current);
        if (at < 0)
            return;
        var file = files[ListPosition(e.Key, at, files.Length)];
        if (selectionIndex != index || selectionConflict != file.Conflict)
            ClearFileSelection();
        selectionIndex = index;
        selectionConflict = file.Conflict;
        if (all)
        {
            workAnchor = current.Path;
            workSelection = files.Select(c => c.Path).ToHashSet();
        }
        else if (e.Modifiers == KeyModifiers.Shift)
        {
            workAnchor ??= current.Path;
            workSelection = ExtendSelection(files.Select(c => c.Path).ToArray(), workSelection, file.Path, ref workAnchor, e.Modifiers);
        }
        else
        {
            workAnchor = file.Path;
            workSelection = [file.Path];
        }
        if (!all)
        {
            var row = e.CurrentTarget!;
            var scroll = panelScrolls["workFiles"].Scroll;
            if (scroll.Element is { } viewport && row.Parent is { } list)
            {
                var line = group.Rows.FindIndex(r => r.Item == file);
                var top = list.BoundingRect.Top + line * WorkRowPitch - viewport.BoundingRect.Top;
                var shift = top < 0 ? top : Math.Max(0, top + WorkRowPitch - scroll.ViewportSize.Height);
                if (shift != 0)
                    scroll.JumpTo(0, Math.Clamp(scroll.OffsetY + shift, 0, scroll.MaxOffset.Y));
            }
            FocusListRow(row, file.Path);
        }
        if (!file.Conflict && (pendingFile != null || picked != file || stagedSide != index))
            ViewChange(file, index);
        Invalidate();
    }
}
