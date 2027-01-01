namespace BeautyGit;

public sealed partial class MainPage
{
    delegate void MenuItem(string key, SvgDocument icon, string label, Action apply, string? shortcut = null, bool enabled = true);
    delegate void Populate(MenuItem add, Action divider);

    sealed record Entry(string Key, SvgDocument Icon, string Label, Action? Invoke, string? Shortcut, bool Enabled, Populate? Child, BranchTarget? Branch = null)
    {
        public string IconClass =>
            Branch == null ? ""
            : Branch.Remote == null ? "historyLocal"
            : "historyRemote";
    }

    sealed class MenuItems
    {
        public readonly List<Entry?> All = [];
        public bool RestoreFocus = true;

        public void Add(string key, SvgDocument icon, string label, Action invoke, string? shortcut = null, bool enabled = true) =>
            All.Add(new(key, icon, label, invoke, shortcut, enabled, null));

        public void Divider()
        {
            if (All.Count > 0 && All[^1] != null)
                All.Add(null);
        }

        public void Sub(string key, SvgDocument icon, string label, Populate child, BranchTarget? branch = null) => All.Add(new(key, icon, label, null, null, true, child, branch));
    }

    sealed record Commands(Action Invoke, bool OpensChild);

    readonly List<Commands> primaryMenu = [],
        secondaryMenu = [];
    HistoryTarget? commitMenu;
    bool inCurrent;
    MenuItems? actionMenu;
    bool MenuVisible => actionMenu != null || menuTarget != null || commitMenu != null;
    int menuIndex = -1,
        childIndex = -1,
        flyoutTop;
    Entry? expandedEntry;
    string? openChild => expandedEntry?.Key;
    string? hoveredItem;
    int hoverVersion;

    void StartMenu(Point point)
    {
        // Keep the command target bound to the repository the user clicked.
        if (!MenuVisible)
        {
            Root?.Input.UpdateHover(null, default);
            CancelTabNavigation();
        }
        menuTarget = null;
        commitMenu = null;
        commitFileMenu = null;
        treeEntryMenu = null;
        actionMenu = null;
        workMenu = null;
        tabMenuPath = null;
        menuPoint = point;
        expandedEntry = null;
        hoveredItem = null;
        hoverVersion++;
        menuIndex = childIndex = -1;
        primaryMenu.Clear();
        secondaryMenu.Clear();
    }

    void OpenActions(Point point, Action<MenuItems> populate)
    {
        if (MenuVisible || busy != "" || dialog != null)
            return;
        branchLookup?.Cancel();
        StartMenu(point);
        actionMenu = new();
        populate(actionMenu);
        Invalidate();
    }

