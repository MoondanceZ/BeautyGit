#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckChangeNavigation(Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new Exception(message);
        }
        async Task Press(string name, int item = 0)
        {
            await click(name, item);
            var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Root!.RequestAfterLayout(() => frame.TrySetResult());
            Invalidate();
            await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        if (page != "history")
            await Press("nav");
        await Press("inspect1");
        var file = detailPath;
        var changes = mainDiff.Patch!.Changes;
        var last = changes.Length - 1;
        int ElementAt(int change) => mainDiff.Layout!.ElementIndex(mainDiff.ChangeRows[change]);
        Check(
            changes[0].Hunk == changes[1].Hunk
                && changes[2].Hunk == 1
                && changes[2].Added == 0
                && changes[last].After > 800
                && (mainDiff.Layout!.Virtual || mainDiff.ChangeRows.Count < changes.Length),
            "Missing large diff fixture"
        );
        async Task Jump(string control, int expected)
        {
            await Press(control);
            Check(detailPath == file && mainDiff.Current == expected, "Wrong file or change after " + control + " at " + mainDiff.Current);
            var panel = mainDiff.ActiveScroll.Element!;
            var row = panel.Children[ElementAt(expected)];
            Check(
                row.HasClass("currentChange") && row.BoundingRect.Top >= panel.BoundingRect.Top - 1 && row.BoundingRect.Top < panel.BoundingRect.Bottom,
                $"Change {expected} outside viewport at {row.BoundingRect} in {panel.BoundingRect}"
            );
        }
        await Jump("nextChange", 0);
        await Jump("nextChange", 1);
        await capture("changes-inline");
        await Press("foldChunk", 1);
        Check(mainDiff.Collapsed.Contains(1), "Expected folded target");
        await Jump("nextChange", 2);
        Check(!mainDiff.Collapsed.Contains(1), "Did not expand folded target");
        await Jump("parallelMode", 2);
        await Jump("prevChange", 1);
        await capture("changes-parallel");
        await Jump("fullMode", 1);
        await Jump("nextChange", 2);
        Check(mainDiff.Layout!.Rows[mainDiff.ChangeRows[2]].Left?.Kind == '-', "Missing deleted line");
        await capture("changes-deletion");
        await Jump("prevChange", 1);
        await Jump("prevChange", 0);
        await Jump("prevChange", last);
        Check(mainDiff.Layout!.Rows[mainDiff.ChangeRows[last]].Left?.Kind == '-', "Missing final deletion");
        await Jump("inlineMode", last);
        await Jump("nextChange", 0);
        await Jump("prevChange", last);
        await Jump("parallelMode", last);
        await Jump("nextChange", 0);
        await Jump("fullMode", 0);
        var scroll = mainDiff.ActiveScroll;
        var visible = ElementAt(8);
        var list = scroll.Element!;
        var y = mainDiff.Layout!.Virtual ? mainDiff.Layout.Top[mainDiff.ChangeRows[8]] : list.Children[visible].BoundingRect.Top - list.BoundingRect.Top + scroll.OffsetY;
        scroll.JumpTo(0, y - 20);
        await Task.Delay(200);
        await Jump("nextChange", 8);
        await capture("changes-full");
        var arrow = walk(Root!.RootElement).First(e => e.HasClass("nextChange"));
        for (var i = 0; i < 5; i++)
            Root.Input.DispatchClick(arrow);
        await Task.Delay(250);
        Check(mainDiff.Current == 13 && !mainDiff.JumpPending, "Lost rapid navigation");
        await Jump("prevChange", 12);
        await Press("deltaRow", 1);
        Check(mainDiff.Current == -1 && mainDiff.Full != null && mainDiff.Patch!.Changes.Length == 1, "New file must keep full mode and reset the target");
        await Press("prevChange");
        Check(mainDiff.Current == 0, "Single change");
        await Press("deltaRow", 2);
        Check(mainDiff.Patch!.Changes.Length == 0 && mainDiff.Current == -1, "Binary file has navigation");
        await Press("nav", 1);
        await Press("changeItem");
        await Press("nextChange");
        Check(mainDiff.Current == 0 && mainDiff.Version?.Tree == null, "Worktree navigation");
        await Press("changeItem", 1);
        await Press("prevChange");
        Check(mainDiff.Current == mainDiff.Patch!.Changes.Length - 1 && mainDiff.Version?.Tree == FileVersion.Index, "Index navigation");
        await capture("changes-work");
        foreach (var compact in new[] { false, true })
        {
            HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
            await capture(compact ? "toolbar-compact" : "toolbar-normal");
            var bar = walk(Root!.RootElement).Single(e => e.HasClass("compareHead"));
            var actions = walk(bar).Where(e => e.HasClass("modeBtn")).ToArray();
            Check(
                actions.Length == 4 && actions.All(e => !string.IsNullOrEmpty(e.AriaLabel) && string.IsNullOrEmpty(e.TextContent)),
                "Icon-only diff controls keep accessible labels at both widths"
            );
            Check(actions.All(e => e.BoundingRect.Width >= 26 && e.BoundingRect.Right <= bar.BoundingRect.Right + 1), "Diff controls fit the pane");
        }
    }
}
#endif
