namespace BeautyGit;

public sealed partial class MainPage
{
    // Every open tab keeps a bookmark, even after its larger snapshot is evicted.
    // These objects contain view state, never a live control tree or event targets.
    readonly Dictionary<string, TabView> tabViews = new(Projects.Paths);
    readonly Dictionary<string, (object? Key, ScrollController Scroll)> panelScrolls = [];

    Div TrackPanel(string name, Div panel)
    {
        if (!panelScrolls.TryGetValue(name, out var current) || !Equals(current.Key, panel.Key))
            panelScrolls[name] = current = (panel.Key, new ScrollController { ScrollAnchoring = false });
        panel.ScrollController = current.Scroll;
        return panel;
    }

    sealed class TabView(TabPosition position, TabContent? content = null)
    {
        public readonly TabPosition Position = position;
        public PreloadTarget Target =>
            new(Position.Page, Position.Selected, Position.Detail.Tab == 1 ? Position.Detail.Path : null, Position.Work.File, Position.Work.Staged, Position.Work.Parallel);
        public (string Query, bool Tree, string[] Folded) WorkFilter = ("", false, []);
        public TabContent? Content = content;
    }

    TabPosition CapturePosition()
    {
        var full = mainDiff.Full;
        var rows = data!.History;
        var top = HistoryPosition();
        return new()
        {
            Page = page,
            Selected = ViewedCommit,
            Selection = [.. selectedCommits],
            Pair = new(historyAnchor, reversed, revisionBrowser?.File?.Path, revisionBrowser?.Limit ?? 120),
            History = new(historyFilter, locatedBranch, locatedRemote),
            Range = new(historyOffset, rows.Length, hasOlder),
            Top = new(top.Y, top.Id),
            Refs = new(showBranches, showRemotes, showTags, refQuery, tagLimit, showWorktrees, showModules, moduleTree),
            BranchFolders = [.. BranchFolders()],
            Folders = [.. searchFolders],
            Closed = [.. closedGroups],
            Files = [.. workSelection],
            Detail = new(detailTab, detailPath, expanded, changeLimit),
            Tree = new(treeDir, treeQuery, treeLimit),
            Work = new(picked?.Path, stagedSide, focusDiff, workRail, sideBySide),
            FileSelection = new(selectionIndex, selectionConflict, workAnchor),
            Stash = new(selectedStash?.Id, stashFilter, stashLimit, stashIndex, stashBrowser?.File?.Path, stashBrowser?.Limit ?? 120),
            Scrolls = panelScrolls.ToDictionary(x => x.Key, x => x.Value.Scroll.OffsetY),
            Diff = new(
                mainDiff.Version,
                mainDiff.ActiveScroll.OffsetY,
                mainDiff.Limit,
                mainDiff.Current,
                [.. mainDiff.Collapsed],
                full != null,
                full?.DiffOffset ?? 0,
                full?.Limit ?? 400
            ),
        };
    }

    // Bound the heavy part independently of the number of open tabs. Unusually
    // large previews can be rebuilt from the saved commit and file path.
    sealed class TabContent(MainPage p, TabSnapshot tab)
    {
        public readonly long Version = tab.FileVersion;
        public readonly Change? Picked = p.picked;
        public readonly bool IgnoreCr = p.repo!.IgnoreCrAtEol;
        public readonly Revision[]? Rows = p.data!.History.Length <= 5000 ? p.data.History : null;
        public readonly GraphLayout? Graph = p.data!.History == p.rendered && p.rendered.Length <= 5000 ? new(p.graph, p.branchHues, p.pitch, p.primaryLine) : null;
        public readonly CommitDetail? Detail = p.details is { Files.Length: <= 5000, Body.Length: <= 262144 } ? p.details : null;
        public readonly string[]? Paths = p.treePaths is { Length: <= 20000 } ? p.treePaths : null;
        public readonly string? Preview = p.preview.Length <= 1048576 ? p.preview : null;
        public readonly string? Patch = p.patch.Length <= 1048576 ? p.patch : null;
        public readonly DiffState? Diff = p.mainDiff.Source is { Length: <= 524288 } ? p.mainDiff : null;
        public readonly PreviewBrowser? Pair = Completed(p.revisionBrowser);
        public readonly PreviewBrowser? Stash = Completed(p.stashBrowser);
        long? estimatedBytes;

        public long EstimatedBytes(TabSnapshot snapshot) => estimatedBytes ??= EstimateTabContent(this, snapshot);

        static PreviewBrowser? Completed(PreviewBrowser? browser) =>
            browser is { Ready: true, Files.Detail.Files.Length: <= 5000 } && browser.Patch?.Length is not > 1048576 ? browser : null;
    }

