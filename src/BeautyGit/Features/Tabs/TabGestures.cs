namespace BeautyGit;

public sealed partial class MainPage
{
    readonly record struct TabEdge(string Path, double Width, double Left, double Right);

    sealed class TabRail
    {
        public readonly ScrollController Scroll = new() { ScrollAnchoring = false };
        public bool Left,
            Right;
        public bool Overflow => Left || Right;
        public double Viewport,
            ActiveStart,
            ActiveWidth;
        public int Minimum,
            WheelVersion;
        public TabEdge? Leading,
            Trailing;
    }

    readonly TabRail pinnedRail = new(),
        regularRail = new();
    string? revealTab;
    bool suppressTabClick;
    TabPress? tabPress;

    sealed class TabPress(string path, Element source, PointerEvent down)
    {
        public readonly string Path = path;
        public readonly Element Source = source;
        public readonly long Pointer = down.PointerId;
        public readonly bool Middle = down.Button == PointerButtons.Middle;
        public readonly Point Start = down.Position;
        public Point Position = down.Position;
        public bool Moving;
        public int Slot = -1;
    }

    Node TabStrip()
    {
        var count = pinnedTabs.Count;
        if (count == 0)
            return TabGroup(regularRail, 0, tabs.Count);
        if (count == tabs.Count)
            return TabGroup(pinnedRail, 0, count);
        return Box("tabBands", TabGroup(pinnedRail, 0, count), Box("pinDivider"), TabGroup(regularRail, count, tabs.Count - count));
    }

    Div TabGroup(TabRail group, int start, int count)
    {
        var strip = ListBox("tabs", Enumerable.Range(start, count).Select(i => RepositoryTab(tabs[i], i)));
        strip.Key = "repositories";
        strip.ScrollController = group.Scroll;
        strip.OnScroll = _ =>
        {
            UpdateTabArrows(group);
            CheckTabEdges(group);
        };
        var rail = Box("tabRail", group.Overflow ? TabArrow(group, false, group.Left) : null, strip, group.Overflow ? TabArrow(group, true, group.Right) : null);
        rail.Key = group == pinnedRail ? "pinned" : "regular";
        if (count < tabs.Count && group.Minimum > 0)
            rail.Style = $"min-width:{group.Minimum}px";
        rail.OnWheel = e => ScrollTabWheel(group, e);
        return rail;
    }

    Node TabArrow(TabRail group, bool right, bool enabled)
    {
        var title = right ? Strings.ScrollTabsRight : Strings.ScrollTabsLeft;
        var css = "tool tabStep " + (right ? "tabRight" : "tabLeft");
        var icon = Icon(right ? L.ChevronRight : L.ChevronLeft, 16);
        var arrow = enabled ? Hit(css, () => StepTabs(group.Scroll, right), icon) : Box(css + " atEdge", icon);
        arrow.AriaLabel = title;
        arrow.AriaDisabled = !enabled;
        return arrow;
    }

    // Compare against the entire rail, including the space currently occupied by
    // the arrows. This lets them disappear as soon as the tabs fit again.
    void UpdateTabArrows(TabRail group)
    {
        var scroll = group.Scroll;
        if (!IsMounted || scroll.Element?.Parent is not { } rail)
            return;
        double available = rail.BoundingRect.Width;
        var overflow = available > 0 && scroll.ContentSize.Width > available + .5;
        var left = overflow && scroll.OffsetX > .5;
        var right = overflow && scroll.MaxOffset.X - scroll.OffsetX > .5;
        if (group.Left == left && group.Right == right)
            return;
        group.Left = left;
        group.Right = right;
        Invalidate();
    }

    // Preserve the measured width for stepping/dragging, but never expose an orphan close button.
    void CheckTabEdges(TabRail group)
    {
        if (group.Scroll.Element is not { } panel)
            return;
        TabEdge? left = null,
            right = null;
        var view = panel.BoundingRect;
        if (group.Overflow && tabPress?.Moving != true)
        {
            foreach (var tab in panel.Children)
            {
                var bounds = tab.BoundingRect;
                if (bounds.Right <= view.Left || bounds.Left >= view.Right || tab.AriaLabel is not { } path)
                    continue;
                double start = Math.Max(0, view.Left - bounds.Left),
                    end = Math.Max(0, bounds.Right - view.Right);
                if (start > 1)
                    left = new(path, bounds.Width, start, end);
                else if (end > 1)
                    right = new(path, bounds.Width, start, end);
            }
        }
        if (left == group.Leading && right == group.Trailing)
            return;
        group.Leading = left;
        group.Trailing = right;
        Invalidate();
    }

