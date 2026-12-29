namespace BeautyGit;

public sealed partial class MainPage
{
    bool restoringTabs;
    TabSession CurrentSession()=>new([..tabs],home?null:repo?.Root,home?"home":page){Pinned=tabs.Where(pinnedTabs.Contains).ToArray()};

    void SaveNavigation()
    {
        if(restoringTabs||failedSettings)return;
        var saved=prefs.Session??TabSession.Empty;
        if(saved.Page!=(home?"home":page)||!Projects.Paths.Equals(saved.Active,home?null:repo?.Root)||
           !(saved.Paths??[]).SequenceEqual(tabs,Projects.Paths))Save();
    }

    async Task RestoreTabs()
    {
        try
        {
            var token=lifetime.Token;
            var previous=prefs.Session??TabSession.Empty;
            var available=await Task.Run(previous.Available,token);
            token.ThrowIfCancellationRequested();
            tabs.AddRange(available.Paths);
            pinnedTabs.UnionWith(available.Pinned);
            // An explicit launch path wins, while the previous strip is retained.
            if(Program.StartPath is {} requested)
            {
                await Open(requested);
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
                        await Open(path,Projects.Paths.Equals(path,available.Active)?available.Page:"history");
                        return;
                    }
                    catch(Exception ex) when(home&&ex is IOException or InvalidOperationException or UnauthorizedAccessException)
                    {
                        // A .git file may point at a worktree that is no longer registered.
                        tabs.RemoveAt(index);
                        pinnedTabs.Remove(path);
                        index=Math.Min(index,tabs.Count-1);
                    }
                }
            }
            if(!available.Paths.SequenceEqual(previous.Paths??[],Projects.Paths)||available.Active!=null)Save();
        }
        finally
        {
            restoringTabs=false;
            if(IsMounted&&!lifetime.IsCancellationRequested)
                Root!.RequestAfterLayout(ScanRecentRepositories);
        }
    }
}
