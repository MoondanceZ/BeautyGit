namespace BeautyGit;

public sealed partial class MainPage
{
    sealed record PendingTab(string Path,CancellationTokenSource Stop,Task Ready);
    PendingTab? preloading;

    void ScanRecentRepositories()
    {
        if(!IsMounted||lifetime.IsCancellationRequested)return;
        // The active tab has its snapshot already. Reuse each inactive tab's
        // status for the project rail instead of also running RepoSummary.Read.
        var open=new HashSet<string>(tabs,Projects.Paths);
        _=PreloadTabs();
        foreach(var path in prefs.Recent.ToArray())
            if(!open.Contains(path))_=Scan(path);
    }

    void CancelTabRead(string path)
    {
        if(preloading is {} pending&&Projects.Paths.Equals(path,pending.Path))
            _=pending.Stop.CancelAsync();
    }

    bool queueRunning,queueAgain;
    async Task PreloadTabs()
    {
        queueAgain=true;
        if(queueRunning)return;
        queueRunning=true;
        try
        {
            do{queueAgain=false;await PreloadPass();}while(queueAgain&&!lifetime.IsCancellationRequested);
        }
        finally{queueRunning=false;}
    }

    async Task PreloadPass()
    {
        // Load already runs several Git commands in parallel. Allow one extra
        // repository at a time and give explicit opens priority over the queue.
        var token=lifetime.Token;
        int active=tabs.FindIndex(IsActiveTab);
        var order=tabs.Select((path,i)=>(path,i)).OrderBy(x=>Math.Abs(x.i-active)).ToArray();
        try
        {
            foreach(var (path,_) in order)
            {
                token.ThrowIfCancellationRequested();
                while(busy!=""||tabRead!=null)await Task.Delay(60,token);
                if(!tabs.Contains(path,Projects.Paths)||snapshots.Any(t=>Projects.Paths.Equals(t.Source.Root,path)))continue;
                using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
                stop.CancelAfter(TimeSpan.FromSeconds(12));
                preloading=new(path,stop,PreloadTab(path,stop.Token));
                await preloading.Ready;
                preloading=null;
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        finally{preloading=null;}
    }

    async Task PreloadTab(string path,CancellationToken token)
    {
        var git=GitInstallation.Executable;
        TabSnapshot loaded;
        try{loaded=await ReadSnapshot(path,true,true,token);}
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            // A moved repository, an index lock or a partial clone must not
            // block the other tabs. An explicit open will retry and report errors.
            if(!token.IsCancellationRequested&&tabs.Contains(path,Projects.Paths))
                _=Scan(path);
            return;
        }
        if(token.IsCancellationRequested||!IsMounted||git!=GitInstallation.Executable||
            !tabs.Contains(path,Projects.Paths)||snapshots.Any(t=>Projects.Paths.Equals(t.Source.Root,path)))
        {
            loaded.Watch.Dispose();
            return;
        }
        snapshots.Add(loaded);
        BalanceTabCache(changed:true);
        UpdateSummary(loaded.Source,loaded.State);
        // Detail reads never hold the foreground waiter for a preloaded tab.
        if(loaded.State.History.Length>0&&tabCacheBudget>0)_=WarmFirstDetail(loaded);
    }

    readonly SemaphoreSlim warmSlots=new(1);
    async Task WarmFirstDetail(TabSnapshot tab)
    {
        var ct=lifetime.Token;
        try
        {
            await warmSlots.WaitAsync(ct);
            try
            {
                var state=tab.State;
                if(tabCacheBudget==0||!snapshots.Contains(tab)||ActiveSnapshot==tab||state.History.Length==0)return;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(4));
                string id=state.History[0].Id;
                var batch=await Task.Run(()=>tab.Source.NeighborDetails([id],timeout.Token),timeout.Token);
                if(IsMounted&&tab.State==state&&snapshots.Contains(tab)&&ActiveSnapshot!=tab&&
                    batch.TryGetValue(id,out var detail))
                {
                    tab.Details.Add(id,detail);
                    BalanceTabCache(changed:true);
                }
            }
            finally{warmSlots.Release();}
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){ /* A click retries speculative reads. */ }
    }
}
