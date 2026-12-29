namespace BeautyGit;

public sealed partial class MainPage
{
    Revision[]? searchHits;
    CancellationTokenSource? historySearch;
    Revision[] HistoryRows=>searchHits??data!.History;
    string? ViewedCommit=>data!=null&&selected>=0&&selected<HistoryRows.Length?HistoryRows[selected].Id:null;

    void StopSearch()
    {
        var pending=historySearch;
        historySearch=null;
        if(pending!=null)_=pending.CancelAsync();
        searchHits=null;
    }

    void FilterHistory(string text)
    {
        if(InPreferences)Dismiss();
        CancelPreview();
        string? id=ViewedCommit;
        StopSearch();
        bool pair=selectedCommits.Count>0;
        if(pair)ClearInspector();
        selected=id==null?-1:Array.FindIndex(data!.History,r=>r.Id==id);
        focusHistory=false;
        historyFilter=text;page="history";
        restoreHistoryY=0;
        if(pair&&selected>=0)ReadSingle(id!);
        if(!string.IsNullOrWhiteSpace(text))SearchAll();
        else if(selected>=0)revealCommit=id;
        else if(id!=null)NavigateCommit(id);
        else ShowHistory();
        Invalidate();
    }

    // A filtered list has its own order. Never append non-contiguous search
    // matches to the paged graph, or use their indices for branch navigation.
    async void SearchAll(string? bookmark=null)
    {
        var source=repo!;
        string query=historyFilter;
        var initial=ViewedCommit;
        if(historySearch!=null)_=historySearch.CancelAsync();
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        historySearch=request;
        var ct=request.Token;
        bool Current()=>IsMounted&&!ct.IsCancellationRequested&&historySearch==request&&
            repo==source&&!home&&historyFilter==query;
        try
        {
            await Task.Delay(220,ct);
            var hits=await Task.Run(()=>source.SearchHistory(query,ct),ct);
            if(!Current())return;
            // A click while Git was searching takes precedence over a saved selection.
            if(initial!=ViewedCommit||selectedCommits.Count>0)bookmark=null;
            var id=bookmark??ViewedCommit;
            searchHits=hits;
            selected=id==null?-1:Array.FindIndex(hits,r=>r.Id==id);
            selectedCommits.IntersectWith(hits.Select(r=>r.Id));
            if(selected<0)ClearInspector(cancelPreview:page=="history");
            else if(bookmark!=null)
            {
                ClearInspector();
                selected=Array.FindIndex(hits,r=>r.Id==id);
                centerCommit=id;
                ReadSingle(id!);
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception ex){if(Current())NotifyError("搜索提交失败。"+ex.Message);}
        finally
        {
            if(historySearch==request){historySearch=null;if(IsMounted)Invalidate();}
        }
    }
}
