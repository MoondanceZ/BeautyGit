namespace BeautyGit;

public sealed partial class MainPage
{
    sealed record PendingTab(string Path, CancellationTokenSource Stop, Task Ready);

    readonly List<PendingTab> pendingTabs = [];

    PendingTab? PendingFor(string path) => pendingTabs.Find(t => Projects.Paths.Equals(t.Path, path));

    long foregroundUntil;
    string? pointedTab;

    // Verify only the next root while Git reads the current one. No watcher,
    // working files or mutable repository data are kept by this lookahead.
    sealed record RootProbe(string Path, string Git, long Started, Task<Repository?> Ready);

    RootProbe? nextRoot,
        pointedRoot;

    static RootProbe ProbeRoot(string path, CancellationToken token)
    {
        async Task<Repository?> Probe()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                return await Repository.Open(path, timeout.Token);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return null;
            }
        }
        return new(path, GitInstallation.Executable, Environment.TickCount64, Task.Run(Probe));
    }

    Task<Repository?>? TakeProbe(string path)
    {
        var probe = pointedRoot;
        if (probe != null && Projects.Paths.Equals(path, probe.Path))
            pointedRoot = null;
        else
        {
            probe = nextRoot;
            if (probe == null || !Projects.Paths.Equals(path, probe.Path))
                return null;
            nextRoot = null;
        }
        return probe.Git == GitInstallation.Executable && Environment.TickCount64 - probe.Started < 2000 ? probe.Ready : null;
    }

    async Task PointAtTab(string path)
    {
        pointedTab = path;
        if (IsActiveTab(path) || snapshots.Exists(t => Projects.Paths.Equals(t.Source.Root, path)))
            return;
        try
        {
            await Task.Delay(45, lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        // Do not open a repository on hover. Only resolve its root; the
        // click or the next available preload slot can share this probe.
        if (
            !IsMounted
            || pointedTab != path
            || busy != ""
            || tabRead != null
            || tabPress != null
            || !tabs.Contains(path, Projects.Paths)
            || PendingFor(path) != null
            || nextRoot?.Path == path
            || snapshots.Exists(t => Projects.Paths.Equals(t.Source.Root, path))
            || pointedRoot is { } previous && (!previous.Ready.IsCompleted || previous.Path == path && Environment.TickCount64 - previous.Started < 2000)
        )
            return;
        pointedRoot = ProbeRoot(path, lifetime.Token);
    }

    void ScanRecentRepositories()
    {
        if (!IsMounted || lifetime.IsCancellationRequested)
            return;
        // The active tab has its snapshot already. Reuse each inactive tab's
        // status for the project rail instead of also running RepoSummary.Read.
        var open = new HashSet<string>(tabs, Projects.Paths);
        _ = PreloadTabs();
        foreach (var path in prefs.Recent.ToArray())
            if (!open.Contains(path))
                _ = Scan(path);
    }

    void CancelTabRead(string path)
    {
        if (PendingFor(path) is { } pending)
            _ = pending.Stop.CancelAsync();
    }

    bool queueRunning,
        queueAgain;

    async Task PreloadTabs()
    {
        queueAgain = true;
        if (queueRunning)
            return;
        queueRunning = true;
        try
        {
            do
            {
                queueAgain = false;
                await PreloadPass();
            } while (queueAgain && !lifetime.IsCancellationRequested);
        }
        finally
        {
            queueRunning = false;
        }
    }

    async Task PreloadPass()
    {
        // A snapshot fans out to several Git processes. Bound parallelism,
        // pause dispatch on a foreground read and shrink under memory pressure.
        var token = lifetime.Token;
        var tried = new HashSet<string>(Projects.Paths);
        var parallelAfter = Environment.TickCount64 + 350;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                while (busy != "" || tabRead != null || Environment.TickCount64 < foregroundUntil || HostWindow?.WindowState == WindowState.Minimized)
                    await Task.Delay(HostWindow?.WindowState == WindowState.Minimized ? 1000 : 60, token);
                var slots = Environment.ProcessorCount >= 8 && tabCacheBudget >= 64L << 20 && Environment.TickCount64 >= parallelAfter ? 2 : 1;
                var loaded = snapshots.Select(t => t.Source.Root).ToHashSet(Projects.Paths);
                var active = tabs.FindIndex(IsActiveTab);
                var candidates = tabs.Select((path, i) => (path, i))
                    .Where(x => !tried.Contains(x.path) && !loaded.Contains(x.path) && !removingWorktrees.Contains(x.path))
                    .OrderByDescending(x => x.path == pointedTab)
                    .ThenByDescending(x => prefs.LastOpened.GetValueOrDefault(x.path))
                    .ThenByDescending(x => pinnedTabs.Contains(x.path))
                    .ThenBy(x => Math.Abs(x.i - active))
                    .Select(x => x.path)
                    .Take(slots + 1)
                    .ToArray();
                var i = 0;
                while (i < candidates.Length && pendingTabs.Count < slots)
                {
                    var path = candidates[i++];
                    tried.Add(path);
                    var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
                    stop.CancelAfter(TimeSpan.FromSeconds(12));
                    pendingTabs.Add(new(path, stop, PreloadTab(path, stop.Token)));
                }
                if (pendingTabs.Count == 0)
                    break;
                if (i < candidates.Length && nextRoot?.Path != candidates[i] && pointedRoot?.Path != candidates[i])
                    nextRoot = ProbeRoot(candidates[i], token);
                var done = await Task.WhenAny(pendingTabs.Select(t => t.Ready));
                var item = pendingTabs.First(t => t.Ready == done);
                pendingTabs.Remove(item);
                item.Stop.Dispose();
                await done;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            foreach (var item in pendingTabs)
            {
                await item.Stop.CancelAsync();
                item.Stop.Dispose();
            }
            pendingTabs.Clear();
            nextRoot = null;
        }
    }

    async Task PreloadTab(string path, CancellationToken token)
    {
        var git = GitInstallation.Executable;
        TabSnapshot loaded;
        try
        {
            loaded = await ReadSnapshot(path, true, true, token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A moved repository, an index lock or a partial clone must not
            // block the other tabs. An explicit open will retry and report errors.
            if (!token.IsCancellationRequested && tabs.Contains(path, Projects.Paths))
                _ = Scan(path);
            return;
        }
        if (
            token.IsCancellationRequested
            || !IsMounted
            || git != GitInstallation.Executable
            || !tabs.Contains(path, Projects.Paths)
            || snapshots.Any(t => Projects.Paths.Equals(t.Source.Root, path))
        )
        {
            loaded.Watch.Dispose();
            return;
        }
        snapshots.Add(loaded);
        BalanceTabCache(changed: true);
        UpdateSummary(loaded.Source, loaded.State);
        // Detail reads never hold the foreground waiter for a preloaded tab.
        if (tabCacheBudget > 0)
            _ = WarmSelection(loaded);
    }

    readonly SemaphoreSlim warmSlots = new(1);

    sealed record PreloadTarget(string Page, string? Commit, string? Delta, string? File, bool Staged, bool Parallel);

    async Task WarmSelection(TabSnapshot tab)
    {
        var ct = lifetime.Token;
        try
        {
            await warmSlots.WaitAsync(ct);
            try
            {
                var state = tab.State;
                bool Current() =>
                    IsMounted
                    && tabCacheBudget > 0
                    && snapshots.Contains(tab)
                    && !IsActiveTab(tab.Source.Root)
                    && HostWindow?.WindowState != WindowState.Minimized
                    && tab.State == state
                    && !tab.NetworkChanged
                    && tab.Watch.MetadataVersion == tab.MetadataVersion;
                if (!Current())
                    return;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(4));
                var target = tabViews.GetValueOrDefault(tab.Source.Root)?.Target;
                var reader = tab.Source.LocalReader(prefs.IgnoreCrAtEol);
                var options = new DiffOptions(target?.Parallel ?? false, prefs.Fonts);
                var token = timeout.Token;
                if (target?.Page == "work")
                {
                    var prior = state.Changes.FirstOrDefault(c => c.Path == target.File);
                    var (file, index) = DefaultPreview(state.Changes, prior, target.Staged);
                    if (file == null || file.Conflict || tab.FileVersion != tab.Watch.Version)
                        return;
                    var stamp = tab.Watch.TrackPreview(file.Path);
                    var ready = await Task.Run(
                        async () =>
                        {
                            var text = await reader.Diff(file, index, token);
                            return text.Length <= 524288 ? options.Parse(file.Path, text, token) : null;
                        },
                        token
                    );
                    if (ready != null && Current() && tab.Watch.IsPreviewCurrent(file.Path, stamp))
                        tab.WarmPatch = new(null, file.Path, index, reader.IgnoreCrAtEol, stamp, ready);
                }
                else if (target?.Page != "stash" && state.History.Length > 0)
                {
                    var id = target?.Commit ?? InitialHistoryId(state)!;
                    var detail = tab.Details.Get(id);
                    if (detail == null)
                    {
                        var batch = await Task.Run(() => reader.NeighborDetails([id], token), token);
                        if (!Current() || !batch.TryGetValue(id, out detail))
                            return;
                        tab.Details.Add(id, detail);
                    }
                    // Only paths resolved from the corresponding Git result
                    // are used. A stale bookmark cannot supply a pathspec.
                    if (target?.Delta is { } path && detail.Files.FirstOrDefault(f => f.Path == path) is { Binary: false } file)
                    {
                        var ready = await Task.Run(
                            async () =>
                            {
                                var text = await reader.Patch(id, file, token);
                                return text.Length <= 524288 ? options.Parse(path, text, token) : null;
                            },
                            token
                        );
                        if (ready != null && Current())
                            tab.WarmPatch = new(id, path, false, reader.IgnoreCrAtEol, 0, ready);
                    }
                }
                BalanceTabCache(changed: true);
            }
            finally
            {
                warmSlots.Release();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { /* A click retries speculative reads. */
        }
    }
}
