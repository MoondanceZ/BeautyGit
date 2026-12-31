namespace BeautyGit;

public sealed partial class MainPage
{
    long nextRemoteFetch;
    CancellationTokenSource? remoteFetch;

    void ResetFetchTimer() => nextRemoteFetch = Environment.TickCount64 + prefs.Sync.FetchMinutes * 60_000L;

    // Fetch and idle verification can finish after a click. Follow the selected
    // commit by ID and leave paged, filtered or multi-selected history intact.
    Revision[] ReconcileHistory(Snapshot fresh, out bool refreshed)
    {
        var history = data!.History;
        var index = selected < 0 ? -1 : Array.FindIndex(fresh.History, r => r.Id == ViewedCommit);
        refreshed =
            historyOffset == 0
            && history.Length <= Repository.HistoryPageSize
            && !readingHistory
            && historyFilter.Length == 0
            && selectedCommits.Count == 0
            && (selected < 0 || index >= 0);
        if (!refreshed)
            return history;
        if (history.Length > 0 && historyScroll.OffsetY >= RowHeight)
        {
            var top = Math.Min(history.Length - 1, (int)(historyScroll.OffsetY / RowHeight));
            var to = Array.FindIndex(fresh.History, r => r.Id == history[top].Id);
            if (to >= 0 && to != top)
                restoreHistoryY = to * RowHeight + historyScroll.OffsetY % RowHeight;
        }
        selected = index;
        hasOlder = fresh.History.Length == Repository.HistoryPageSize;
        failedPage = null;
        return fresh.History;
    }

    async Task FetchWhileIdle(Repository source, CancellationToken session)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(session);
        remoteFetch = request;
        using var trace = fetchTrace = TraceTask();
        Invalidate();
        var ct = request.Token;
        bool Ready() =>
            !ct.IsCancellationRequested
            && IsMounted
            && source == repo
            && !home
            && busy == ""
            && dialog == null
            && !MenuVisible
            && merge == null
            && branchLookup == null
            && prefs.Sync.AutoFetch;
        try
        {
            await source.FetchInBackground(prefs.Sync.Prune, ct);
            if (!Ready())
                return;
            var tab = ActiveSnapshot;
            // The monitor also sees the filesystem events. It is the single
            // publisher, so a fetch cannot race an independent status update.
            if (tab != null && tab.Scope() != ReadScope.Workspace)
                checkWorkspace = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            if (!Ready())
                return;
            notice = "";
            Notify(ToastKind.Error, "定时获取失败，请手动获取以查看详情");
        }
        finally
        {
            if (remoteFetch == request)
            {
                remoteFetch = null;
                fetchTrace = null;
                if (IsMounted)
                    Invalidate();
            }
        }
    }
}
