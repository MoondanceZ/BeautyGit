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

    async Task PreloadTabs()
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
        UpdateSummary(loaded.Source,loaded.State);
    }
}
