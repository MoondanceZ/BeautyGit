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

    // Tab is normally consumed by the focus manager before routed keys arrive.
    void PreviewShortcuts(KeyEvent e)
    {
        if (updates.Popup)
        {
            if (e.Key == "Escape" && !e.IsComposing)
            {
                e.PreventDefault();
                e.StopPropagation();
                CloseUpdatePopup();
            }
            return;
        }
        if (e.IsComposing || busy != "" || MenuVisible || tabPress != null || panelDrag != null)
            return;
        if (dropdown != Dropdown.None)
        {
            DropdownKey(e);
            return;
        }
        if (dialog != null && visiblePatch?.Key(e) == true)
        {
            e.PreventDefault();
            e.StopPropagation();
            return;
        }
        if (WorkspaceSearchKey(e) || EditorKey(e) || CustomKey(e) || QuickKey(e))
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
        if (tabs.Count == 0)
            return;
        // Follow the visible rail, including pinned and dragged tabs. A second
        // keystroke can arrive before the preceding repository has loaded.
        var index = openingTab == null ? tabs.FindIndex(IsActiveTab) : tabs.FindIndex(path => Projects.Paths.Equals(path, openingTab));
        var next = index < 0 ? (backwards ? tabs.Count - 1 : 0) : (index + tabs.Count + (backwards ? -1 : 1)) % tabs.Count;
        SelectTab(tabs[next]);
    }

    void QuickOpen()
    {
        var paths = snapshots.Select(t => t.Source.Root).Concat(tabs).Concat(prefs.Recent).Distinct(Projects.Paths).ToArray();
        void OpenPath(string path)
        {
            Dismiss();
            SelectTab(path);
        }
        Div Row(string path, bool active, Action click)
        {
            var tech = summaries.GetValueOrDefault(path)?.Technology ?? Technology.Empty;
            var row = Hit(
                "line quickItem" + (active ? " quickActive" : ""),
                click,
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
        ShowPicker(Strings.QuickOpen, paths, OpenPath, Row, path => projects.DisplayName(path) + " " + path + " " + projects.For(path)?.Name);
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
            Show(heading, () => T(Strings.NoBranchesAvailable, "small muted"));
            return;
        }
        ShowPicker(
            heading,
            targets,
            select,
            (target, active, click) =>
                PickerRow(
                    target.Name,
                    target.Remote == null ? Graphic("branch") : L.Cloud,
                    active,
                    click,
                    target.Remote == null ? null : Strings.QuickNavigationRemoteBranch(target.Name)
                ),
            target => target.Name,
            Strings.SearchLocalAndRemoteBranches
        );
    }

    Div PickerRow(string name, SvgDocument icon, bool active, Action select, string? accessibleName = null)
    {
        // Reserve the checkmark width even on unselected rows.
        var label = FitLabel(name, 382, prefs.Fonts.UiSize - 1, 500);
        var caption = T(label, "small medium grow");
        var row = Hit(
            "line branchResult" + (active ? " branchActive" : ""),
            select,
            Icon(icon, 15, active ? "accent" : "muted"),
            label == name ? caption : Hint(name, caption),
            active ? Icon(L.Check, 15, "accent") : null
        );
        row.AriaLabel = accessibleName ?? name;
        return row;
    }

    void ShowPicker<TItem>(
        string heading,
        TItem[] items,
        Action<TItem> select,
        Func<TItem, bool, Action, Div> render,
        Func<TItem, string> searchText,
        string? placeholder = null,
        string? source = null,
        Func<Node>? footer = null
    )
    {
        var quick = placeholder == null;
        var text = "";
        var results = items;
        var cursor = 0;
        var scroll = new ScrollController { ScrollAnchoring = false };
        void Choose(TItem item)
        {
            if (quick)
                select(item);
            else
            {
                var index = Array.IndexOf(results, item);
                if (index < 0)
                    return;
                pickerFrame.Current?.Focus(new FocusOptions { PreventScroll = true, FocusVisible = false });
                Update(() => cursor = index);
            }
        }
        void Filter(string value) =>
            Update(() =>
            {
                text = value;
                // Enter may arrive before the next render. Resolve it against the new query.
                results = value.Length == 0 ? items : items.Where(item => Match(searchText(item), value)).ToArray();
                cursor = 0;
            });
        Node Picker()
        {
            var box = Search(placeholder ?? Strings.SearchRepositoriesProjectsOrPaths, text, Filter, "quick", quick ? "searchInput quickInput" : "searchInput branchQuery");
            void Navigate(KeyEvent e)
            {
                if (e.IsComposing || e.DefaultPrevented || e.Modifiers != KeyModifiers.None || results.Length == 0 || e.Key is not ("ArrowDown" or "ArrowUp" or "Enter"))
                    return;
                e.StopPropagation();
                e.PreventDefault();
                if (e.Key != "Enter")
                    Update(() => cursor = (cursor + results.Length + (e.Key == "ArrowDown" ? 1 : -1)) % results.Length);
                else if (e.IsRepeat)
                    return;
                else if (quick)
                    select(results[cursor]);
                else
                    Apply();
            }
            var list = Box(quick ? "column quickList scroll" : "column branchResults scroll" + (items.Length >= 7 ? " manyBranches" : ""));
            for (var i = 0; i < results.Length; i++)
            {
                var item = results[i];
                var row = render(item, cursor == i, () => Choose(item));
                row.Key = item;
                row.TabIndex = -1;
                list.Children.Add(row);
            }
            if (results.Length == 0)
                list.Children.Add(Box("empty", T(quick ? Strings.NoMatchingRepositories : Strings.QuickNavigationNoResults, "muted small")));
            list.ScrollController = scroll;
            if (quick)
                list.Style = $"height:{Math.Clamp(items.Length, 2, 5) * 52 + 4}px";
            else if (items.Length < 7)
                list.Style = $"height:{Math.Max(1, items.Length) * 39 - 3}px";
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
            var form = Box(
                source == null ? "form pickerForm" : "form pickerForm referenceForm",
                source == null ? null : Hint(source, T(FitLabel(source, 450, prefs.Fonts.UiSize, 600), "strong")),
                Box("line", box, quick ? null : T($"{results.Length} / {items.Length}", "tiny muted")),
                list,
                footer?.Invoke()
            );
            form.Ref = pickerFrame;
            form.TabIndex = -1;
            form.OnKeyDown = Navigate;
            return form;
        }
        if (quick)
            Show(heading, Picker);
        else
            Show(heading, Picker, Strings.OK, enabled: () => results.Length > 0, next: () => select(results[cursor]));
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