    (double Y, string? Id) HistoryPosition()
    {
        var rows = HistoryRows;
        var visible = VisibleHistory(rows);
        var y = restoreHistoryY ?? historyScroll.OffsetY;
        var top = (int)(y / RowHeight);
        return (y, top >= 0 && top < visible.Count ? rows[visible[top]].Id : null);
    }

    void RememberTab()
    {
        if (restoringView || home || repo == null || data == null || !tabs.Contains(repo.Root, Projects.Paths))
            return;
        tabViews[repo.Root] = new(CapturePosition(), ActiveSnapshot is { } tab ? new TabContent(this, tab) : null) { WorkFilter = (fileQuery, fileTree, [.. foldedPaths]) };
    }

    async Task RestoreTab(TabSnapshot tab, string? startupPage, CancellationToken token)
    {
        tabViews.TryGetValue(tab.Source.Root, out var saved);
        var view = saved?.Position;
        var state = tab.State;
        var interrupted = state.Rebase != null || state.Pending != null || state.Changes.Any(c => c.Conflict);
        page = interrupted ? "work" : startupPage ?? view?.Page ?? "history";
        var cache = saved?.Content;
        if (saved != null)
            saved.Content = null;
        if (cache?.IgnoreCr != prefs.IgnoreCrAtEol)
            cache = null;
        var sameFiles =
            cache != null
            && tab.Watch.Version == tab.FileVersion
            && (cache.Version == tab.FileVersion || saved?.Target.File is { } tracked && tab.Watch.IsPreviewCurrent(tracked, tab.PreviewStamp));
        mainDiff = cache?.Diff is { } diff && (page != "work" || sameFiles) ? diff : new();
        panelScrolls.Clear();
        ResetHistory();
        ResetStorage(open: false);
        picked = null;
        patch = "";
        stagedSide = false;
        focusDiff = false;
        expanded = view?.Detail.Expanded ?? false;
        historyFilter = view?.History.Filter ?? "";
        showBranches = view?.Refs.Local ?? true;
        showRemotes = view?.Refs.Remote ?? true;
        showTags = view?.Refs.Tags ?? false;
        showWorktrees = view?.Refs.Worktrees ?? false;
        showModules = view?.Refs.Submodules ?? false;
        moduleTree = view?.Refs.ModuleTree ?? false;
        FilterRefs(view?.Refs.Query ?? "");
        closedGroups.Clear();
        workList = null;
        fileQuery = saved?.WorkFilter.Query ?? "";
        fileTree = saved?.WorkFilter.Tree ?? false;
        foldedPaths.Clear();
        if (saved != null)
            foldedPaths.UnionWith(saved.WorkFilter.Folded);
        if (view != null)
        {
            var branches = BranchFolders();
            branches.Clear();
            branches.UnionWith(view.BranchFolders);
            tagLimit = view.Refs.Limit;
            searchFolders.UnionWith(view.Folders);
            workRail = view.Work.Rail;
            sideBySide = view.Work.Parallel;
            stashFilter = view.Stash.Search;
            stashLimit = view.Stash.Limit;
            if (!interrupted)
            {
                workSelection = [.. view.Files];
                (selectionIndex, selectionConflict, workAnchor) = view.FileSelection;
                ReconcileSelection(state.Changes);
                if (view.Work.File is { } prior)
                {
                    var file = state.Changes.FirstOrDefault(f => f.Path == prior && !f.Conflict);
                    if (file != null)
                    {
                        stagedSide = file.Staged && (!file.Unstaged || view.Work.Staged);
                        if (sameFiles && file == cache?.Picked && stagedSide == view.Work.Staged && cache?.Patch != null)
                        {
                            picked = file;
                            patch = cache.Patch;
                        }
                        else if (page == "work")
                        {
                            await PreviewChange(file, stagedSide, token);
                            token.ThrowIfCancellationRequested();
                        }
                        focusDiff = page == "work" && view.Work.Focus && picked != null;
                    }
                }
                closedGroups.UnionWith(view.Closed);
                await RestoreHistory(view, cache, token);
                token.ThrowIfCancellationRequested();
            }
        }
        if (page == "stash")
        {
            var entry = state.Stashes.FirstOrDefault(s => s.Id == view?.Stash.Id && MatchStash(s));
            if (entry == null)
                OpenStashPage();
            else if (cache?.Stash != null)
            {
                selectedStash = entry;
                stashIndex = view!.Stash.Index;
                stashBrowser = cache.Stash;
            }
            else
                SelectStash(entry, view!.Stash.Index, view.Stash.File);
            if (entry != null && stashBrowser != null)
                stashBrowser.Limit = Math.Clamp(view!.Stash.FileLimit, 120, 20000);
        }
        if (page == "work" && state.Rebase != null && merge == null)
        {
            await PreviewChange(token: token);
            token.ThrowIfCancellationRequested();
        }
        if (page == "history" && selected < 0 && view == null && state.History.Length > 0)
        {
            selected = 0;
            ReadSingle(state.History[0].Id);
        }
        if (view != null && !interrupted)
            RestorePanelScrolls(view, tab);
        if (!interrupted && !string.IsNullOrWhiteSpace(historyFilter))
            SearchAll(view?.Selected == ViewedCommit ? null : view?.Selected);
    }

