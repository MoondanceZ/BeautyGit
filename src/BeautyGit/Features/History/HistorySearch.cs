namespace BeautyGit;

public sealed partial class MainPage
{
    Revision[]? searchHits;
    CancellationTokenSource? historySearch;
    Revision[] HistoryRows => searchHits ?? data!.History;
    string? ViewedCommit => data != null && selected >= 0 && selected < HistoryRows.Length ? HistoryRows[selected].Id : null;

    void StopSearch()
    {
        var pending = historySearch;
        historySearch = null;
        if (pending != null)
            _ = pending.CancelAsync();
        searchHits = null;
    }

    void FilterHistory(string text)
    {
        if (LeaveDocument(() => FilterHistory(text)) || ProtectPreferences(() => FilterHistory(text)))
            return;
        HideExplorer();
        if (InPreferences)
            Dismiss();
        CancelPreview();
        var id = ViewedCommit;
        StopSearch();
        var pair = selectedCommits.Count > 0;
        if (pair)
            ClearInspector();
        selected = id == null ? -1 : Array.FindIndex(data!.History, r => r.Id == id);
        focusHistory = false;
        historyFilter = text;
        page = "history";
        restoreHistoryY = 0;
        if (pair && selected >= 0)
            ReadSingle(id!);
        if (!string.IsNullOrWhiteSpace(text))
            SearchAll();
        else if (selected >= 0)
            revealCommit = id;
        else if (id != null)
            NavigateCommit(id);
        else
            ShowHistory();
        Invalidate();
    }

    // A filtered list has its own order. Never append non-contiguous search
    // matches to the paged graph, or use their indices for branch navigation.
    async void SearchAll(string? bookmark = null)
    {
        var source = repo!;
        var query = historyFilter;
        var initial = ViewedCommit;
        if (historySearch != null)
            _ = historySearch.CancelAsync();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        historySearch = request;
        var ct = request.Token;
        bool Current() => IsMounted && !ct.IsCancellationRequested && historySearch == request && repo == source && !home && historyFilter == query;
        try
        {
            var tab = ActiveSnapshot;
            var key = query.Trim();
            var hits = tab?.FindSearch(key);
            var lastChoice = initial;
            var previewed = false;
            if (hits == null)
            {
                await Task.Delay(190, ct);
                var progress = new Progress<Revision[]>(batch =>
                {
                    if (!Current() || selectedCommits.Count > 0)
                        return;
                    if (!previewed && ViewedCommit != initial)
                        lastChoice = ViewedCommit;
                    if (previewed && ViewedCommit != null)
                        lastChoice = ViewedCommit;
                    searchHits = batch;
                    selected = Array.FindIndex(batch, r => r.Id == lastChoice);
                    if (!previewed && selected < 0)
                        ClearInspector(cancelPreview: page == "history");
                    previewed = true;
                    Invalidate();
                });
                hits = await Task.Run(() => source.SearchHistory(key, ct, progress), ct);
            }
            if (!Current())
                return;
            tab?.KeepSearch(key, hits);
            if (selectedCommits.Count > 0 || ViewedCommit != null && initial != ViewedCommit)
                bookmark = null;
            var id = bookmark ?? ViewedCommit ?? lastChoice;
            searchHits = hits;
            selected = id == null ? -1 : Array.FindIndex(hits, r => r.Id == id);
            selectedCommits.IntersectWith(hits.Select(r => r.Id));
            if (selected < 0)
                ClearInspector(cancelPreview: page == "history");
            else if (bookmark != null || previewed && details == null && singleRequest == null && selectedCommits.Count == 0)
            {
                ClearInspector();
                selected = Array.FindIndex(hits, r => r.Id == id);
                centerCommit = id;
                ReadSingle(id!);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (Current())
                NotifyError(Strings.CommitSearchFailed + ex.Message);
        }
        finally
        {
            if (historySearch == request)
            {
                historySearch = null;
                if (IsMounted)
                    Invalidate();
            }
        }
    }
}
