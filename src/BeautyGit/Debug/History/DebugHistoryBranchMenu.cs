#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    // Fixture: a visible commit with both a local and a remote branch, plus HEAD and an undecorated commit.
    async Task CheckHistoryBranchMenu(Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        Element[] All(string css) => walk(Root!.RootElement).Where(e => e.HasClass(css)).ToArray();
        Element Get(string css) => All(css).FirstOrDefault() ?? throw new Exception("Missing " + css);
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new Exception($"History menu: {message} / {title} / {error}");
        }
        var clock = Environment.TickCount64;
        async Task Settle()
        {
            await Task.Delay(210);
            for (var i = 0; i < 100 && (branchLookup != null || singleRequest != null || busy != ""); i++)
                await Task.Delay(50);
            await Task.Delay(100);
        }
        async Task Key(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, modifiers, false, 0, TimeSpan.FromMilliseconds(clock += 50)), key.ToString());
            await Settle();
        }
        async Task Pointer(Point point, PointerButtons button = PointerButtons.Right, KeyModifiers mods = KeyModifiers.None)
        {
            clock += 650;
            void Send(RawPointerEventType type) =>
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        type,
                        PointerType.Mouse,
                        1,
                        point,
                        button,
                        type == RawPointerEventType.Down ? button : PointerButtons.None,
                        mods,
                        TimeSpan.FromMilliseconds(clock += 45),
                        0,
                        0,
                        0,
                        false
                    )
                );
            if (button == PointerButtons.None)
                Send(RawPointerEventType.Move);
            else
            {
                Send(RawPointerEventType.Down);
                Send(RawPointerEventType.Up);
            }
            await Settle();
        }
        var rows = HistoryRows;
        var pair = rows.First(r => r.Labels.Length == 2 && r.Labels.Any(l => l.Remote) && r.Labels.Any(l => !l.Current && l.Reference.StartsWith("refs/heads/")));
        var local = pair.Labels.Single(l => !l.Remote).Name;
        var remote = pair.Labels.Single(l => l.Remote).Name;
        Element Row(Revision revision) => All("commitRow").Single(e => e.AriaLabel == revision.Id);
        Element Pill(string name) => walk(Row(pair)).Single(e => e.HasClass("refPill") && e.AriaLabel == name);
        string[] Actions(string panel) => walk(Get(panel)).Where(e => e.HasClass("branchAction")).Select(e => e.AriaLabel!).ToArray();
        async Task Hover(string key, string name)
        {
            await Pointer(Get("cmd-" + key + name).BoundingRect.Center, PointerButtons.None);
            Check(Get("historyBranchTitle").TextContent == name, "Hover selects " + name);
            var child = Get("flyout").BoundingRect;
            var parent = Get("commitPopup").BoundingRect;
            Check(
                child.Left >= 0
                    && child.Right <= HostWindow!.ClientSize.Width
                    && child.Bottom <= HostWindow.ClientSize.Height
                    && (child.Right <= parent.Left || child.Left >= parent.Right),
                "Flyout bounds"
            );
        }

        await Pointer(Row(pair).BoundingRect.Center);
        var expected = Actions("commitPopup");
        Check(expected.Take(2).SequenceEqual([local, remote]) && expected.Contains(Strings.SaveAsPatch), "Both refs precede commit commands");
        await Key(PhysicalKey.Escape);
        foreach (var css in new[] { "subject", "author", "date", "hash" })
        {
            await Pointer(walk(Row(pair)).First(e => e.HasClass(css)).BoundingRect.Center);
            Check(commitMenu?.Id == pair.Id && expected.SequenceEqual(Actions("commitPopup")), "Same menu on " + css);
            await Key(PhysicalKey.Escape);
        }
        foreach (var name in new[] { local, remote })
        {
            await Pointer(Pill(name).BoundingRect.Center);
            Check(
                commitMenu?.Id == pair.Id && rows[selected].Id == pair.Id && menuTarget == null && openChild == null && expected.SequenceEqual(Actions("commitPopup")),
                "Badge opens row menu"
            );
            await Hover("local-", local);
            if (name == remote)
                await Hover("remote-", remote);
            Check(Actions("flyout").Last() == Strings.DeleteBranch && All("cmd-compare").Length == 1, "Separate delete and no duplicate compare");
            await capture(name == local ? "local" : "remote");
            if (name == local)
                await Pointer(Get("cmd-delete").BoundingRect.Center, PointerButtons.Left);
            else
                await Key(PhysicalKey.Delete);
            Check(
                dialog != null && title == (name == local ? Strings.DeleteLocalBranch : Strings.RemoteActionsDeleteRemoteBranch) && Get("modal").TextContent.Contains(name),
                "Delete target " + name
            );
            await Key(PhysicalKey.Escape);
            Check(dialog == null && !MenuVisible, "Cancel delete");
        }
        var head = rows.First(r => r.Id == data!.Head);
        Row(head).Focus();
        await Key(PhysicalKey.F10, KeyModifiers.Shift);
        await Key(PhysicalKey.ArrowDown);
        await Key(PhysicalKey.ArrowRight);
        Check(openChild == "local-" + data!.Branch && All("cmd-delete").Length == 0, "Current branch is protected");
        await Key(PhysicalKey.Escape);
        Check(commitMenu != null && openChild == null, "Escape closes only the child");
        await Key(PhysicalKey.Escape);
        var hidden = rows.FirstOrDefault(r => r.Labels.Any(l => l.Remote && l.Name.Contains("LongFeatureName")));
        if (hidden != null)
        {
            var longName = hidden.Labels.First(l => l.Name.Contains("LongFeatureName")).Name;
            var more = walk(Row(hidden)).FirstOrDefault(e => e.HasClass("tiny") && e.TextContent.StartsWith('+'));
            await Pointer((more ?? Row(hidden)).BoundingRect.Center);
            await Hover("remote-", longName);
            Check(
                Get("historyBranchTitle").BoundingRect.Height > 31 && Get("cmd-delete").BoundingRect.Bottom <= Get("flyout").BoundingRect.Bottom,
                "Long branch wraps above delete"
            );
            await capture("long-ref");
            await Pointer(new Point(4, 4), PointerButtons.Left);
            Check(!MenuVisible, "Click outside closes both menus");
        }
        var occupied = data.LocalRefs.FirstOrDefault(p => p.Key != data.Branch && p.Value.Worktree.Length > 0);
        if (occupied.Value != null)
        {
            await Pointer(Row(rows.First(r => r.Id == occupied.Value.Tip)).BoundingRect.Center);
            await Hover("local-", occupied.Key);
            Check(Get("cmd-delete").HasClass("unavailable"), "Branch open in another worktree");
            await Key(PhysicalKey.Delete);
            Check(dialog == null && MenuVisible, "Delete respects worktree protection");
            await Key(PhysicalKey.Escape);
            await Key(PhysicalKey.Escape);
        }
        var plain = rows.First(r => r.Labels.Length == 0);
        await Pointer(Row(plain).BoundingRect.Center);
        Check(commitMenu?.Id == plain.Id && All("historyLocal").Length == 0 && All("historyRemote").Length == 0, "No refs on plain commit");
        await Key(PhysicalKey.Escape);
        await Pointer(Pill(local).BoundingRect.Center, PointerButtons.Left, KeyModifiers.Control);
        await Pointer(Pill(remote).BoundingRect.Center);
        Check(selectedCommits.SetEquals([plain.Id, pair.Id]) && All("cmd-copyIds").Length == 1 && commitMenu == null, "Badge preserves multi-selection menu");
        await Key(PhysicalKey.Escape);
        await capture("selection");
    }
}
#endif
