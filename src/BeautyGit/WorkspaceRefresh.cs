namespace BeautyGit;

public sealed partial class MainPage
{
    CancellationTokenSource? workspaceSession;
    bool checkWorkspace,statusUnavailable;

    // A single background reader services only inactive tabs that signalled a change.
    // Leave their history and full verification to activation.
    async Task WatchInactiveTabs(CancellationToken ct)
    {
        var checkedAt=new Dictionary<TabSnapshot,long>();
        try
        {
            while(true)
            {
                await Task.Delay(900,ct);
                if(!IsMounted)continue;
                BalanceTabCache();
                foreach(var old in checkedAt.Keys.Where(t=>!snapshots.Contains(t)).ToArray())checkedAt.Remove(old);
                if(HostWindow?.WindowState==WindowState.Minimized)continue;
                foreach(var tab in snapshots.ToArray())
                {
                    if(busy!=""||tabRead!=null||ct.IsCancellationRequested)break;
                    var source=tab.Source;
                    if(IsActiveTab(source.Root)||Transferring(source.Root)||!snapshots.Contains(tab))continue;
                    long version=tab.Watch.Version;
                    if(version==tab.FileVersion||Environment.TickCount64-tab.Watch.LastSignal<300||
                        checkedAt.TryGetValue(tab,out var last)&&Environment.TickCount64-last<4000)continue;
                    checkedAt[tab]=Environment.TickCount64;
                    try
                    {
                        var status=await Task.Run(()=>source.ReadWorkspace(ct),ct);
                        if(ct.IsCancellationRequested||IsActiveTab(source.Root)||Transferring(source.Root)||tabRead!=null||
                            !snapshots.Contains(tab)||tab.Watch.Version!=version)continue;
                        var prior=tab.State;
                        tab.AcceptChanges(status,version);
                        if(summaries.TryGetValue(source.Root,out var summary))
                            summaries[source.Root]=summary with{Changes=status.Changes.Length,Branch=status.Branch??"HEAD",Conflict=status.Changes.Any(c=>c.Conflict)};
                        if(prior!=tab.State||prior.Branch!=status.Branch)Invalidate();
                    }
                    catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException
                        or TimeoutException or System.ComponentModel.Win32Exception)
                    {
                        // A moved or temporarily offline repository is reported on open.
                    }
                }
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
    }

    void StopWorkspaceWatch()
    {
        StopWarmup();
        if(workspaceSession!=null)_=workspaceSession.CancelAsync();
        workspaceSession=null;
    }

    void StartWorkspaceWatch(TabSnapshot tab)
    {
        checkWorkspace=true;
        statusUnavailable=false;
        workspaceSession=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        ResetFetchTimer();
        _=MonitorWorkspace(tab.Source,tab.Watch,tab.NeedsVerification,workspaceSession);
    }

    // Only the signal counters are written from filesystem threads. All view state is
    // read and reconciled on the AwAUI context, with at most one live read per session.
    async Task MonitorWorkspace(Repository source,WorkspaceWatch watch,bool verify,CancellationTokenSource session)
    {
        var ct=session.Token;
        long seen=0,lastRead=0,nextPoll=0;
        bool active=false,work=false;
        int failures=0;
        bool Ready()=>!ct.IsCancellationRequested&&IsMounted&&repo==source&&!home&&!Transferring(source.Root)&&busy==""&&tabRead==null&&
            dialog==null&&!MenuVisible&&merge==null&&branchLookup==null&&previewRead==null;
        try
        {
            while(true)
            {
                await Task.Delay(150,ct);
                if(!Ready()||HostWindow is not {} window)continue;
                if(window.WindowState==WindowState.Minimized){active=false;checkWorkspace=true;continue;}
                long now=Environment.TickCount64;
                if(prefs.Sync.AutoFetch&&now>=nextRemoteFetch&&remoteFetch==null&&
                    data is {Remotes.Length:>0,Rebase:null,Pending:null,Merging:false}&&
                    !data.Changes.Any(c=>c.Conflict)&&!readingHistory)
                {
                    ResetFetchTimer();
                    _=FetchWhileIdle(source,ct);
                }
                bool force=checkWorkspace||window.IsActive&&!active||InWork&&!work;
                active=window.IsActive;
                work=InWork;
                long version=watch.Version,meta=watch.MetadataVersion;
                var tab=ActiveSnapshot;
                bool reload=tab!=null&&(tab.NetworkChanged||verify&&tab.NeedsVerification||meta!=tab.MetadataVersion||
                    !watch.CoversRepository&&(force||now>=nextPoll));
                if(!force)
                {
                    if(now<nextPoll&&version==seen&&(!reload||failures>0))continue;
                    // Coalesce editor saves and Git's atomic renames. Continuous writes
                    // must not starve refreshes, even during long builds.
                    if(now-lastRead<450||now-watch.LastSignal<220&&now-lastRead<1600)continue;
                }
                checkWorkspace=false;
                lastRead=now;
                var prior=data!;
                var previous=picked;
                bool side=stagedSide;
                bool StillCurrent()=>Ready()&&ReferenceEquals(prior,data)&&work==InWork&&
                    ReferenceEquals(previous,picked)&&side==stagedSide;

                try
                {
                    // An older cached tab is already visible. Replace the usual
                    // activation status read with one verification, off the UI thread.
                    var full=reload?await Task.Run(()=>source.Load(ct),ct):null;
                    var status=full==null?await Task.Run(()=>source.ReadWorkspace(ct),ct):null;
                    if(status!=null&&(status.Head!=prior.Head||(status.Branch??prior.Rebase?.Branch??"HEAD")!=prior.Branch))
                        full=await Task.Run(()=>source.Load(ct),ct);
                    var files=full?.Changes??status!.Changes;
                    var staged=full?.StagedVersion??status!.StagedVersion;
                    if(!StillCurrent()||tab!=ActiveSnapshot){if(!ct.IsCancellationRequested)checkWorkspace=true;continue;}
                    bool networkChanged=tab?.NetworkChanged==true;
                    if(full!=null)
                    {
                        tab!.AcceptSnapshot(full,version,meta);
                        verify=false;
                    }
                    else tab?.AcceptChanges(status!,version);
                    bool changed=prior.StagedVersion!=staged||!prior.Changes.SequenceEqual(files);
                    bool headChanged=full!=null&&(full.Head!=prior.Head||full.Branch!=prior.Branch||
                        full.Merging!=prior.Merging||full.Rebase!=prior.Rebase||full.Pending!=prior.Pending);
                    var (file,index)=DefaultPreview(files,previous,side);
                    seen=version;
                    nextPoll=Environment.TickCount64+(active&&work?8000:30000);
                    failures=0;
                    bool redraw=statusUnavailable||full!=null||changed;
                    statusUnavailable=false;
                    if(networkChanged&&full!=null&&(full.Rebase!=null||full.Merging||full.Changes.Any(x=>x.Conflict)))
                    {
                        page="work";focusDiff=false;checkWorkspace=true;
                    }
                    if(headChanged)
                    {
                        data=full!;
                        if(amend)ClearAmend();
                        ResetHistory();
                        if(page=="history"&&data.History.Length>0)
                        {
                            selected=0;ReadSingle(data.History[0].Id);
                        }
                        if(!string.IsNullOrWhiteSpace(historyFilter))SearchAll();
                    }
                    else if(full!=null)data=full with{History=ReconcileHistory(full,out _)};
                    else if(changed)data=prior with{Changes=files,StagedVersion=staged};
                    if(full!=null)UpdateSummary(source,full);
                    if(changed||headChanged)
                    {
                        if(summaries.TryGetValue(source.Root,out var summary))
                            summaries[source.Root]=summary with{Changes=files.Length,Branch=data!.Branch,Conflict=files.Any(c=>c.Conflict)};
                        ReconcileSelection(files);
                    }
                    if(previous!=null&&(file!=previous||side!=index))
                    {
                        picked=null;patch="";stagedSide=false;
                        if(file==null)focusDiff=false;
                        redraw=true;
                    }
                    // Show the file list immediately. A large diff should neither delay
                    // the badge nor replace a more recent click while it loads.
                    if(redraw)Invalidate();
                    if(!work||file==null)continue;
                    prior=data!;previous=picked;side=stagedSide;
                    // The same path and status can represent newly saved or re-staged content.
                    var nextPatch=await Task.Run(()=>ReadPreview(source,file,index,ct,log:false),ct);
                    if(!StillCurrent()){if(!ct.IsCancellationRequested)checkWorkspace=true;continue;}
                    if(file!=previous||side!=index||nextPatch!=patch)
                    {
                        picked=file;stagedSide=index;patch=nextPatch;
                        Invalidate();
                    }
                }
                catch(OperationCanceledException) when(ct.IsCancellationRequested){return;}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException
                    or TimeoutException or System.ComponentModel.Win32Exception)
                {
                    if(!Ready())continue;
                    // Keep the last good list while a checkout or an index lock is in flight.
                    seen=version;
                    nextPoll=Environment.TickCount64+2500;
                    if(++failures>=2&&!statusUnavailable)Update(()=>statusUnavailable=true);
                }
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        finally
        {
            if(workspaceSession==session)workspaceSession=null;
            session.Dispose();
        }
    }

    void ReconcileSelection(Change[] files)
    {
        if(workSelection.Count==0)return;
        workSelection.IntersectWith(files.Where(c=>selectionConflict?c.Conflict:selectionIndex?c.Staged:c.Unstaged).Select(c=>c.Path));
        if(workSelection.Count==0)ClearFileSelection();
        else if(workAnchor==null||!workSelection.Contains(workAnchor))workAnchor=workSelection.First();
    }
}