    void LayoutTabs(UIRoot root)
    {
        if (!IsMounted)
            return;
        var count = pinnedTabs.Count;
        if (count > 0 && count < tabs.Count && pinnedRail.Scroll.Element?.Parent?.Parent is { } bands)
        {
            // Keep a group whole if it fits with room for a regular tab and
            // its arrows on the other side. Split evenly if both need scrolling.
            var available = Math.Max(0, (int)bands.BoundingRect.Width - 11); // divider and margins
            var pins = (int)Math.Ceiling(pinnedRail.Scroll.ContentSize.Width);
            var normal = (int)Math.Ceiling(regularRail.Scroll.ContentSize.Width);
            var reserve = Math.Min(available / 2, Math.Max(218, available * 2 / 5));
            var split =
                pins <= available - reserve ? pins
                : normal <= available - reserve ? available - normal
                : available / 2;
            var fixedWidth = Math.Min(split, pins);
            var normalWidth = Math.Min(available - split, normal);
            if (pinnedRail.Minimum != fixedWidth || regularRail.Minimum != normalWidth)
            {
                pinnedRail.Minimum = fixedWidth;
                regularRail.Minimum = normalWidth;
                Invalidate();
                return;
            }
        }
        if (count > 0)
            LayoutGroup(pinnedRail, 0);
        if (count < tabs.Count)
            LayoutGroup(regularRail, count);
    }

    void LayoutGroup(TabRail group, int start)
    {
        var hadArrows = group.Overflow;
        UpdateTabArrows(group);
        if (group.Scroll.Element is not { } panel || hadArrows != group.Overflow)
            return;
        CheckTabEdges(group);
        var view = panel.BoundingRect;
        var resized = Math.Abs(view.Width - group.Viewport) > .5;
        group.Viewport = view.Width;
        if (tabPress != null || view.Width <= 0)
            return;
        var requested = revealTab != null && pinnedTabs.Contains(revealTab) == (group == pinnedRail);
        var path =
            requested ? revealTab
            : !home ? repo?.Root
            : null;
        if (path == null)
            return;
        if (requested)
        {
            revealTab = null;
            group.WheelVersion++;
        }
        var index = tabs.FindIndex(p => Projects.Paths.Equals(p, path)) - start;
        if (index < 0 || index >= panel.Children.Count)
            return;
        var item = panel.Children[index].BoundingRect;
        // Changes to earlier captions and status badges can clip the active tab too.
        // A manual scroll must still be free to move it out of view.
        var first = item.Left - view.Left + group.Scroll.OffsetX;
        var moved = Math.Abs(first - group.ActiveStart) > 1 || Math.Abs(item.Width - group.ActiveWidth) > 1;
        group.ActiveStart = first;
        group.ActiveWidth = item.Width;
        if (!requested && !resized && !moved)
            return;
        double delta = item.Left < view.Left || item.Width > view.Width ? item.Left - view.Left : Math.Max(0, item.Right - view.Right);
        if (Math.Abs(delta) > .5)
            ScrollTabsBy(group.Scroll, delta);
    }

    static void ScrollTabsBy(ScrollController tabScroll, double delta)
    {
        var next = Math.Clamp(tabScroll.OffsetX + delta, 0, tabScroll.MaxOffset.X);
        if (next != tabScroll.OffsetX)
            tabScroll.JumpTo(next, 0);
    }

    void StepTabs(ScrollController tabScroll, bool right)
    {
        if (tabPress != null || tabScroll.Element is not { } panel)
            return;
        var view = panel.BoundingRect;
        // Expose the first clipped tab in the requested direction, regardless of
        // caption length. The selected repository does not change.
        for (var i = 0; i < panel.Children.Count; i++)
        {
            var item = panel.Children[right ? i : panel.Children.Count - 1 - i].BoundingRect;
            double delta = right ? item.Right - view.Right : item.Left - view.Left;
            if (right ? delta > .5 : delta < -.5)
            {
                ScrollTabsBy(tabScroll, delta);
                return;
            }
        }
    }

