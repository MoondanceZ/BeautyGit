namespace BeautyGit;

public sealed partial class MainPage
{
    CancellationTokenSource? workspaceSession;
    bool statusUnavailable;
    bool checkWorkspace
    {
        get;
        set
        {
            if (value && !field && workspaceSession != null)
                ActiveSnapshot?.Watch.Wake();
            field = value;
        }
    }

    // One local-only reader for signalled inactive tabs. The foreground can
    // join a pending read without waiting for the rest of this queue.
    async Task WatchInactiveTabs(CancellationToken ct)
    {
        var checkedAt = new Dictionary<TabSnapshot, long>();
        try
        {
            while (true)
            {
                await Task.Delay(
                    HostWindow?.WindowState == WindowState.Minimized ? 3000
                        : Idle ? 1800
                        : HostWindow?.IsActive == true ? 450
                        : 1100,
                    ct
                );
                if (!IsMounted)
                    continue;
                BalanceTabCache();
                foreach (var old in checkedAt.Keys.Where(t => !snapshots.Contains(t)).ToArray())
                    checkedAt.Remove(old);
                if (HostWindow?.WindowState == WindowState.Minimized)
                    continue;
                foreach (var tab in snapshots.ToArray())
                {
                    if (busy != "" || tabRead != null || ct.IsCancellationRequested)
                        break;
                    var source = tab.Source;
                    if (IsActiveTab(source.Root) || Transferring(source.Root) || !snapshots.Contains(tab))
                        continue;
                    var version = tab.Watch.Version;
                    if (
                        version == tab.FileVersion && !tab.NetworkChanged
                        || Environment.TickCount64 - tab.Watch.LastSignal < 180
                        || checkedAt.TryGetValue(tab, out var last) && Environment.TickCount64 - last < 1800
                    )
                        continue;
                    checkedAt[tab] = Environment.TickCount64;
                    try
                    {
                        var result = await tab.Read(this, tab.Scope(), ct);
                        if (
                            ct.IsCancellationRequested
                            || IsActiveTab(source.Root)
                            || Transferring(source.Root)
                            || !snapshots.Contains(tab)
                            || tab.Watch.Version != version
                            || !tab.Current(result)
                        )
                            continue;
                        var prior = tab.State;
                        if (result.Fresh is { } fresh)
                        {
                            tabViews.TryGetValue(source.Root, out var view);
                            var reuse =
                                view?.Content is { Rows: { } rows, Graph: { } layout } ? HistoryGraph.Reuse(rows, layout.Rows, fresh.History)
                                : tab.FirstGraph is { } graph ? HistoryGraph.Reuse(prior.History, graph.Rows, fresh.History)
                                : null;
                            tab.AcceptSnapshot(fresh, version, result.Metadata);
                            if (view != null)
                                view.Content = null;
                            if (tabCacheBudget > 0)
                                tab.FirstGraph = BuildGraph(fresh.History, fresh.Head, reuse);
                            if (tabCacheBudget > 0)
                                _ = WarmSelection(tab);
                            BalanceTabCache(changed: true);
                        }
                        else
                        {
                            tab.AcceptChanges(result.Status!, version);
                            if (
                                tabCacheBudget > 0
                                && tabViews.GetValueOrDefault(source.Root)?.Target is { Page: "work", File: { } path }
                                && !tab.Watch.IsPreviewCurrent(path, tab.PreviewStamp)
                            )
                                _ = WarmSelection(tab);
                        }
                        if (prior != tab.State)
                        {
                            UpdateSummary(source, tab.State);
                            Invalidate();
                        }
                    }
                    catch (Exception ex)
                        when (ex
                                is IOException
                                    or InvalidOperationException
                                    or UnauthorizedAccessException
                                    or OperationCanceledException
                                    or TimeoutException
                                    or System.ComponentModel.Win32Exception
                        )
                    {
                        // A moved or temporarily offline repository is reported on open.
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    void StopWorkspaceWatch()
    {
        historyBuffer = null;
        StopWarmup();
        if (workspaceSession != null)
            _ = workspaceSession.CancelAsync();
        workspaceSession = null;
    }

    void StartWorkspaceWatch(TabSnapshot tab)
    {
        tab.VerifyingRefs = tab.Watch.MetadataVersion != tab.MetadataVersion;
        checkWorkspace = tab.VerifyingRefs || tab.NetworkChanged || tab.NeedsVerification || !tab.Watch.CoversRepository || Environment.TickCount64 - tab.StatusAt > 2000;
        statusUnavailable = false;
        workspaceSession = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        ResetFetchTimer();
        _ = MonitorWorkspace(tab.Source, tab.Watch, tab.NeedsVerification, workspaceSession);
    }

    // Only the signal counters are written from filesystem threads. All view state is
    // read and reconciled on the AwAUI context, with at most one live read per session.
    async Task MonitorWorkspace(Repository source, WorkspaceWatch watch, bool verify, CancellationTokenSource session)
    {
        var ct = session.Token;
        long seen = ActiveSnapshot!.FileVersion,
            lastRead = 0,
            nextPoll = Environment.TickCount64 + 8000;
        bool first = true,
            active = HostWindow?.IsActive == true,
            work = false;
        var delay = checkWorkspace ? 16 : 0;
        var failures = 0;
        bool Ready() =>
            !ct.IsCancellationRequested
            && IsMounted
            && repo == source
            && !home
            && !Transferring(source.Root)
            && busy == ""
            && tabRead == null
            && dialog == null
            && !MenuVisible
            && merge == null
            && branchLookup == null
            && previewRead == null;
        try
        {
            while (true)
            {
                if (HostWindow?.WindowState == WindowState.Minimized)
                    await Task.Delay(1200, ct);
                else if (delay > 0)
                    await Task.Delay(delay, ct);
                else if (
                    await watch.WaitForChange(
                        HostWindow?.IsActive != true ? 350
                            : Idle ? 300
                            : 200,
                        ct
                    )
                )
                    await Task.Delay(checkWorkspace ? 1 : 32, ct);
                delay = 0;
                if (!Ready() || HostWindow is not { } window)
                    continue;
                if (window.WindowState == WindowState.Minimized)
                {
                    active = false;
                    checkWorkspace = true;
                    continue;
                }
                var now = Environment.TickCount64;
                if (
                    prefs.Sync.AutoFetch
                    && now >= nextRemoteFetch
                    && remoteFetch == null
                    && data is { Remotes.Length: > 0, Rebase: null, Pending: null, Merging: false }
                    && !data.Changes.Any(c => c.Conflict)
                    && !readingHistory
                )
                {
                    ResetFetchTimer();
                    _ = FetchWhileIdle(source, ct);
                }
                var force = checkWorkspace || window.IsActive && !active || InWork && !work && (!first || picked == null);
                first = false;
                active = window.IsActive;
                work = InWork;
                var version = watch.Version;
                var tab = ActiveSnapshot;
                if (tab == null)
                    continue;
                var reload = tab.NetworkChanged || verify && tab.NeedsVerification || watch.MetadataVersion != tab.MetadataVersion;
                if (!force)
                {
                    // A stage, explicit refresh or another completed status
                    // read may already have consumed this exact watch signal.
                    if (!reload && version == tab.FileVersion && (!work || picked != null && watch.IsPreviewCurrent(picked.Path, tab.PreviewStamp)))
                        seen = version;
                    if (now < nextPoll && version == seen && (!reload || failures > 0))
                        continue;
                    // Coalesce editor saves and Git's atomic renames. Continuous writes
                    // must not starve refreshes, even during long builds.
                    var sinceRead = now - lastRead;
                    var quiet = (work ? 40 : 90) - (now - watch.LastSignal);
                    var wait = Math.Max((work ? 110 : 250) - sinceRead, Math.Min(quiet, 700 - sinceRead));
                    if (wait > 0)
                    {
                        delay = (int)wait;
                        continue;
                    }
                }
                checkWorkspace = false;
                lastRead = now;
                var prior = data!;
                var previous = picked;
                var side = stagedSide;
                bool StillCurrent() => Ready() && ReferenceEquals(prior, data) && work == InWork && ReferenceEquals(previous, picked) && side == stagedSide;

                try
                {
                    // An older cached tab is already visible. Replace the usual
                    // activation status read with one verification, off the UI thread.
                    var result = await tab.Read(this, tab.Scope(verify), ct);
                    var full = result.Fresh;
                    var status = result.Status;
                    var files = full?.Changes ?? status!.Changes;
                    var staged = full?.StagedVersion ?? status!.StagedVersion;
                    if (!StillCurrent() || tab != ActiveSnapshot || !tab.Current(result))
                    {
                        if (!ct.IsCancellationRequested)
                            checkWorkspace = true;
                        continue;
                    }
                    var networkChanged = tab.NetworkChanged;
                    if (full != null)
                    {
                        tab.AcceptSnapshot(full, result.Version, result.Metadata);
                        verify = false;
                    }
                    else
                        tab.AcceptChanges(status!, result.Version);
                    var changed = prior.StagedVersion != staged || !prior.Changes.SequenceEqual(files);
                    if (ExplorerVisible && (changed || full != null && prior.Head != full.Head))
                        ReloadExplorer();
                    var headChanged =
                        full != null
                        && (
                            full.Head != prior.Head || full.Branch != prior.Branch || full.Merging != prior.Merging || full.Rebase != prior.Rebase || full.Pending != prior.Pending
                        );
                    var (file, index) = DefaultPreview(files, previous, side);
                    var verifyFile = now >= nextPoll || statusUnavailable || force;
                    seen = result.Version;
                    nextPoll =
                        Environment.TickCount64
                        + (
                            !active || Idle ? 60000
                            : work ? 8000
                            : 30000
                        );
                    failures = 0;
                    var redraw = statusUnavailable || full != null || changed;
                    statusUnavailable = false;
                    if (networkChanged && full != null && (full.Rebase != null || full.Merging || full.Changes.Any(x => x.Conflict)))
                    {
                        page = "work";
                        focusDiff = false;
                        checkWorkspace = true;
                    }
                    if (headChanged && amend)
                        ClearAmend();
                    if (
                        headChanged
                        && !(
                            prior.Branch == full!.Branch
                            && prior.Rebase == null
                            && full.Rebase == null
                            && !prior.Merging
                            && !full.Merging
                            && prior.Pending == null
                            && full.Pending == null
                            && ViewedCommit is { } id
                            && full.History.Any(r => r.Id == id)
                        )
                    )
                    {
                        data = full!;
                        ResetHistory();
                        if (page == "history" && data.History.Length > 0)
                        {
                            selected = 0;
                            ReadSingle(data.History[0].Id);
                        }
                        if (!string.IsNullOrWhiteSpace(historyFilter))
                            SearchAll();
                    }
                    else if (full != null)
                    {
                        var rows = ReconcileHistory(full, out var refreshed);
                        // A push can remove the selected commit or rewrite a paged graph
                        // without moving HEAD. Rebuild from the new snapshot as F5 does.
                        if (networkChanged && !refreshed && full.Rebase == null && full.Pending == null && !full.Merging && !files.Any(c => c.Conflict))
                        {
                            RunTabRead(token => RestoreAfterRefresh(tab, full, token));
                            continue;
                        }
                        data = full with { History = rows };
                    }
                    else if (changed)
                        data = prior with { Changes = files, StagedVersion = staged };
                    if (full != null)
                        UpdateSummary(source, full);
                    if (changed || headChanged)
                    {
                        if (summaries.TryGetValue(source.Root, out var summary))
                            summaries[source.Root] = summary with { Changes = files.Length, Branch = data!.Branch, Conflict = files.Any(c => c.Conflict) };
                        ReconcileSelection(files);
                    }
                    if (previous != null && (file != previous || side != index))
                    {
                        picked = null;
                        patch = "";
                        stagedSide = false;
                        if (file == null)
                            focusDiff = false;
                        redraw = true;
                    }
                    // Show the file list immediately. A large diff should neither delay
                    // the badge nor replace a more recent click while it loads.
                    if (redraw)
                        Invalidate();
                    if (!work || file == null)
                        continue;
                    prior = data!;
                    previous = picked;
                    side = stagedSide;
                    if (!verifyFile && !headChanged && file == previous && side == index && watch.IsPreviewCurrent(file.Path, tab.PreviewStamp))
                    {
                        performance.Skipped++;
                        continue;
                    }
                    var stamp = watch.TrackPreview(file.Path);
                    var prepared = await PrepareWorkspaceDiff(source, file, index, ct, log: false);
                    if (!StillCurrent())
                    {
                        if (!ct.IsCancellationRequested)
                            checkWorkspace = true;
                        continue;
                    }
                    tab.PreviewStamp = stamp;
                    if (file != previous || side != index || prepared.Source != patch)
                    {
                        picked = file;
                        stagedSide = index;
                        patch = prepared.Source;
                        mainDiff.Prepared = prepared;
                        Invalidate();
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                    when (ex
                            is IOException
                                or UnauthorizedAccessException
                                or InvalidOperationException
                                or OperationCanceledException
                                or TimeoutException
                                or System.ComponentModel.Win32Exception
                    )
                {
                    if (!Ready())
                        continue;
                    // Keep the last good list while a checkout or an index lock is in flight.
                    seen = version;
                    nextPoll = Environment.TickCount64 + 2500;
                    if (++failures >= 2 && !statusUnavailable)
                        Update(() => statusUnavailable = true);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            if (workspaceSession == session)
                workspaceSession = null;
            session.Dispose();
        }
    }

    void ReconcileSelection(Change[] files)
    {
        if (workSelection.Count == 0)
            return;
        workSelection.IntersectWith(
            files
                .Where(c =>
                    selectionConflict ? c.Conflict
                    : selectionIndex ? c.Staged
                    : c.Unstaged
                )
                .Select(c => c.Path)
        );
        if (workSelection.Count == 0)
            ClearFileSelection();
        else if (workAnchor == null || !workSelection.Contains(workAnchor))
            workAnchor = workSelection.First();
    }
}
