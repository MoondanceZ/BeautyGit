#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckTabSession(string output, string step, Func<Element, IEnumerable<Element>> walk, Func<string, Task> capture)
    {
        var tabScroll = regularRail.Scroll;
        var group = prefs.Projects.Single();
        string a = group.Members[0],
            b = group.Members[1],
            c = group.Members[2],
            d = group.Members[3];
        var files = group.Members;
        var log = Path.Combine(output, step + ".log");
        File.WriteAllText(log, "");
        Element Find(string css, int index = 0) => walk(Root!.RootElement).Where(x => x.Classes.Contains(css)).ElementAt(index);
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new Exception(
                    $"{step}: {message} | {string.Join(", ", tabs.Select(Path.GetFileName))} active {repo?.Name} {page}, home {home}, error {error}, drag {tabPress?.Slot}, offset {tabScroll.OffsetX}/{tabScroll.MaxOffset.X}"
                );
            File.AppendAllText(log, message + "\n");
        }
        var clock = 10000;
        void Send(RawPointerEventType kind, Point point, PointerButtons button = PointerButtons.Left)
        {
            var e = new RawPointerEvent(
                kind,
                PointerType.Mouse,
                1,
                point,
                kind == RawPointerEventType.Move ? PointerButtons.None : button,
                kind == RawPointerEventType.Up ? PointerButtons.None : button,
                KeyModifiers.None,
                TimeSpan.FromMilliseconds(clock += kind == RawPointerEventType.Down ? 650 : 40),
                0,
                0,
                0,
                false
            );
            Root!.Input.DispatchPointer(e);
        }
        async Task Settle()
        {
            await Task.Delay(160);
            for (var i = 0; (busy != "" || tabRead != null) && i < 400; i++)
                await Task.Delay(40);
            await Task.Delay(180);
            if (error != null)
                throw new Exception(error);
        }
        async Task Click(int i, PointerButtons button = PointerButtons.Middle, string cls = "repoTab")
        {
            var pt = Find(cls, i).BoundingRect.Center;
            if (button == PointerButtons.Right)
                Send(RawPointerEventType.Move, pt, PointerButtons.None);
            Send(RawPointerEventType.Down, pt, button);
            Send(RawPointerEventType.Up, pt, button);
            await Settle();
        }
        async Task Drag(int from, int to, bool cancel = false, string? shot = null)
        {
            var start = Find("repoTab", from).BoundingRect.Center;
            var target = Find("repoTab", to).BoundingRect;
            var end = new Point(to > from ? target.Right - 6 : target.Left + 6, target.Center.Y);
            Send(RawPointerEventType.Down, start);
            Send(RawPointerEventType.Move, end);
            await Task.Delay(180);
            Check(tabPress?.Moving == true && tabPress.Slot == (to > from ? to + 1 : to), "Insert marker " + from + " to " + to);
            if (shot != null)
                await capture(shot);
            if (cancel)
                Root!.Input.DispatchKey(new RawKeyEvent(RawKeyEventType.Down, PhysicalKey.Escape, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(clock += 40)), "Escape");
            Send(RawPointerEventType.Up, end);
            await Settle();
        }
        await Settle();
        if (step == "views" || step.StartsWith("bookmark-"))
        {
            await CheckTabViews(output, step, walk);
            return;
        }
        if (step == "pin")
        {
            tabs.AddRange([b, c, d]);
            Invalidate();
            await Settle();
            var original = data;
            async Task Command(int index, string command)
            {
                await Click(index, PointerButtons.Right);
                Check(tabMenuPath == tabs[index], "Context menu targets " + Path.GetFileName(tabs[index]));
                if (command == "pinTab" && pinnedTabs.Count == 1)
                    await capture("tab-pin-menu");
                await Click(0, PointerButtons.Left, "cmd-" + command);
            }
            await Command(1, "pinTab");
            Check(tabs.SequenceEqual([b, a, c, d]) && pinnedTabs.SetEquals([b]) && IsActiveTab(a) && data == original, "Pin background tab without switching or reloading");
            await Command(2, "pinTab");
            await Drag(1, 0);
            await Drag(3, 2);
            Check(tabs.SequenceEqual([c, b, d, a]) && pinnedTabs.SetEquals([b, c]), "Drag separately in each group");
            await Click(0);
            await Click(0, PointerButtons.Right);
            Check(Find("cmd-closeTab").HasClass("unavailable") && tabMenuPath == c, "Middle click and close action protect a pin");
            await capture("tab-pinned");
            Root!.Input.DispatchKey(new RawKeyEvent(RawKeyEventType.Down, PhysicalKey.KeyW, KeyModifiers.Control, false, 0, TimeSpan.FromMilliseconds(clock += 80)), "W");
            await Settle();
            Check(!MenuVisible && tabs.Count == 4 && IsActiveTab(a), "Ctrl+W on a pin leaves it open");
            tabs.AddRange(files.Skip(4));
            Invalidate();
            await Settle();
            HostWindow!.Resize(new Size(1080, 660));
            await Settle();
            var fixedTab = Find("repoTab").BoundingRect;
            var previousOffset = tabScroll.OffsetX;
            Check(!pinnedRail.Overflow && regularRail.Overflow, "Two compact pins fit beside a scrolling group");
            await Click(0, PointerButtons.Left, "tabRight");
            await capture("tab-pinned-scroll");
            Check(
                tabScroll.OffsetX > previousOffset && Find("repoTab").BoundingRect == fixedTab && Find("quit").BoundingRect.Right <= HostWindow.ClientSize.Width + 1,
                $"Pinned tabs stay put while regular tabs scroll (pins {pinnedRail.Scroll.ContentSize.Width:0.00}/{pinnedRail.Scroll.ViewportSize.Width:0.00}, regular {tabScroll.ViewportSize.Width:0.00})"
            );
            tabScroll.JumpTo(0, 0);
            await Settle();
            await Command(0, "closeRight");
            Check(tabs.SequenceEqual([c, b]) && IsActiveTab(c), "Close right preserves other pins and activates the target");
            await Open(a);
            tabs.Add(d);
            Invalidate();
            await Settle();
            await Command(2, "closeOthers");
            Check(tabs.SequenceEqual([c, b, a]) && IsActiveTab(a), "Close others keeps pins and its regular target");
            return;
        }
        if (step == "pin-restart")
        {
            Check(tabs.SequenceEqual([c, b, a]) && pinnedTabs.SetEquals([b, c]) && IsActiveTab(a), "Restore pins, order and active tab");
            await capture("tab-pin-restart");
            await Click(0, PointerButtons.Right);
            Check(tabMenuPath == c, "Open menu after restart");
            await Click(0, PointerButtons.Left, "cmd-pinTab");
            Check(tabs.SequenceEqual([b, c, a]) && pinnedTabs.SetEquals([b]) && IsActiveTab(a), "Unpin at start of regular group");
            await Click(0, PointerButtons.Left, "tabPin");
            Check(pinnedTabs.Count == 0 && IsActiveTab(a), "Pin button unpins without selecting");
            await Click(0);
            Check(tabs.SequenceEqual([c, a]) && IsActiveTab(a), "Unpinned tabs can close as usual");
            HostWindow!.Resize(new Size(1080, 660));
            tabs.Add(b);
            tabs.AddRange(files.Skip(3));
            foreach (var path in tabs.Take(5).ToArray())
                ToggleTabPin(path);
            await Settle();
            var pins = pinnedRail.Scroll;
            Check(pinnedRail.Overflow && regularRail.Overflow && pins.OffsetX > 0 && tabScroll.OffsetX < .5, "Overflow in both groups reveals the newest pin independently");
            await Click(0, PointerButtons.Left, "tabLeft");
            Check(pins.OffsetX < pins.MaxOffset.X - .5 && tabScroll.OffsetX < .5, "Scroll only pinned tabs");
            foreach (var path in tabs.Skip(5).ToArray())
                ToggleTabPin(path);
            await Settle();
            Check(
                pinnedTabs.Count == tabs.Count && walk(Root!.RootElement).Count(x => x.HasClass("tabRail")) == 1 && pins.OffsetX >= pins.MaxOffset.X - 1,
                "All pinned tabs share the full available space"
            );
            return;
        }
        if (step == "width")
        {
            bool Arrows() => walk(Root!.RootElement).Count(e => e.HasClass("tabStep")) == 2;
            double DragWidth() => Find("drag").BoundingRect.Width;
            double RailWidth() => Find("tabRail").BoundingRect.Width;
            async Task Resize(int width)
            {
                HostWindow!.Resize(new Size(width, 820));
                await Settle();
                Check(
                    Find("quit").BoundingRect.Right <= HostWindow.ClientSize.Width + 1,
                    $"Width {HostWindow.ClientSize.Width:0}: {tabs.Count} tabs, content {tabScroll.ContentSize.Width:0}, rail {RailWidth():0}, drag {DragWidth():0}, arrows {Arrows()}"
                );
            }
            await Resize(1920);
            var single = Find("repoTab").BoundingRect.Width;
            Check(!Arrows() && Math.Abs(RailWidth() - single) < 1 && DragWidth() > 300, "Short strip keeps natural widths");
            tabs.AddRange(files.Skip(1));
            Invalidate();
            await Settle();
            await Resize(1920);
            await capture("tab-width-overflow");
            Check(Arrows() && DragWidth() >= 47 && DragWidth() <= 65, "Wide window uses available width before scrolling");
            tabs.RemoveRange(8, tabs.Count - 8);
            Invalidate();
            await Settle();
            await Resize(1920);
            await capture("tab-width-fit");
            Check(!Arrows() && tabScroll.MaxOffset.X < .5 && Math.Abs(Find("repoTab").BoundingRect.Width - single) < 1, "Eight repositories fit without stretching or clipping");
            await Resize(1080);
            Check(Arrows() && DragWidth() >= 47 && DragWidth() <= 65, "Narrow window still reserves draggable space");
            await Resize(1920);
            Check(!Arrows() && tabScroll.MaxOffset.X < .5, "Gaining space removes both arrows");
            return;
        }
        if (step == "scroll")
        {
            bool Arrows() => walk(Root!.RootElement).Count(e => e.Classes.Contains("tabStep")) == 2;
            bool Disabled(string name) => Find(name).Classes.Contains("atEdge");
            async Task Wheel(Element over, float dx, float dy, bool precise = false, KeyModifiers mods = KeyModifiers.None)
            {
                var pt = over.BoundingRect.Center;
                Send(RawPointerEventType.Move, pt, PointerButtons.None);
                var wheel = RawPointerEvent.CreateWheel(
                    pt,
                    dx,
                    dy,
                    WheelDeltaMode.Pixel,
                    precise,
                    ScrollPhase.None,
                    ScrollPhase.None,
                    PointerButtons.None,
                    mods,
                    TimeSpan.FromMilliseconds(clock += 100)
                );
                Root!.Input.DispatchPointer(wheel);
                await Settle();
            }
            Check(IsActiveTab(a) && tabs.Count == 1 && !Arrows(), "No arrows with room to spare");
            var original = data;
            tabs.AddRange(files.Skip(1));
            Invalidate();
            await Settle();
            await capture("tab-scroll-start");
            Check(Arrows() && Disabled("tabLeft") && !Disabled("tabRight"), "Only forward enabled initially");
            var view = Find("tabs").BoundingRect;
            var clipped = walk(Root!.RootElement).First(e => e.Classes.Contains("repoTab") && e.BoundingRect.Right > view.Right + .5);
            await Click(0, PointerButtons.Left, "tabRight");
            Check(tabScroll.OffsetX > 0 && Math.Abs(clipped.BoundingRect.Right - view.Right) < 1, "Reveal entire next tab");
            // A long tab on the right may have pushed several shorter tabs past the left edge.
            for (var i = 0; i < tabs.Count && tabScroll.OffsetX > .5; i++)
            {
                var previous = tabScroll.OffsetX;
                var before = walk(Root!.RootElement).Last(e => e.HasClass("repoTab") && e.BoundingRect.Left < view.Left - .5);
                await Click(0, PointerButtons.Left, "tabLeft");
                Check(tabScroll.OffsetX < previous && Math.Abs(before.BoundingRect.Left - view.Left) < 1, "Reveal previous tab");
            }
            Check(tabScroll.OffsetX < .5, "Return to beginning");
            await Wheel(Find("tabCaption", 1), 0, -100);
            Check(Math.Abs(tabScroll.OffsetX - 100) < 1, "Vertical wheel over caption");
            await Wheel(Find("tabClose", 2), 0, -100);
            Check(Math.Abs(tabScroll.OffsetX - 200) < 1, "Wheel over close icon");
            await Wheel(Find("repoTab", 3), 20, 0, true);
            Check(Math.Abs(tabScroll.OffsetX - 180) < 1, "Precise horizontal wheel");
            await Wheel(Find("repoTab", 3), 0, 80, false, KeyModifiers.Shift);
            Check(Math.Abs(tabScroll.OffsetX - 100) < 1, "Shift wheel");
            await capture("tab-scroll-middle");
            await Wheel(Find("tabRight"), 0, -5000);
            Check(Disabled("tabRight") && !Disabled("tabLeft") && Math.Abs(tabScroll.MaxOffset.X - tabScroll.OffsetX) < 1, "Clamped at right edge");
            await Click(0, PointerButtons.Left, "tabRight");
            Check(dialog == null && Math.Abs(tabScroll.MaxOffset.X - tabScroll.OffsetX) < 1, "Disabled arrow is inert");
            await Wheel(Find("repoTab", tabs.Count - 1), 0, 5000);
            Check(Disabled("tabLeft") && tabScroll.OffsetX < .5, "Scroll back from end");
            Check(dialog == null && page == "history" && IsActiveTab(a) && tabs.SequenceEqual(files) && data == original, "Scrolling preserves selection, order and repository");
            HostWindow!.Resize(new Size(1080, 680));
            await Settle();
            Check(Arrows() && Find("quit").BoundingRect.Right <= HostWindow.ClientSize.Width + 1, "Narrow window keeps all title bar buttons");
            await Click(0, PointerButtons.Left, "tabRight");
            await capture("tab-scroll-compact");
            Check(
                Find("tabLeft").BoundingRect.Right <= Find("tabs").BoundingRect.Left + .5 && Find("tabRight").BoundingRect.Left >= Find("tabs").BoundingRect.Right - .5,
                "Arrows do not cover tab content"
            );
            tabs.RemoveRange(5, tabs.Count - 5);
            Invalidate();
            await Settle();
            Check(Arrows(), "Overflow after shrinking window");
            HostWindow.Resize(new Size(1640, 840));
            await Settle();
            Check(!Arrows() && tabScroll.MaxOffset.X < .5, "Arrows hidden after widening window");
            HostWindow.Resize(new Size(1080, 680));
            await Settle();
            Check(Arrows(), "Arrows return on resize");
            CloseTab(a, CloseScope.Others);
            await Settle();
            Check(!Arrows() && tabScroll.OffsetX == 0, "No controls after closing other tabs");
        }
        else if (step == "seed")
        {
            Check(IsActiveTab(a) && tabs.Count == 1, "Explicit repository in an empty profile");
            tabs.AddRange([b, c, d]);
            Save();
            Invalidate();
            await Settle();
            var snapshot = data;
            commit = "不写入会话的草稿";
            await Drag(1, 3, false, "tab-drag");
            Check(tabs.SequenceEqual([a, c, d, b]) && snapshot == data && commit == "不写入会话的草稿", "Background drag preserves selection and draft");
            await Drag(3, 0, true);
            Check(tabs.SequenceEqual([a, c, d, b]) && snapshot == data, "Escape cancels drag");
            await Drag(0, 2);
            Check(tabs.SequenceEqual([c, d, a, b]) && IsActiveTab(a) && snapshot == data, "Drag selected tab toward the right");
            await Drag(3, 0);
            Check(tabs.SequenceEqual([b, c, d, a]) && snapshot == data, "Drag toward the left");
            await Click(1);
            Check(tabs.SequenceEqual([b, d, a]) && snapshot == data && IsActiveTab(a), "Middle close background tab");
            await Click(0, PointerButtons.Left);
            Check(IsActiveTab(b), "Left click after a drag switches repositories");
            await Click(0);
            Check(IsActiveTab(d) && tabs.SequenceEqual([d, a]), "Middle close active tab selects its neighbor");
            await Open(b);
            await Open(a);
            await Settle();
            await Click(1, PointerButtons.Left, "nav");
            Check(page == "work" && tabs.SequenceEqual([d, a, b]) && IsActiveTab(a), "Exit with non-first tab and working copy selected");
        }
        else if (step == "restore")
        {
            Check(tabs.SequenceEqual([d, a, b]) && IsActiveTab(a) && page == "work" && commit == "不写入会话的草稿", "Relaunch restores tabs and a separate draft");
            commit = "";
            await capture("tab-restored");
            await Click(2, PointerButtons.Middle, "tabClose");
            Check(IsActiveTab(a) && tabs.SequenceEqual([d, a]), "Middle click on the x closes once");
            await Click(0, PointerButtons.Left, "nav");
            tabs.AddRange(files.Skip(4));
            Save();
            Invalidate();
            await Settle();
            Check(tabScroll.MaxOffset.X > 0, "Overflow fixture");
            var view = Find("tabs").BoundingRect;
            var end = new Point(view.Right - 4, view.Center.Y);
            Send(RawPointerEventType.Down, Find("repoTab").BoundingRect.Center);
            Send(RawPointerEventType.Move, end);
            for (var i = 0; i < 90 && tabScroll.OffsetX < tabScroll.MaxOffset.X - .5; i++)
                await Task.Delay(45);
            await Task.Delay(160);
            Check(tabScroll.OffsetX > 0 && tabScroll.OffsetX >= tabScroll.MaxOffset.X - .5, "Scroll while dragging");
            Send(RawPointerEventType.Up, end);
            await Settle();
            Check(tabs.Last() == d && IsActiveTab(a), "Reorder beyond viewport without selecting dragged tab");
            await Click(tabs.Count - 1, PointerButtons.Left);
            Check(IsActiveTab(d), "Click scrolled tab");
        }
        else if (step == "overflow")
        {
            Check(IsActiveTab(d) && tabs.Last() == d && tabs.Count == files.Count - 2, "Last active repository restored with long strip");
            var bounds = Find("tabs").BoundingRect;
            var last = Find("repoTab", tabs.Count - 1).BoundingRect;
            Check(last.Left >= bounds.Left - 1 && last.Right <= bounds.Right + 1, "Revealed the restored tab");
            CloseTab(d, CloseScope.Others);
            await Settle();
            Check(tabs.SequenceEqual([d]), "Close others after restore");
            await Click(0);
            Check(home && tabs.Count == 0, "Middle close final tab");
        }
        else if (step == "empty")
            Check(home && tabs.Count == 0, "Empty strip remains empty after restart");
        else if (step == "missing")
            Check(tabs.SequenceEqual([b, a]) && IsActiveTab(a), "Skip missing saved repository and select neighbor");
        else if (step == "override")
        {
            Check(tabs.SequenceEqual([b, a, c]) && IsActiveTab(c), "Explicit path overrides saved selection while retaining tabs");
            await Click(2, PointerButtons.Left, "nav");
            Check(page == "stash", "Leave on the stash page");
        }
        else if (step == "stash")
        {
            Check(tabs.SequenceEqual([b, a, c]) && IsActiveTab(c) && page == "stash", "Relaunch restores stash page");
            await Click(0, PointerButtons.Left, "word");
            Check(home && tabs.Count == 3, "Choose home without closing repository tabs");
        }
        else if (step == "home")
        {
            Check(home && tabs.SequenceEqual([b, a, c]), "Explicit home restores with open tabs");
            await Click(1, PointerButtons.Left);
            Check(IsActiveTab(a) && page == "history" && tabs.SequenceEqual([b, a, c]), "Open existing tab from restored home");
        }
        else
            throw new Exception("Unexpected phase");
    }
}
#endif
