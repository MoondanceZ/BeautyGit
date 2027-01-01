namespace BeautyGit;

public sealed partial class MainPage
{
    long nextRemoteFetch;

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

    Task FetchWhileIdle(Repository source, CancellationToken session)
    {
        // The idle session gates scheduling only. Once started, a fetch belongs to
        // its repository and may outlive both the active view and the tab.
        if (session.IsCancellationRequested || WriteBlocked(source.Root))
            return Task.CompletedTask;
        var prune = prefs.Sync.Prune;
        StartTransfer(
            source.Root,
            Strings.AutoFetch,
            async (job, ct) =>
            {
                job.Quiet = true;
                try
                {
                    await source.FetchInBackground(prune, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    if (IsActiveTab(source.Root))
                        notice = "";
                    throw new InvalidOperationException(Strings.AutoFetchFailedFetchManuallyForDetails, ex);
                }
                return Strings.AutoFetchComplete;
            },
            fetchOnly: true
        );
        return RunningTransfer(source.Root)?.Completion ?? Task.CompletedTask;
    }
}