    static void JumpToOffset(ScrollController scroll, double y)
    {
        if (scroll.Element != null && y > 0)
            scroll.JumpTo(0, Math.Min(y, scroll.MaxOffset.Y));
    }

    void RestorePanelScrolls(TabPosition view, TabSnapshot tab)
    {
        var diff = mainDiff;
        var pair = revisionBrowser;
        var stash = stashBrowser;
        var request = singleRequest;
        if (
            page == view.Page
            && diff.Version == null
            && view.Diff.File != null
            && (page == "work" && picked != null || page == "stash" && stash != null || page == "history" && (pair != null || detailTab == 1))
        )
            diff.Resume = view.Diff;
        // Stash, comparison and single-commit details can finish after the first
        // frame. Wait for their actual controls, never jump a later selection.
        void AfterLayout(UIRoot root)
        {
            var current = IsMounted && !home && ActiveSnapshot == tab && mainDiff == diff && page == view.Page;
            var browser =
                page == "stash" ? stash
                : page == "history" ? pair
                : null;
            if (
                current
                && (
                    (browser is { Ready: false, Failure: null } && (browser == stashBrowser || browser == revisionBrowser))
                    || page == "history" && request != null && singleRequest == request
                )
            )
                return;
            root.LayoutCompleted -= AfterLayout;
            if (!current)
                return;
            foreach (var (name, y) in view.Scrolls)
                if (panelScrolls.TryGetValue(name, out var panel))
                    JumpToOffset(panel.Scroll, y);
            var pos = view.Diff;
            if (diff.Version is not { } version || version != pos.File)
                return;
            if (pos.Full && diff.Full == null)
                _ = RestoreFullFile(tab, diff, version, pos);
            else if ((diff.Full != null) == pos.Full)
                JumpToOffset(diff.ActiveScroll, pos.Y);
        }
        Root!.LayoutCompleted += AfterLayout;
    }

    async Task RestoreFullFile(TabSnapshot tab, DiffState diff, FileVersion version, TabPosition.Preview pos)
    {
        // Read only the version resolved by the current repository, never a
        // path supplied directly by the settings file.
        var parsed = diff.Patch;
        try
        {
            var result = await tab.Source.ReadFile(version, lifetime.Token);
            if (!IsMounted || home || tab != ActiveSnapshot || diff != mainDiff || parsed != diff.Patch || diff.Full != null || diff.Scroll.Element == null)
                return;
            diff.Full = new(result, pos.DiffY) { Limit = Math.Clamp(pos.FullLimit, 400, 20000), ResumeY = pos.Y };
            Invalidate();
        }
        catch (Exception ex)
            when (ex
                    is OperationCanceledException
                        or IOException
                        or UnauthorizedAccessException
                        or InvalidOperationException
                        or TimeoutException
                        or System.ComponentModel.Win32Exception
            )
        {
            // The file may have been replaced after status was read. Keep its diff.
        }
    }

