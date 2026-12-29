namespace BeautyGit;

public sealed partial class MainPage
{
    long nextRemoteFetch;
    CancellationTokenSource? remoteFetch;
    void ResetFetchTimer()=>nextRemoteFetch=Environment.TickCount64+prefs.Sync.FetchMinutes*60_000L;

    // Fetch and idle verification can finish after a click. Follow the selected
    // commit by ID and leave paged, filtered or multi-selected history intact.
    Revision[] ReconcileHistory(Snapshot fresh,out bool refreshed)
    {
        var history=data!.History;
        int index=selected<0?-1:Array.FindIndex(fresh.History,r=>r.Id==history[selected].Id);
        refreshed=historyOffset==0&&history.Length<=Repository.HistoryPageSize&&!readingHistory&&
            historyFilter.Length==0&&selectedCommits.Count==0&&(selected<0||index>=0);
        if(!refreshed)return history;
        selected=index;
        hasOlder=fresh.History.Length==Repository.HistoryPageSize;
        failedPage=null;
        return fresh.History;
    }

    async Task FetchWhileIdle(Repository source,CancellationToken session)
    {
        using var request=CancellationTokenSource.CreateLinkedTokenSource(session);
        remoteFetch=request;
        var ct=request.Token;
        bool Ready()=>!ct.IsCancellationRequested&&IsMounted&&source==repo&&!home&&
            busy==""&&dialog==null&&!MenuVisible&&merge==null&&branchLookup==null&&prefs.Sync.AutoFetch;
        try
        {
            await source.FetchInBackground(prefs.Sync.Prune,ct);
            if(!Ready())return;
            var tab=ActiveSnapshot;
            long version=tab?.Watch.Version??0,metadata=tab?.Watch.MetadataVersion??0;
            var fresh=await Task.Run(()=>source.Load(ct),ct);
            if(!Ready()||tab!=ActiveSnapshot||data!.Head!=fresh.Head||data.Branch!=fresh.Branch)return;
            tab?.AcceptSnapshot(fresh,version,metadata);
            static IEnumerable<RemoteRef> Refs(Snapshot s)=>s.RemoteTrees.SelectMany(t=>t.Branches.Values);
            if(Refs(data).SequenceEqual(Refs(fresh))&&data.Ahead==fresh.Ahead&&data.Behind==fresh.Behind)return;
            var history=ReconcileHistory(fresh,out var refreshHistory);
            data=data with{History=history,RemoteTrees=fresh.RemoteTrees,Remotes=fresh.Remotes,LocalRefs=fresh.LocalRefs,
                Ahead=fresh.Ahead,Behind=fresh.Behind,Upstream=fresh.Upstream};
            notice=refreshHistory?"已抓取远程更新":"已抓取远程更新，可按 F5 刷新历史";
            Invalidate();
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or
            TimeoutException or System.ComponentModel.Win32Exception)
        {
            if(!Ready())return;
            notice="";
            Notify(ToastKind.Error,"定时抓取失败，请手动抓取查看详情");
        }
        finally{if(remoteFetch==request)remoteFetch=null;}
    }
}
