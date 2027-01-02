namespace BeautyGit;

public sealed partial class MainPage
{
    enum CloseScope
    {
        Single,
        Others,
        Right,
    }

    readonly HashSet<string> pinnedTabs = new(Projects.Paths);
    string? tabMenuPath,
        openingTab;
    CancellationTokenSource? tabRead;
    static readonly SvgDocument CloseOtherTabsIcon = BranchIcon("M4 8V5a2 2 0 0 1 2-2h11M2 12a2 2 0 0 1 2-2h5v11H4a2 2 0 0 1-2-2zM13 9l8 8m0-8-8 8");
    static readonly SvgDocument CloseRightTabsIcon = BranchIcon("M9 4v16M14 9l6 6m0-6-6 6M5 5H4a2 2 0 0 0-2 2v10a2 2 0 0 0 2 2h1");

    bool IsActiveTab(string path) => !home && Projects.Paths.Equals(path, repo?.Root);

    // Only the most recent navigation may activate a repository. Cancelling a
    // foreground waiter does not cancel a shared read owned by the preload queue.
    void CancelTabNavigation(bool replacing = false)
    {
        if (tabRead is not { } request)
            return;
        tabRead = null;
        openingTab = null;
        restoringSession = false;
        // Do not save a half-restored view over its last complete bookmark when
        // the incoming read is itself interrupted by a newer tab selection.
        if (!replacing)
            restoringView = false;
        _ = request.CancelAsync();
        Invalidate();
    }

    void RunTabRead(Func<CancellationToken, Task> read) => _ = ReadTabAsync(read);