    async Task RestoreHistory(TabPosition view, TabContent? cache, CancellationToken token)
    {
        var rows = data!.History;
        if (cache?.Rows is { } cached)
        {
            rows = cached;
            historyOffset = view.Range.Offset;
            hasOlder = view.Range.More;
            if (cache.Graph is { } layout)
            {
                rendered = rows;
                (graph, branchHues, pitch, primaryLine) = (layout.Rows, layout.Hues, layout.Pitch, layout.Primary);
            }
        }
        else if (rows.Length == Repository.HistoryPageSize)
        {
            // A ref changed or the heavy cache was evicted. Recover the old range
            // from Git, then resolve both the selection and the top row by hash.
            var source = repo!;
            bool Missing(string? id) => id != null && !rows.Any(r => r.Id == id);
            // Reopening the same position must not grow the history window on each restart.
            var needRange = view.Range.Count > rows.Length && (!string.IsNullOrWhiteSpace(view.History.Filter) || view.Top.Y >= RowHeight * 35);
            if (needRange || Missing(view.Selected) || Missing(view.Top.Id) || view.Selection.Length > 1 && view.Selection.Any(Missing))
            {
                var start = view.Range.Offset;
                var count = Math.Clamp(view.Range.Count, 2 * Repository.HistoryPageSize, 5000);
                var part = await Task.Run(() => source.History(start, count: count, ct: token), token);
                token.ThrowIfCancellationRequested();
                if (part.Length > 0)
                {
                    rows = part;
                    historyOffset = start;
                    hasOlder = part.Length == count;
                }
                // A large fetch can move the commit outside even the extended range.
                if (view.Selected is { } id && Missing(id))
                {
                    try
                    {
                        var offset = historyOffset;
                        var target = await Task.Run(() => source.LocateCommit(id, rows, offset, token), token);
                        token.ThrowIfCancellationRequested();
                        rows = target.Items;
                        historyOffset = target.Offset;
                        hasOlder = rows.Length == Repository.HistoryPageSize;
                    }
                    catch (InvalidOperationException) when (!token.IsCancellationRequested)
                    {
                        // A deleted branch or a rebase may have removed the old commit.
                    }
                }
            }
        }
        if (rows != data.History)
            data = data with { History = rows };
        var visible = VisibleHistory(rows);
        var top = visible.FindIndex(i => rows[i].Id == view.Top.Id);
        centerCommit = null;
        selected = Array.FindIndex(rows, r => r.Id == view.Selected);
        if (view.History.Branch is { } branch && selected >= 0 && rows[selected].Labels.Any(l => l.Reference == Repository.BranchReference(branch, view.History.Remote)))
        {
            locatedBranch = branch;
            locatedRemote = view.History.Remote;
        }
        restoreHistoryY = top >= 0 ? top * RowHeight + view.Top.Y % RowHeight : 0;
        if (view.Selection.Length > 1)
        {
            selectedCommits = [.. view.Selection];
            selectedCommits.IntersectWith(visible.Select(i => rows[i].Id));
            if (selectedCommits.Count > 0 && (selected < 0 || !selectedCommits.Contains(rows[selected].Id)))
                selected = visible.First(i => selectedCommits.Contains(rows[i].Id));
            if (selectedCommits.Count > 1)
            {
                historyAnchor = view.Pair.Anchor;
                reversed = view.Pair.Reversed;
                if (selectedCommits.Count == 2)
                {
                    revisionBrowser = cache?.Pair;
                    if (revisionBrowser == null)
                        LoadRevisionPair(view.Pair.File);
                    revisionBrowser!.Limit = Math.Clamp(view.Pair.Limit, 120, 20000);
                }
                return;
            }
            selectedCommits.Clear();
        }
        if (selected < 0)
        {
            if (visible.Count == 0 || page != "history" && view.Selected == null)
                return;
            selected = visible[Math.Max(0, top)];
        }
        var row = rows[selected];
        if (top < 0 && visible.BinarySearch(selected) >= 0)
            centerCommit = row.Id;
        if (row.Id == view.Selected)
        {
            changeLimit = Math.Clamp(view.Detail.Limit, changeLimit, 20000);
            (treeDir, treeQuery, treeLimit) = view.Tree;
            if (view.Detail.Tab == 0)
                detailPath = view.Detail.Path;
        }
        if (row.Id != view.Selected || cache?.Detail == null && view.Detail.Tab == 0)
        {
            ReadSingle(row.Id);
            return;
        }
        var restored = cache?.Detail ?? await ReadDetail(repo!, row.Id, token);
        token.ThrowIfCancellationRequested();
        details = restored;
        if (view.Detail.Tab == 1 && view.Detail.Path is { } path && details.Files.FirstOrDefault(f => f.Path == path) is { } file)
        {
            detailVersion = FileVersion.At(row, file);
            var prepared = ActiveSnapshot?.TakePatch(row.Id, file.Path, false);
            var text = cache?.Preview ?? prepared?.Source ?? (file.Binary ? "二进制文件" : await repo!.Patch(row.Id, file, token));
            token.ThrowIfCancellationRequested();
            if (mainDiff.Source != text)
            {
                var options = DiffSettings;
                prepared ??= await Task.Run(() => options.Parse(file.Path, text, token), token);
                token.ThrowIfCancellationRequested();
                mainDiff.Prepared = prepared;
            }
            preview = text;
            if (preview.Length == 0 && !prefs.IgnoreCrAtEol)
                preview = "仅文件属性发生变化";
            detailPath = path;
            detailTab = 1;
        }
        else if (view.Detail.Tab == 1)
        {
            detailPath = view.Detail.Path;
            detailTab = 1;
        }
        else if (view.Detail.Tab == 2)
        {
            var paths = cache?.Paths ?? await repo!.Files(row.Id);
            token.ThrowIfCancellationRequested();
            treePaths = paths;
            if (treeDir.Length > 0 && !treePaths.Any(p => p.StartsWith(treeDir, StringComparison.Ordinal)))
                treeDir = "";
            detailPath = view.Detail.Path is { } name && treePaths.Contains(name) ? name : null;
            var text = cache?.Preview ?? (detailPath != null ? await repo!.PreviewFile(row.Id, detailPath) : "");
            token.ThrowIfCancellationRequested();
            preview = text;
            detailTab = 2;
        }
        _ = WarmNeighbors(row.Id);
    }
}