    void ScrollTabWheel(TabRail group, WheelEvent e)
    {
        var tabScroll = group.Scroll;
        if (tabScroll.MaxOffset.X <= 0 || tabPress != null || e.DefaultPrevented)
            return;
        double delta = Math.Abs(e.DeltaX) > Math.Abs(e.DeltaY) ? e.DeltaX : e.DeltaY;
        if (delta == 0 || !double.IsFinite(delta))
            return;
        e.PreventDefault();
        e.StopPropagation();
        ScrollTabsBy(
            tabScroll,
            delta
                * (
                    e.DeltaMode switch
                    {
                        WheelDeltaMode.Line => WheelDeltas.PixelsPerLine,
                        WheelDeltaMode.Page => tabScroll.ViewportSize.Width,
                        _ => 1,
                    }
                )
        );
        _ = SettleTabs(group, ++group.WheelVersion);
    }

    async Task SettleTabs(TabRail group, int version)
    {
        // Let a sequence of wheel or touchpad deltas finish before aligning the strip.
        await Task.Delay(450);
        var scroll = group.Scroll;
        if (!IsMounted || group.WheelVersion != version || tabPress != null || scroll.Element is not { } panel || scroll.OffsetX < 1 || scroll.MaxOffset.X - scroll.OffsetX < 1)
            return;
        var view = panel.BoundingRect;
        double shift = view.Width;
        foreach (var child in panel.Children)
        {
            var bounds = child.BoundingRect;
            foreach (double delta in new[] { bounds.Left - view.Left, bounds.Right - view.Right })
                if (Math.Abs(delta) < Math.Abs(shift))
                    shift = delta;
        }
        if (Math.Abs(shift) > 1 && Math.Abs(shift) < view.Width)
            ScrollTabsBy(scroll, shift);
    }

    void BindTabGestures(Div tab, string path, int index)
    {
        var pinned = pinnedTabs.Contains(path);
        var rail = pinned ? pinnedRail : regularRail;
        var clipped = rail.Leading?.Path == path ? rail.Leading : rail.Trailing;
        if (clipped is { } edge && edge.Path == path)
        {
            // Keep the original box in the scroll layout. Use its visible part for a
            // short, clickable name and show close/pin only on fully visible tabs.
            var visible = edge.Width - edge.Left - edge.Right;
            if (visible < 46)
                tab.Class += " edgeTab";
            else
            {
                tab.Class += visible < 78 ? " compactTab captionOnly" : " compactTab";
                tab.Style = FormattableString.Invariant($"width:{edge.Width:0.##}px;padding-left:{edge.Left + 5:0.##}px;padding-right:{edge.Right + 5:0.##}px");
            }
        }
        tab.OnFocusIn = _ =>
        {
            if (tabPress != null || rail.Scroll.Element is not { } panel)
                return;
            var offset = index - (pinned ? 0 : pinnedTabs.Count);
            if (offset < 0 || offset >= panel.Children.Count)
                return;
            var view = panel.BoundingRect;
            var bounds = panel.Children[offset].BoundingRect;
            double delta = bounds.Left < view.Left ? bounds.Left - view.Left : Math.Max(0, bounds.Right - view.Right);
            if (Math.Abs(delta) > 1)
            {
                rail.WheelVersion++;
                ScrollTabsBy(rail.Scroll, delta);
            }
        };
        if (tabPress is { Moving: true } drag && pinnedTabs.Contains(drag.Path) == pinned)
        {
            var end = pinned ? pinnedTabs.Count : tabs.Count;
            if (Projects.Paths.Equals(path, drag.Path))
                tab.Class += " draggingTab";
            if (drag.Slot == index)
                tab.Children.Add(Box("tabInsert insertBefore"));
            if (drag.Slot == end && index == end - 1)
                tab.Children.Add(Box("tabInsert insertAfter"));
        }
        var context = tab.OnPointerDown;
        tab.OnPointerDown = e =>
        {
            if (tabPress != null || busy != "" || MenuVisible || dialog != null && !InPreferences)
                return;
            suppressTabClick = false;
            if (e.Button == PointerButtons.Right)
            {
                context?.Invoke(e);
                return;
            }
            if (e.Button is not (PointerButtons.Left or PointerButtons.Middle))
                return;
            if (e.Button == PointerButtons.Left)
            {
                if ((pinned ? pinnedTabs.Count : tabs.Count - pinnedTabs.Count) < 2)
                    return;
                for (var node = e.Target; node != null && node != e.CurrentTarget; node = node.Parent)
                    if (node.HasClass("tabClose") || node.HasClass("tabPin"))
                        return;
            }
            else
            {
                e.PreventDefault();
                e.StopPropagation();
                suppressTabClick = true;
            }
            tabPress = new(path, e.CurrentTarget!, e);
            e.CurrentTarget!.SetPointerCapture(e.PointerId);
        };
        tab.OnPointerMove = e =>
        {
            if (tabPress is not { } press || press.Pointer != e.PointerId || press.Middle)
                return;
            press.Position = e.Position;
            if (!press.Moving)
            {
                if (Math.Abs(e.Position.X - press.Start.X) < 5 && Math.Abs(e.Position.Y - press.Start.Y) < 5)
                    return;
                press.Moving = true;
                suppressTabClick = true;
                Invalidate();
                _ = ScrollWhileDragging(press);
            }
            e.PreventDefault();
            e.StopPropagation();
            UpdateTabSlot(press);
        };
        tab.OnPointerUp = e =>
        {
            if (tabPress is not { } press || press.Pointer != e.PointerId)
                return;
            press.Position = e.Position;
            if (press.Moving)
                UpdateTabSlot(press);
            EndTabPress();
            if (!press.Middle && !press.Moving)
                return;
            e.PreventDefault();
            e.StopPropagation();
            if (busy != "" || MenuVisible)
                return;
            if (press.Middle)
            {
                if (press.Source.BoundingRect.Contains(e.Position))
                    CloseTab(press.Path);
            }
            else if (TabSession.Move(tabs, press.Path, press.Slot, pinnedTabs.Count))
            {
                revealTab = press.Path;
                Save();
                Invalidate();
            }
        };
        tab.OnPointerCancel = e =>
        {
            if (tabPress?.Pointer == e.PointerId)
                EndTabPress();
        };
        tab.OnClickCapture = e =>
        {
            if (!suppressTabClick)
                return;
            e.PreventDefault();
            e.StopPropagation();
        };
    }