    async Task ReadTabAsync(Func<CancellationToken, Task> read)
    {
        CancelPreview();
        CancelTabNavigation(replacing: true);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        tabRead = request;
        using var trace = openingTrace = TraceTask();
        if (branchLookup != null)
            _ = branchLookup.CancelAsync();
        notice = "";
        error = null;
        try
        {
            await read(request.Token);
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested && tabRead == request)
                NotifyError(ex.Message, openingTab);
        }
        finally
        {
            if (tabRead == request)
            {
                openingTrace = null;
                tabRead = null;
                openingTab = null;
                restoringView = false;
                if (IsMounted)
                    Invalidate();
            }
        }
    }

    void SelectTab(string path)
    {
        if (busy != "" || Projects.Paths.Equals(openingTab, path))
            return;
        if (IsActiveTab(path))
        {
            CancelTabNavigation();
            if (InPreferences)
                Dismiss();
            return;
        }
        foregroundUntil = Environment.TickCount64 + 300;
        RunTabRead(token => Open(path, token: token));
    }

    void ToggleTabPin(string path)
    {
        var index = tabs.FindIndex(p => Projects.Paths.Equals(path, p));
        if (index < 0 || busy != "")
            return;
        // The shared boundary is the end of the pinned group or the
        // beginning of the regular group. No repository switch is needed.
        path = tabs[index];
        tabs.RemoveAt(index);
        var unpin = pinnedTabs.Remove(path);
        tabs.Insert(pinnedTabs.Count, path);
        if (!unpin)
            pinnedTabs.Add(path);
        revealTab = path;
        Save();
        Invalidate();
    }

    Node RepositoryTab(string path, int index)
    {
        var summary = summaries.GetValueOrDefault(path);
        var tech = summary?.Technology ?? Technology.Empty;
        var name = projects.DisplayName(path);
        var active = IsActiveTab(path);
        var pinned = pinnedTabs.Contains(path);
        var action = pinned ? Hit("clear tabPin", () => ToggleTabPin(path), Icon(L.Pin, 13)) : Hit("clear tabClose", () => CloseTab(path), Icon(L.X, 13));
        action.AriaLabel = (pinned ? Strings.RepositoryTabsUnpin : Strings.RepositoryTabsClose) + name;
        var state = active ? data : snapshots.Find(t => Projects.Paths.Equals(t.Source.Root, path))?.State;
        var conflict = state?.Changes.Any(c => c.Conflict) ?? summary?.Conflict == true;
        var paused = state?.Rebase != null || state?.Pending != null || state?.Merging == true;
        var changes = state?.Changes.Length ?? summary?.Changes ?? 0;
        var task = RunningTransfer(path);
        var icon =
            !active && Projects.Paths.Equals(openingTab, path) ? Icon(L.LoaderCircle, 16, "actionRing openingTab accent")
            : !active && task != null ? Icon(L.LoaderCircle, 16, "actionRing tabProgress accent")
            : Logo(tech.Icon, 16);
        if (summary?.IsLinkedWorktree == true)
            icon = Box("worktreeLogo", icon, Box("worktreeBadge", Icon(L.Share2, 10)));
        var tab = Hit(
            "tab repoTab" + (pinned ? " pinnedTab" : "") + (active ? " current" : "") + (Projects.Paths.Equals(tabMenuPath, path) ? " menuAnchor" : ""),
            () => SelectTab(path),
            icon,
            Hint(name + "\n" + path + (task == null ? "" : "\n" + task.Label + " · " + task.Status), T(name, "medium tabCaption")),
            conflict || paused || changes > 0
                ? Hint(
                    conflict ? Strings.UnresolvedConflicts
                        : paused ? Strings.OperationNeedsAttention
                        : Strings.ChangedFiles(changes),
                    Box("tabDirty" + (conflict || paused ? " tabConflict" : ""))
                )
                : null,
            action
        );
        tab.Key = path;
        tab.OnPointerEnter = e => _ = PointAtTab(path);
        tab.OnPointerLeave = e =>
        {
            if (pointedTab == path)
                pointedTab = null;
        };
        tab.AriaLabel = path;
        AttachActions(tab, items => TabActions(items, path));
        BindTabGestures(tab, path, index);
        return tab;
    }

    void TabActions(MenuItems menu, string path)
    {
        tabMenuPath = path;
        var index = tabs.FindIndex(p => Projects.Paths.Equals(p, path));
        menu.Add("openRepoFolder", L.FolderOpen, Strings.OpenInFileExplorer, () => OpenRepoFolder(path), "Ctrl+E");
        menu.Add("refreshTab", L.RefreshCw, Strings.Refresh, () => RefreshTab(path), "F5");
        menu.Add("copyRepoPath", L.Copy, Strings.CopyRepositoryPath, () => RunReadOnly(Strings.CopyRepositoryPath, () => CopyToClipboard(path)));
        menu.Divider();
        var pinned = pinnedTabs.Contains(path);
        menu.Add("pinTab", L.Pin, pinned ? Strings.UnpinTab : Strings.PinTab, () => ToggleTabPin(path));
        menu.Add("editTab", L.Pencil, Strings.Edit, () => RepoEditor(path, true));
        menu.Divider();
        menu.Add("closeTab", L.X, Strings.CloseTab, () => CloseTab(path), "Ctrl+W", enabled: !pinned);
        menu.Add("closeOthers", CloseOtherTabsIcon, Strings.CloseOtherTabs, () => CloseTab(path, CloseScope.Others), enabled: tabs.Count - pinnedTabs.Count > (pinned ? 0 : 1));
        menu.Add(
            "closeRight",
            CloseRightTabsIcon,
            Strings.CloseTabsToTheRight,
            () => CloseTab(path, CloseScope.Right),
            enabled: index >= 0 && Math.Max(index + 1, pinnedTabs.Count) < tabs.Count
        );
    }

    bool TabShortcut(KeyEvent e, string path)
    {
        if (e.IsComposing)
            return false;
        var ctrl = e.HasPrimaryModifier && (e.Modifiers & (KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.AltGraph)) == 0;
        Action? action = e.Key.ToUpperInvariant() switch
        {
            "E" when ctrl => () => OpenRepoFolder(path),
            "W" when ctrl => () => CloseTab(path),
            "F5" when e.Modifiers == KeyModifiers.None => () =>
            {
                if (IsActiveTab(path))
                    RefreshCurrent();
                else
                    RefreshTab(path);
            },
            _ => null,
        };
        if (action == null)
            return false;
        e.PreventDefault();
        e.StopPropagation();
        if (!e.IsRepeat)
        {
            if (MenuVisible)
                CloseBranchMenu();
            action();
        }
        return true;
    }

    void OpenRepoFolder(string path) => RunReadOnly(Strings.OpenRepositoryFolder, () =>
        {
            if (!Directory.Exists(path))
                throw new DirectoryNotFoundException(Strings.RepositoryFolderNotFound + path);
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            var start = new System.Diagnostics.ProcessStartInfo(explorer) { UseShellExecute = false };
            start.ArgumentList.Add(path);
            System.Diagnostics.Process.Start(start)?.Dispose();
            return Task.CompletedTask;
        });

    void RefreshTab(string path) =>
        RunTabRead(async token =>
        {
            openingTab = path;
            Invalidate();
            if (IsActiveTab(path))
            {
                await Refresh(token);
                return;
            }
            EvictSnapshot(path);
            // Explicit refresh also forces a fresh snapshot when this tab is opened.
            await Scan(path);
            token.ThrowIfCancellationRequested();
            if (summaries.GetValueOrDefault(path)?.Error is { } message)
                NotifyError(message, path);
        });

    void CloseTab(string path, CloseScope scope = CloseScope.Single)
    {
        var index = tabs.FindIndex(p => Projects.Paths.Equals(path, p));
        if (index < 0 || scope == CloseScope.Single && pinnedTabs.Contains(path))
            return;
        var remaining = scope switch
        {
            CloseScope.Others => tabs.Where((p, i) => pinnedTabs.Contains(p) || i == index).ToList(),
            CloseScope.Right => tabs.Take(Math.Max(index + 1, pinnedTabs.Count)).ToList(),
            _ => tabs.Where((_, i) => i != index).ToList(),
        };
        if (remaining.Count == tabs.Count)
            return;
        if (openingTab != null && tabs.Contains(openingTab, Projects.Paths) && !remaining.Contains(openingTab, Projects.Paths))
            CancelTabNavigation();

        var closing = tabs.Except(remaining, Projects.Paths).ToHashSet(Projects.Paths);
        var leave = !home && repo != null && closing.Contains(repo.Root);
        void KeepRemaining()
        {
            // Other tabs may have been pinned, reordered or closed during the read.
            tabs.RemoveAll(p => closing.Contains(p) && !pinnedTabs.Contains(p));
            foreach (var closed in closing)
                if (explorers.Remove(closed, out var explorer))
                    explorer.Release();
            TrimSnapshots();
            Save();
            Invalidate();
        }
        if (!leave)
        {
            KeepRemaining();
            return;
        }
        if (LeaveDocument(() => CloseTab(path, scope)) || ProtectPreferences(() => CloseTab(path, scope)))
            return;

        async Task SwitchAndClose(CancellationToken token)
        {
            // Load the replacement first, so a missing repository leaves the tabs usable.
            if (remaining.Count == 0)
            {
                merge = null;
                Home();
            }
            else
                await Open(scope == CloseScope.Single ? remaining[Math.Min(index, remaining.Count - 1)] : path, token: token);
            token.ThrowIfCancellationRequested();
            KeepRemaining();
        }
        if (merge != null)
            Show(
                Strings.ExitMergeEditor,
                () => T(Strings.ClosingThisTabDiscardsUnappliedConflictEdits, "wrap"),
                Strings.ExitAndClose,
                () => SwitchAndClose(default),
                destructive: true
            );
        else if (remaining.Count == 0)
        {
            Home();
            KeepRemaining();
        }
        else
            RunTabRead(SwitchAndClose);
    }
}
