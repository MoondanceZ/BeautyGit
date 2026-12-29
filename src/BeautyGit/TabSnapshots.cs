namespace BeautyGit;

public sealed partial class MainPage
{
    // The initial snapshot and cached view share a watcher. A change during
    // a read or while the tab is hidden invalidates the relevant data.
    sealed class TabSnapshot(Repository source,WorkspaceWatch watch,Snapshot state,long version,long metadata)
    {
        public readonly Repository Source=source;
        public readonly WorkspaceWatch Watch=watch;
        public Snapshot State {get;private set;}=state;
        public long FileVersion=>version;
        public readonly RecentDetails Details=new();
        long readAt=Environment.TickCount64;
        readonly string git=GitInstallation.Executable;
        // Age calls for a background verification, not a blocking reopen. Known
        // metadata changes and unreliable watches must still be checked first.
        public bool NeedsVerification=>Environment.TickCount64-readAt>=120_000;
        public long MetadataVersion=>metadata;
        bool CanReuseHistory=>Watch.CoversRepository&&Watch.MetadataVersion==metadata&&
            git==GitInstallation.Executable&&
            State is {Rebase:null,Pending:null,Merging:false}&&!State.Changes.Any(c=>c.Conflict)&&
            Directory.Exists(Path.Combine(Source.Root,".git"));

        // Use the counters sampled BEFORE Git started. A save during that read
        // must still invalidate the result when this tab is next activated.
        public void AcceptSnapshot(Snapshot fresh,long start,long startMetadata)
        {
            State=fresh;
            version=start;
            metadata=startMetadata;
            readAt=Environment.TickCount64;
        }

        public void AcceptChanges(Change[] files,long start)
        {
            if(!State.Changes.SequenceEqual(files))State=State with{Changes=files};
            version=start;
        }

        public async Task<bool> TryReuse(CancellationToken token)
        {
            if(!CanReuseHistory)return false;
            var current=Watch.Version;
            if(current==version)return true;
            // An editor save or an index change alone cannot change the commit graph.
            var files=await Task.Run(()=>Source.ReadChanges(token),token);
            token.ThrowIfCancellationRequested();
            if(!CanReuseHistory||files.Any(c=>c.Conflict))return false;
            AcceptChanges(files,current);
            return true;
        }
    }

    const int MaxSnapshots=16;
    readonly List<TabSnapshot> snapshots=[];
    TabSnapshot? ActiveSnapshot=>snapshots.Count>0&&snapshots[0].Source==repo?snapshots[0]:null;

    void EvictSnapshot(string root)
    {
        if(!tabs.Contains(root,Projects.Paths))tabViews.Remove(root);
        else if(tabViews.TryGetValue(root,out var saved))saved.Content=null;
        int i=snapshots.FindIndex(t=>Projects.Paths.Equals(t.Source.Root,root));
        if(i<0)return;
        snapshots[i].Watch.Dispose();
        snapshots.RemoveAt(i);
    }

    void TrimSnapshots()
    {
        foreach(var key in tabViews.Keys.ToArray())
            if(!tabs.Contains(key,Projects.Paths))tabViews.Remove(key);
        foreach(var item in snapshots.ToArray())
            if(!tabs.Contains(item.Source.Root,Projects.Paths))EvictSnapshot(item.Source.Root);
        while(snapshots.Count>MaxSnapshots)EvictSnapshot(snapshots[^1].Source.Root);
    }

    async Task<TabSnapshot> LoadTab(string path,bool exactRoot)
    {
        var hit=snapshots.Find(t=>Projects.Paths.Equals(t.Source.Root,path));
        var token=lifetime.Token;
        if(hit!=null&&await hit.TryReuse(token))return hit;
        var loaded=await Task.Run(async ()=>{
            var next=await Repository.Open(path,token);
            if(exactRoot&&!Projects.Paths.Equals(next.Root,path))
                throw new InvalidOperationException("目录已不再是独立的 Git 仓库。");
            next.Record=line=>{lock(commands){commands.Add(line);if(commands.Count>200)commands.RemoveAt(0);}};
            var watch=next.WatchWorkspace();
            try
            {
                long version=watch.Version,metadata=watch.MetadataVersion;
                return new TabSnapshot(next,watch,await next.Load(token),version,metadata);
            }
            catch{watch.Dispose();throw;}
        },token);
        if(token.IsCancellationRequested)loaded.Watch.Dispose();
        token.ThrowIfCancellationRequested();
        return loaded;
    }

    void ActivateSnapshot(TabSnapshot tab)
    {
        StopWorkspaceWatch();
        if(!snapshots.Remove(tab))EvictSnapshot(tab.Source.Root);
        snapshots.Insert(0,tab);
        TrimSnapshots();
        StartWorkspaceWatch(tab);
    }

    void UpdateSummary(Repository source,Snapshot state,bool scanTechnology=false)
    {
        var path=source.Root;
        var old=summaries.GetValueOrDefault(path);
        summaries[path]=new(state.Branch,state.Changes.Length,old?.Technology??Technology.Empty);
        if(scanTechnology||old==null&&!versions.ContainsKey(path)||old?.Error!=null)
            _=Scan(path,source);
    }
}