    void AttachActions(Div row, Action<MenuItems> populate)
    {
        var key = row.OnKeyDown;
        row.OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Right)
                return;
            e.PreventDefault();
            e.StopPropagation();
            e.CurrentTarget?.Focus();
            OpenActions(e.Position, populate);
        };
        row.OnKeyDown = e =>
        {
            if (e.Key == "ContextMenu" || e.Key == "F10" && e.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                e.PreventDefault();
                e.StopPropagation();
                OpenActions(e.CurrentTarget!.BoundingRect.Center, populate);
            }
            else
                key?.Invoke(e);
        };
    }

    void CloseBranchMenu()
    {
        StartMenu(default);
        Invalidate();
    }

    void BranchMenuKey(KeyEvent e)
    {
        e.PreventDefault();
        e.StopPropagation();
        if (tabMenuPath is { } path && TabShortcut(e, path))
            return;
        if (workMenu is { } files && FileShortcut(e, files, true))
            return;
        if (commitFileMenu is { } fileEntry && CommitFileShortcut(e, fileEntry.Revision, fileEntry.File, true))
            return;
        if (treeEntryMenu is { } treeEntry && TreeEntryShortcut(e, treeEntry.Path, true))
            return;
        if (actionMenu?.All.Any(item => item?.Key == "copyIds") == true && e.HasPrimaryModifier && e.Key.ToUpperInvariant() == "C")
        {
            CloseBranchMenu();
            CopySelection();
            return;
        }
        if (menuTarget is { } target)
            BranchShortcut(e, target);
        if (expandedEntry?.Branch is { } branch)
            BranchShortcut(e, branch);
        if (commitMenu is { } targetCommit && HistoryShortcut(e, targetCommit))
            return;
        if (!MenuVisible)
            return;
        hoverVersion++;
        hoveredItem = null;
        var child = openChild != null;
        if (child && e.Key is "Escape" or "ArrowLeft" or "Left")
        {
            expandedEntry = null;
            childIndex = -1;
            Invalidate();
            return;
        }
        if (e.Key is "Escape" or "Tab")
        {
            CloseBranchMenu();
            return;
        }
        var actions = child ? secondaryMenu : primaryMenu;
        ref var index = ref (child ? ref childIndex : ref menuIndex);
        if (actions.Count == 0)
            return;
        if (e.Key is "ArrowDown" or "Down")
            index = (index + 1) % actions.Count;
        else if (e.Key is "ArrowUp" or "Up")
            index = index <= 0 ? actions.Count - 1 : index - 1;
        else if (index >= 0 && index < actions.Count && (e.Key is "Enter" or " " || e.Key is "Right" or "ArrowRight" && actions[index].OpensChild))
        {
            actions[index].Invoke();
            if (openChild != null)
                childIndex = 0;
        }
        else
            return;
        Invalidate();
    }

    async void HoverEntry(Entry item, int top)
    {
        if (hoveredItem == item.Key)
            return;
        hoveredItem = item.Key;
        var id = ++hoverVersion;
        var next = item.Child == null ? null : item;
        if (next?.Key == openChild)
            return;
        await Task.Delay(145);
        if (!IsMounted || id != hoverVersion || !MenuVisible)
            return;
        flyoutTop = top;
        expandedEntry = next;
        childIndex = -1;
        Invalidate();
    }

    Node ContextPopup()
    {
        var items = actionMenu ?? new MenuItems();
        if (menuTarget is { } branch)
            FillBranchMenu(branch, items.Add, items.Divider);
        else if (commitMenu != null)
            HistoryMenu(commitMenu, items);
        var size = HostWindow!.ClientSize;
        int vw = (int)size.Width,
            vh = (int)size.Height;
        var rowHeight = vh < 740 ? 26 : 29;
        var childKey = openChild;
        var parentTop = 0;
        int Needed(Entry item) =>
            TextWidth(item.Label)
            + 76
            + (
                item.Child != null ? 21
                : item.Shortcut == null ? 0
                : TextWidth(item.Shortcut) + 12
            );
        int Width(MenuItems m, int min, int max) => Math.Clamp(m.All.OfType<Entry>().Select(Needed).DefaultIfEmpty().Max(), min, max);
        var maximum = Math.Min(820, commitMenu != null || workMenu != null ? vw / 2 - 12 : vw - 24);
        var pw = Width(
            items,
            workMenu != null ? 238
                : actionMenu != null ? 212
                : menuTarget?.IsRoot == true ? 240
                : commitMenu != null ? 270
                : 326,
            maximum
        );
        var left = Math.Clamp((int)menuPoint.X, 8, vw - pw - 8);
        int rightSpace = vw - left - pw - 11,
            leftSpace = left - 11;
        MenuItems? children = null;
        var childWidth = 0;
        var parent = childKey == null ? null : items.All.FirstOrDefault(x => x?.Key == childKey);
        const int titleInsets = 62;
        var titleWidth = parent?.Branch == null ? 0 : TextWidth(parent.Label, prefs.Fonts.UiSize - 1, 500);
        if (parent?.Child is { } fill)
        {
            children = new();
            fill(children.Add, children.Divider);
            var minimum = parent.Branch == null ? 208 : Math.Max(245, titleWidth + titleInsets);
            var available = Math.Min(maximum, Math.Max(leftSpace, rightSpace));
            childWidth = Width(children, Math.Min(minimum, available), available);
        }
        var flip = childWidth > rightSpace;
        Div Panel(MenuItems menu, bool nested, int width, int px, int py)
        {
            var actions = nested ? secondaryMenu : primaryMenu;
            actions.Clear();
            var kind =
                nested ? "flyout"
                : commitMenu != null ? "commitPopup"
                : "refPopup";
            var panel = Box("branchPopup column scroll " + kind + (nested && parent?.Branch != null ? " historyBranchFlyout" : ""));
            panel.Key = nested ? "child-" + childKey : kind;
            var height = 12;
            if (nested && parent?.Branch is { } target)
            {
                var header = Box("line historyBranchTitle", Icon(parent.Icon, 15, parent.IconClass), T(target.Name, "small medium grow wrap actionLabel"));
                panel.Children.Add(header);
                panel.Children.Add(Box("branchDivider"));
                height += 38 + ((titleWidth - 1) / (width - titleInsets)) * 20;
            }
            foreach (var item in menu.All)
            {
                if (item == null)
                {
                    panel.Children.Add(Box("branchDivider"));
                    height += 7;
                    continue;
                }
                var sub = item.Child != null;
                int i = actions.Count,
                    y = height - 6;
                var chosen = item.Enabled && (i == (nested ? childIndex : menuIndex) || !nested && item.Key == childKey);
                void Go()
                {
                    if (!item.Enabled)
                        return;
                    if (sub)
                    {
                        hoverVersion++;
                        expandedEntry = item;
                        menuIndex = i;
                        childIndex = -1;
                        flyoutTop = parentTop + y;
                        Invalidate();
                        return;
                    }
                    CloseBranchMenu();
                    if (InPreferences)
                        Dismiss();
                    item.Invoke!();
                }
                if (item.Enabled)
                    actions.Add(new(Go, sub));
                var cls =
                    "line branchAction cmd-"
                    + item.Key
                    + (
                        !item.Enabled ? " unavailable"
                        : chosen ? " keyboardChoice"
                        : ""
                    )
                    + (item.Key is "delete" or "deleteTag" or "drop" or "discardFile" ? " dangerItem" : "");
                var row = Hit(
                    cls,
                    Go,
                    Icon(item.Icon, 15, item.IconClass),
                    T(item.Label, "small grow wrap actionLabel"),
                    sub ? Icon(flip && item.Key == childKey ? L.ChevronLeft : L.ChevronRight, 13, "muted")
                        : item.Shortcut != null ? T(item.Shortcut, "tiny menuNote")
                        : null
                );
                row.Key = item.Key;
                row.AriaLabel = item.Label;
                row.Style = $"min-height:{rowHeight}px;";
                if (!item.Enabled)
                {
                    row.AriaDisabled = true;
                    row.TabIndex = -1;
                }
                var need = Needed(item);
                if (need > width)
                    height += (need / width) * 22;
                row.OnPointerMove = e =>
                {
                    if (nested)
                    {
                        hoverVersion++;
                        hoveredItem = childKey;
                        if (childIndex != -1)
                            Update(() => childIndex = -1);
                        return;
                    }
                    if (menuIndex != -1)
                        Update(() => menuIndex = -1);
                    if (commitMenu != null || workMenu != null)
                        HoverEntry(item, (int)e.CurrentTarget!.BoundingRect.Top - 6);
                };
                if (sub)
                {
                    row.OnPointerLeave = _ =>
                    {
                        if (hoveredItem == item.Key)
                        {
                            hoveredItem = null;
                            hoverVersion++;
                        }
                    };
                    row.OnClick = e =>
                    {
                        e.StopPropagation();
                        Go();
                        flyoutTop = (int)e.CurrentTarget!.BoundingRect.Top - 6;
                    };
                }
                panel.Children.Add(row);
                height += rowHeight;
            }
            // Each row and divider can round up by half a pixel at fractional display scales.
            var rounding = commitMenu == null ? 0 : (menu.All.Count + 1) / 2;
            int x = Math.Clamp(px, 8, vw - width - 8),
                top = Math.Clamp(py, 8, Math.Max(8, vh - height - 8 - rounding));
            if (!nested)
                parentTop = top;
            panel.Style = $"left:{x}px;top:{top}px;width:{width}px;max-height:{vh - top - 8}px;";
            return panel;
        }
        var menuY = (int)menuPoint.Y;
        var primary = Panel(items, false, pw, left, tabMenuPath == null ? menuY : Math.Max(48, menuY));
        var layer = Box("branchMenuLayer", primary);
        if (children != null)
        {
            var cx = flip ? left - childWidth - 3 : left + pw + 3;
            layer.Children.Add(Panel(children, true, childWidth, cx, flyoutTop));
        }
        layer.OnPointerDown = e =>
        {
            if (e.Target == e.CurrentTarget)
            {
                e.PreventDefault();
                e.StopPropagation();
                CloseBranchMenu();
            }
        };
        layer.OnWheel = e =>
        {
            if (e.Target == e.CurrentTarget)
            {
                e.PreventDefault();
                CloseBranchMenu();
            }
        };
        layer.TabIndex = -1;
        layer.Role = Role.Menu;
        return new AwAUI.Controls.Primitives.FocusScope
        {
            Active = true,
            Children = [layer],
            OnMountAutoFocus = e =>
            {
                e.PreventDefault();
                e.Container.Focus(new FocusOptions { PreventScroll = true, FocusVisible = false });
            },
            OnUnmountAutoFocus = e =>
            {
                if (!items.RestoreFocus)
                    e.PreventDefault();
            },
        };
    }

    void FillBranchMenu(BranchTarget target, MenuItem add, Action divider)
    {
        if (target.IsRoot)
            RemoteMenu(target.Name, add, divider);
        else if (target.Remote is { } remote)
            RemoteBranchMenu(remote, add, divider);
        else
            LocalBranchMenu(target.Name, add, divider);
    }
}
