namespace BeautyGit;

public sealed partial class MainPage
{
    bool restoringSession,restoringView;
    bool restoringTabs=>restoringSession||restoringView;
    TabSession CurrentSession()=>new([..tabs],home?null:repo?.Root,home?"home":page){Pinned=tabs.Where(pinnedTabs.Contains).ToArray()};

    void SaveNavigation()
    {
        if(restoringTabs||failedSettings)return;
        var saved=prefs.Session??TabSession.Empty;
        if(saved.Page!=(home?"home":page)||!Projects.Paths.Equals(saved.Active,home?null:repo?.Root)||
           !(saved.Paths??[]).SequenceEqual(tabs,Projects.Paths))SaveSoon();
    }

    Task<(TabSession,RootProbe?)>? startingSession;
    void PrepareSession(TabSession previous)
    {
        var token=lifetime.Token;
        startingSession=Task.Run(()=>{
            var available=previous.Available();
            var path=Program.StartPath??available.Active;
            return (available,path==null?null:ProbeRoot(path,token));
        },token);
    }

    async Task RestoreTabs()
    {
        var previous=prefs.Session??TabSession.Empty;
        TabSession available;
        try{(available,nextRoot)=await startingSession!;}
        catch{restoringSession=false;throw;}
        finally{startingSession=null;}
        lifetime.Token.ThrowIfCancellationRequested();
        // Leave the global startup gate as soon as the tab strip is known.
        RunTabRead(token=>RestoreActiveTab(previous,available,token));
    }

    async Task RestoreActiveTab(TabSession previous,TabSession available,CancellationToken token)
    {
        try
        {
            tabs.AddRange(available.Paths);
            pinnedTabs.UnionWith(available.Pinned);
            // An explicit launch path wins, while the previous strip is retained.
            if(Program.StartPath is {} requested)
            {
                await Open(requested,token:token);
                return;
            }
            if(available.Active!=null)
            {
                int index=tabs.FindIndex(x=>Projects.Paths.Equals(x,available.Active));
                while(tabs.Count>0)
                {
                    token.ThrowIfCancellationRequested();
                    string path=tabs[index];
                    try
                    {
                        await Open(path,Projects.Paths.Equals(path,available.Active)?available.Page:"history",token);
                        return;
                    }
                    catch(Exception ex) when(!token.IsCancellationRequested&&home&&ex is IOException or InvalidOperationException or UnauthorizedAccessException)
                    {
                        // A .git file may point at a worktree that is no longer registered.
                        tabs.RemoveAll(p=>Projects.Paths.Equals(p,path));
                        pinnedTabs.Remove(path);
                        index=Math.Min(index,tabs.Count-1);
                    }
                }
            }
            if(!available.Paths.SequenceEqual(previous.Paths??[],Projects.Paths)||available.Active!=null)Save();
        }
        finally
        {
            restoringSession=false;
            if(IsMounted&&!lifetime.IsCancellationRequested)
                Root!.RequestAfterLayout(ScanRecentRepositories);
        }
    }
}
