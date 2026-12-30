namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class CommitTrail
    {
        public readonly List<string> Items = [];
        public int At = -1;

        public void Record(string id)
        {
            if (At >= 0 && Items[At] == id)
                return;
            Items.RemoveRange(At + 1, Items.Count - At - 1);
            Items.Add(id);
            if (Items.Count > 100)
                Items.RemoveAt(0);
            At = Items.Count - 1;
        }
    }

    readonly Dictionary<string, CommitTrail> trails = new(Projects.Paths);

    CommitTrail Trail()
    {
        if (!trails.TryGetValue(repo!.Root, out var trail))
            trails[repo.Root] = trail = new();
        if (ViewedCommit is { } id)
            trail.Record(id);
        return trail;
    }

    void RecordCommit(string id) => Trail().Record(id);

    void Travel(int direction)
    {
        if (home || page != "history" || merge != null || dialog != null || MenuVisible || busy != "" || tabRead != null)
            return;
        var trail = Trail();
        var index = trail.At + direction;
        if (index >= 0 && index < trail.Items.Count)
            NavigateCommit(trail.Items[index], index);
    }

    async void NavigateCommit(string id, int index = -1)
    {
        var source = repo!;
        var rows = data!.History;
        var offset = historyOffset;
        branchLookup?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        branchLookup = request;
        var ct = request.Token;
        try
        {
            var target = await Task.Run(() => source.LocateCommit(id, rows, offset, ct), ct);
            if (!IsMounted || ct.IsCancellationRequested || repo != source || home || dialog != null || branchLookup != request)
                return;
            if (index >= 0)
                trails[source.Root].At = index;
            RevealCommit(target, ct, record: index < 0);
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                NotifyError(ex.Message);
        }
        finally
        {
            if (branchLookup == request)
                branchLookup = null;
            if (IsMounted)
                Invalidate();
        }
    }

    string[]? cycle;
    int cycleAt;

    // Tab is normally consumed by the focus manager before routed keys arrive.
    void PreviewShortcuts(KeyEvent e)
    {
        if (!e.HasPrimaryModifier || e.Key == "Control")
            cycle = null;
        if (e.IsComposing || busy != "" || MenuVisible || tabPress != null || panelDrag != null)
            return;
        if (dropdown != Dropdown.None)
        {
            DropdownKey(e);
            return;
        }
        if (CustomKey(e) || QuickKey(e))
            return;
        // When a zoom button unmounts there may no longer be a focused control.
        if (dialog == null && e.Key == "Escape" && (InFocusedHistory || InWork && focusDiff))
        {
            e.PreventDefault();
            e.StopPropagation();
            if (InFocusedHistory)
                ToggleHistoryFocus();
            else
                Update(() => focusDiff = false);
            return;
        }
        if (dialog != null && e.Key == "Escape")
        {
            e.PreventDefault();
            e.StopPropagation();
            RequestDismiss();
            return;
        }
        if (dialog != null || merge != null || e.PhysicalKey != PhysicalKey.Tab || !e.HasPrimaryModifier)
            return;
        e.PreventDefault();
        e.StopPropagation();
        CycleTabs(e.Modifiers.HasFlag(KeyModifiers.Shift));
    }

    void CycleTabs(bool backwards)
    {
        if (cycle == null)
        {
            cycle = snapshots.Select(t => t.Source.Root).Concat(tabs).Distinct(Projects.Paths).Where(path => tabs.Contains(path, Projects.Paths)).ToArray();
            cycleAt = Array.FindIndex(cycle, IsActiveTab);
        }
        if (cycle.Length == 0)
            return;
        cycleAt = cycleAt < 0 ? 0 : (cycleAt + cycle.Length + (backwards ? -1 : 1)) % cycle.Length;
        SelectTab(cycle[cycleAt]);
    }

    void QuickOpen()
    {
        var paths = snapshots.Select(t => t.Source.Root).Concat(tabs).Concat(prefs.Recent).Distinct(Projects.Paths).ToArray();
        void OpenPath(string path)
        {
            Dismiss();
            SelectTab(path);
        }
        Div Row(string path, bool active)
        {
            var tech = summaries.GetValueOrDefault(path)?.Technology ?? Technology.Empty;
            var row = Hit(
                "line quickItem" + (active ? " quickActive" : ""),
                () => OpenPath(path),
                Logo(tech.Icon, 16),
                Box(
                    "column grow",
                    T(projects.DisplayName(path), "medium small"),
                    Hint(path, T(FitLabel(path, 372, Math.Max(11, prefs.Fonts.UiSize - 2), path: true), "tiny muted"))
                ),
                IsActiveTab(path) ? Icon(L.Check, 14, "accent") : null
            );
            row.AriaLabel = path;
            return row;
        }
        ShowPicker("快速打开仓库", paths, OpenPath, Row, path => projects.DisplayName(path) + " " + path + " " + projects.For(path)?.Name);
    }

    void PickBranch(string heading, Action<BranchTarget> select)
    {
        var s = data!;
        var locals = s.OrderedBranches.Where(name => name != s.Branch).Select(name => new BranchTarget(name));
        var remotes = s.RemoteTrees.SelectMany(tree => tree.Nodes.SelectMany(node => node.Leaves()).Select(name => tree.Branches[name]));
        BranchPicker(heading, [.. locals, .. remotes.Select(branch => new BranchTarget(branch.FullName, branch))], select);
    }

    void BranchPicker(string heading, BranchTarget[] targets, Action<BranchTarget> select)
    {
        if (targets.Length == 0)
        {
            Show(heading, () => T("当前没有可选的分支。", "small muted"));
            return;
        }
        Div Row(BranchTarget target, bool active)
        {
            var name = target.Name;
            var remote = target.Remote != null;
            // Keep the same text width when the selection arrow moves between rows.
            var label = FitLabel(name, 390, prefs.Fonts.UiSize - 1, 500);
            var caption = T(label, "small medium grow");
            var row = Hit(
                "line branchResult" + (active ? " branchActive" : ""),
                () => select(target),
                Icon(remote ? L.Cloud : Graphic("branch"), 15, active ? "accent" : "muted"),
                label == name ? caption : Hint(name, caption),
                active ? Icon(L.ChevronRight, 15, "accent") : null
            );
            row.AriaLabel = remote ? $"远程分支 {name}" : name;
            return row;
        }
        ShowPicker(heading, targets, select, Row, target => target.Name, branches: true);
    }

    void ShowPicker<TItem>(string heading, TItem[] items, Action<TItem> select, Func<TItem, bool, Div> render, Func<TItem, string> searchText, bool branches = false)
    {
        var text = "";
        var cursor = 0;
        var scroll = new ScrollController { ScrollAnchoring = false };
        Node Picker()
        {
            var results = items.Where(item => Match(searchText(item), text)).ToArray();
            var placeholder = branches ? "搜索本地和远程分支" : "搜索仓库、项目或路径";
            var box = new Input
            {
                Class = (branches ? "edit branchQuery" : "edit quickInput") + (text.Length == 0 ? " emptyInput" : ""),
                AriaLabel = placeholder,
                Value = text,
                Key = "quick",
                Placeholder = placeholder,
                OnInput = e =>
                    Update(() =>
                    {
                        text = e.Value;
                        cursor = 0;
                    }),
            };
            void Navigate(KeyEvent e)
            {
                if (e.IsComposing || e.DefaultPrevented || e.Modifiers != KeyModifiers.None || results.Length == 0 || e.Key is not ("ArrowDown" or "ArrowUp" or "Enter"))
                    return;
                e.StopPropagation();
                e.PreventDefault();
                if (e.Key != "Enter")
                    Update(() => cursor = (cursor + results.Length + (e.Key == "ArrowDown" ? 1 : -1)) % results.Length);
                else if (!e.IsRepeat)
                    select(results[cursor]);
            }
            var list = Box(branches ? "column branchResults scroll" + (items.Length >= 6 ? " manyBranches" : "") : "column quickList scroll");
            for (var i = 0; i < results.Length; i++)
            {
                var row = render(results[i], cursor == i);
                row.Key = results[i];
                row.TabIndex = -1;
                list.Children.Add(row);
            }
            if (results.Length == 0)
                list.Children.Add(Box("empty", T(branches ? "没有匹配的分支" : "没有匹配的仓库", "muted small")));
            list.ScrollController = scroll;
            if (!branches)
                list.Style = $"height:{Math.Clamp(items.Length, 2, 5) * 52 + 4}px";
            Root!.RequestAfterLayout(() =>
            {
                if (scroll.Element is not { } panel || cursor >= panel.Children.Count)
                    return;
                var area = panel.BoundingRect;
                var item = panel.Children[cursor].BoundingRect;
                double shift = item.Top < area.Top ? item.Top - area.Top : Math.Max(0, item.Bottom - area.Bottom);
                if (Math.Abs(shift) > .5)
                    scroll.JumpTo(0, Math.Clamp(scroll.OffsetY + shift, 0, Math.Max(0, scroll.MaxOffset.Y)));
            });
            var form = Box("form", branches ? Box("line", box, T($"{results.Length} / {items.Length}", "tiny muted")) : box, list);
            form.Ref = pickerFrame;
            form.TabIndex = -1;
            form.OnKeyDown = Navigate;
            return form;
        }
        Show(heading, Picker);
    }

    bool QuickKey(KeyEvent e)
    {
        if (e.IsComposing)
            return false;
        if (DiffKey(e) || ReviewKey(e))
            return true;
        if (dialog != null || merge != null)
            return false;
        if (e.Modifiers == KeyModifiers.Control && e.Key.ToUpperInvariant() == "P")
            QuickOpen();
        else if (e.Modifiers == KeyModifiers.Alt && e.Key is "ArrowLeft" or "ArrowRight" && !home && page == "history")
            Travel(e.Key == "ArrowLeft" ? -1 : 1);
        else
            return false;
        e.PreventDefault();
        e.StopPropagation();
        return true;
    }
}