    void EndTabPress()
    {
        if (tabPress is not { } press)
            return;
        tabPress = null;
        if (press.Source.HasPointerCapture(press.Pointer))
            press.Source.ReleasePointerCapture(press.Pointer);
        if (press.Moving)
            Invalidate();
    }

    void UpdateTabSlot(TabPress press)
    {
        var strip = press.Source.Parent;
        if (strip == null)
            return;
        var slot = -1;
        var point = press.Position;
        var bounds = strip.BoundingRect;
        if (point.Y >= bounds.Top - 10 && point.Y <= bounds.Bottom + 10)
        {
            slot = 0;
            var from = press.Source.IndexInParent;
            foreach (var child in strip.Children)
            {
                double center = child.BoundingRect.Center.X;
                if (point.X < center || point.X == center && slot <= from)
                    break;
                slot++;
            }
            if (slot == from || slot == from + 1)
                slot = -1;
            else if (!pinnedTabs.Contains(press.Path))
                slot += pinnedTabs.Count;
        }
        if (press.Slot != slot)
        {
            press.Slot = slot;
            Invalidate();
        }
    }

    async Task ScrollWhileDragging(TabPress press)
    {
        var tabScroll = (pinnedTabs.Contains(press.Path) ? pinnedRail : regularRail).Scroll;
        while (tabPress == press && IsMounted && tabScroll.MaxOffset.X > 0)
        {
            await Task.Delay(32);
            if (tabPress != press || !IsMounted || tabScroll.Element is not { } panel)
                return;
            var rect = panel.BoundingRect;
            var point = press.Position;
            if (point.Y < rect.Top - 10 || point.Y > rect.Bottom + 10)
                continue;
            var step =
                point.X < rect.Left + 22 ? -16
                : point.X > rect.Right - 22 ? 16
                : 0;
            if (step == 0)
                continue;
            var next = Math.Clamp(tabScroll.OffsetX + step, 0, tabScroll.MaxOffset.X);
            if (next == tabScroll.OffsetX)
                continue;
            tabScroll.JumpTo(next, 0);
            UpdateTabSlot(press);
        }
    }
}
