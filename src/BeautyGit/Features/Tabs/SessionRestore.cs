namespace BeautyGit;

public sealed partial class MainPage
{
    bool restoringSession,
        restoringView;
    bool restoringTabs => restoringSession || restoringView;

    TabSession CurrentSession()
    {
        var positions = new Dictionary<string, TabPosition>(Projects.Paths);
        foreach (var path in tabs)
            if (tabViews.TryGetValue(path, out var view))
                positions[path] = view.Position;
        // Open() saves before its first layout. Keep the previous bookmark until
        // the view has actually been rendered, including during startup.
        if (!home && !restoringTabs && busy == "" && repo != null && data != null && tabs.Contains(repo.Root, Projects.Paths))
            positions[repo.Root] = CapturePosition();
        return new([.. tabs], home ? null : repo?.Root, home ? "home" : page) { Positions = positions, Pinned = tabs.Where(pinnedTabs.Contains).ToArray() };
    }

    void SaveNavigation(bool closing = false)
    {
        if (restoringTabs || failedSettings)
        {
            if (closing)
                DrainNavigation();
            return;
        }
        if (closing)
        {
            Save();
            return;
        }
        var saved = prefs.Session ?? TabSession.Empty;
        if (saved.Page != (home ? "home" : page) || !Projects.Paths.Equals(saved.Active, home ? null : repo?.Root) || !(saved.Paths ?? []).SequenceEqual(tabs, Projects.Paths))
            SaveSoon();
    }

    Task<(TabSession, RootProbe?)>? startingSession;

    void PrepareSession(TabSession previous)
    {
        var token = lifetime.Token;
        startingSession = Task.Run(
            () =>
            {
                var available = previous.Available();
                var path = Program.StartPath ?? available.Active;
                return (available, path == null ? null : ProbeRoot(path, token));
            },
            token
        );
    }

    async Task RestoreTabs()
    {
        var previous = prefs.Session ?? TabSession.Empty;
        TabSession available;
        try
        {
            (available, nextRoot) = await startingSession!;
        }
        catch
        {
            restoringSession = false;
            throw;
        }
        finally
        {
            startingSession = null;
        }
        lifetime.Token.ThrowIfCancellationRequested();
        // Leave the global startup gate as soon as the tab strip is known.
        RunTabRead(token => RestoreActiveTab(previous, available, token));
    }

    async Task RestoreActiveTab(TabSession previous, TabSession available, CancellationToken token)
    {
        try
        {
            tabs.AddRange(available.Paths);
            pinnedTabs.UnionWith(available.Pinned);
            // Restore bookmarks before reading Git. Only the active tab builds a view.
            if (available.Positions != null)
                foreach (var (path, position) in available.Positions)
                    tabViews[path] = new(position);
            // An explicit launch path wins, while the previous strip is retained.
            if (Program.StartPath is { } requested)
            {
                await Open(requested, token: token);
                return;
            }
            if (available.Active != null)
            {
                var index = tabs.FindIndex(x => Projects.Paths.Equals(x, available.Active));
                while (tabs.Count > 0)
                {
                    token.ThrowIfCancellationRequested();
                    var path = tabs[index];
                    try
                    {
                        var fallback = tabViews.GetValueOrDefault(path)?.Position.Page ?? "history";
                        await Open(path, Projects.Paths.Equals(path, previous.Active) ? available.Page : fallback, token);
                        return;
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested && home && ex is IOException or InvalidOperationException or UnauthorizedAccessException)
                    {
                        // A .git file may point at a worktree that is no longer registered.
                        tabs.RemoveAll(p => Projects.Paths.Equals(p, path));
                        pinnedTabs.Remove(path);
                        index = Math.Min(index, tabs.Count - 1);
                    }
                }
            }
            if (!available.Paths.SequenceEqual(previous.Paths ?? [], Projects.Paths) || available.Active != null)
                Save();
        }
        finally
        {
            restoringSession = false;
            if (IsMounted && !lifetime.IsCancellationRequested)
                Root!.RequestAfterLayout(ScanRecentRepositories);
        }
    }
}
