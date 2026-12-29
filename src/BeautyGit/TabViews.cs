namespace BeautyGit;

public sealed partial class MainPage
{
    // Every open tab keeps a bookmark, even after its larger snapshot is evicted.
    // These objects contain view state, never a live control tree or event targets.
    readonly Dictionary<string,TabView> tabViews=new(Projects.Paths);
    readonly Dictionary<string,(object? Key,ScrollController Scroll)> panelScrolls=[];

    Div TrackPanel(string name,Div panel)
    {
        if(!panelScrolls.TryGetValue(name,out var current)||!Equals(current.Key,panel.Key))
            panelScrolls[name]=current=(panel.Key,new ScrollController{ScrollAnchoring=false});
        panel.ScrollController=current.Scroll;
        return panel;
    }

    sealed class TabView(MainPage p)
    {
        public PreloadTarget Target=>new(Page,Selected,Detail.Tab==1?Detail.Path:null,
            Work.File?.Path,Work.Staged,Work.Parallel);
        public readonly string Page=p.page;
        public readonly (string Query,bool Tree,string[] Folded) WorkFilter=(p.fileQuery,p.fileTree,[..p.foldedPaths]);
        public readonly string? Selected=p.ViewedCommit;
        public readonly string[] Selection=[..p.selectedCommits];
        public readonly (string? Anchor,bool Reversed,string? File) Pair=(p.historyAnchor,p.reversed,p.revisionBrowser?.File?.Path);
        public readonly (string Filter,string? Branch,bool Remote) History=(p.historyFilter,p.locatedBranch,p.locatedRemote);
        public readonly (int Offset,int Count,bool More) Range=(p.historyOffset,p.data!.History.Length,p.hasOlder);
        public readonly (double Y,string? Id) Top=p.HistoryPosition();
        public readonly (bool Local,bool Remote,bool Tags,string Query,int Limit) Refs=
            (p.showBranches,p.showRemotes,p.showTags,p.refQuery,p.tagLimit);
        public readonly string[] Folders=[..p.searchFolders],Closed=[..p.closedGroups],Files=[..p.workSelection];
        public readonly (int Tab,string? Path,bool Expanded,int Limit) Detail=(p.detailTab,p.detailPath,p.expanded,p.changeLimit);
        public readonly (string Dir,string Query,int Limit) Tree=(p.treeDir,p.treeQuery,p.treeLimit);
        public readonly (Change? File,bool Staged,bool Focus,bool Rail,bool Parallel) Work=
            (p.picked,p.stagedSide,p.focusDiff,p.workRail,p.sideBySide);
        public readonly (bool Index,bool Conflict,string? Anchor) FileSelection=(p.selectionIndex,p.selectionConflict,p.workAnchor);
        public readonly (string? Id,string Search,int Limit,bool Index,string? File) Stash=
            (p.selectedStash?.Id,p.stashFilter,p.stashLimit,p.stashIndex,p.stashBrowser?.File?.Path);
        public readonly Dictionary<string,double> Scrolls=p.panelScrolls.ToDictionary(x=>x.Key,x=>x.Value.Scroll.OffsetY);
        public readonly (FileVersion? File,bool Full,double Y) Diff=(p.mainDiff.Version,p.mainDiff.Full!=null,p.mainDiff.ActiveScroll.OffsetY);
        public TabContent? Content=p.ActiveSnapshot is {} tab?new(p,tab):null;
    }

    // Bound the heavy part independently of the number of open tabs. Unusually
    // large previews can be rebuilt from the saved commit and file path.
    sealed class TabContent(MainPage p,TabSnapshot tab)
    {
        public readonly long Version=tab.FileVersion;
        public readonly bool IgnoreCr=p.repo!.IgnoreCrAtEol;
        public readonly Revision[]? Rows=p.data!.History.Length<=5000?p.data.History:null;
        public readonly GraphLayout? Graph=p.data!.History==p.rendered&&p.rendered.Length<=5000?
            new(p.graph,p.branchHues,p.pitch,p.primaryLine):null;
        public readonly CommitDetail? Detail=p.details is {Files.Length:<=5000,Body.Length:<=262144}?p.details:null;
        public readonly string[]? Paths=p.treePaths is {Length:<=20000}?p.treePaths:null;
        public readonly string? Preview=p.preview.Length<=1048576?p.preview:null;
        public readonly string? Patch=p.patch.Length<=1048576?p.patch:null;
        public readonly DiffState? Diff=p.mainDiff.Source is {Length:<=524288}?p.mainDiff:null;
        public readonly PreviewBrowser? Pair=Completed(p.revisionBrowser);
        public readonly PreviewBrowser? Stash=Completed(p.stashBrowser);
        long? estimatedBytes;
        public long EstimatedBytes(TabSnapshot snapshot)=>estimatedBytes??=EstimateTabContent(this,snapshot);
        static PreviewBrowser? Completed(PreviewBrowser? browser)=>
            browser is {Ready:true,Files.Detail.Files.Length:<=5000}&&browser.Patch?.Length is not >1048576?browser:null;
    }

    (double Y,string? Id) HistoryPosition()
    {
        var rows=HistoryRows;
        var visible=VisibleHistory(rows);
        double y=restoreHistoryY??historyScroll.OffsetY;
        int top=(int)(y/RowHeight);
        return (y,top>=0&&top<visible.Count?rows[visible[top]].Id:null);
    }

    void RememberTab()
    {
        if(restoringView||home||repo==null||data==null||!tabs.Contains(repo.Root,Projects.Paths))return;
        tabViews[repo.Root]=new TabView(this);
    }

    async Task RestoreTab(TabSnapshot tab,string? startupPage,CancellationToken token)
    {
        tabViews.Remove(tab.Source.Root,out var view);
        var state=tab.State;
        bool interrupted=state.Rebase!=null||state.Pending!=null||state.Changes.Any(c=>c.Conflict);
        page=interrupted?"work":startupPage??view?.Page??"history";
        var cache=view?.Content;
        if(cache?.IgnoreCr!=prefs.IgnoreCrAtEol)cache=null;
        bool sameFiles=cache!=null&&tab.Watch.Version==tab.FileVersion&&
            (cache.Version==tab.FileVersion||view?.Target.File is {} tracked&&
                tab.Watch.IsPreviewCurrent(tracked,tab.PreviewStamp));
        mainDiff=cache?.Diff is {} diff&&(page!="work"||sameFiles)?diff:new();
        panelScrolls.Clear();
        ResetHistory();ResetStorage(open:false);
        picked=null;patch="";stagedSide=false;focusDiff=false;
        expanded=view?.Detail.Expanded??false;
        historyFilter=view?.History.Filter??"";
        showBranches=view?.Refs.Local??true;showRemotes=view?.Refs.Remote??true;showTags=view?.Refs.Tags??false;
        FilterRefs(view?.Refs.Query??"");
        closedGroups.Clear();
        workList=null;fileQuery=view?.WorkFilter.Query??"";fileTree=view?.WorkFilter.Tree??false;
        foldedPaths.Clear();
        if(view!=null)foldedPaths.UnionWith(view.WorkFilter.Folded);
        if(view!=null)
        {
            tagLimit=view.Refs.Limit;
            searchFolders.UnionWith(view.Folders);
            closedGroups.UnionWith(view.Closed);
            workRail=view.Work.Rail;sideBySide=view.Work.Parallel;
            stashFilter=view.Stash.Search;stashLimit=view.Stash.Limit;
            if(!interrupted)
            {
                workSelection=[..view.Files];
                (selectionIndex,selectionConflict,workAnchor)=view.FileSelection;
                ReconcileSelection(state.Changes);
                if(view.Work.File is {} prior)
                {
                    var file=state.Changes.FirstOrDefault(f=>f.Path==prior.Path&&!f.Conflict);
                    if(file!=null)
                    {
                        stagedSide=file.Staged&&(!file.Unstaged||view.Work.Staged);
                        if(sameFiles&&file==prior&&stagedSide==view.Work.Staged&&cache?.Patch!=null)
                        {
                            picked=file;patch=cache.Patch;
                        }
                        else if(page=="work")
                        {
                            await PreviewChange(file,stagedSide,token);
                            token.ThrowIfCancellationRequested();
                        }
                        focusDiff=page=="work"&&view.Work.Focus&&picked!=null;
                    }
                }
            }
            await RestoreHistory(view,cache,token);
            token.ThrowIfCancellationRequested();
        }
        if(page=="stash")
        {
            var entry=state.Stashes.FirstOrDefault(s=>s.Id==view?.Stash.Id&&MatchStash(s));
            if(entry==null)OpenStashPage();
            else if(cache?.Stash!=null)
            {
                selectedStash=entry;stashIndex=view!.Stash.Index;stashBrowser=cache.Stash;
            }
            else SelectStash(entry,view!.Stash.Index,view.Stash.File);
        }
        if(page=="work"&&state.Rebase!=null&&merge==null)
        {
            await PreviewChange(token:token);
            token.ThrowIfCancellationRequested();
        }
        if(page=="history"&&selected<0&&view==null&&state.History.Length>0)
        {
            selected=0;
            ReadSingle(state.History[0].Id);
        }
        if(view!=null)RestorePanelScrolls(view,tab);
        if(!string.IsNullOrWhiteSpace(historyFilter))SearchAll(view?.Selected==ViewedCommit?null:view?.Selected);
    }

    void RestorePanelScrolls(TabView view,TabSnapshot tab)
    {
        Root!.RequestAfterLayout(()=>{
            if(!IsMounted||home||ActiveSnapshot!=tab)return;
            static void Jump(ScrollController scroll,double y)
            {
                if(scroll.Element!=null&&y>0)scroll.JumpTo(0,Math.Min(y,scroll.MaxOffset.Y));
            }
            foreach(var (name,y) in view.Scrolls)
                if(panelScrolls.TryGetValue(name,out var panel))Jump(panel.Scroll,y);
            if(page==view.Page&&mainDiff.Version==view.Diff.File&&(mainDiff.Full!=null)==view.Diff.Full)
                Jump(mainDiff.ActiveScroll,view.Diff.Y);
        });
    }

    async Task RestoreHistory(TabView view,TabContent? cache,CancellationToken token)
    {
        var rows=data!.History;
        if(cache?.Rows is {} cached)
        {
            rows=cached;
            historyOffset=view.Range.Offset;
            hasOlder=view.Range.More;
            if(cache.Graph is {} layout)
            {
                rendered=rows;
                (graph,branchHues,pitch,primaryLine)=(layout.Rows,layout.Hues,layout.Pitch,layout.Primary);
            }
        }
        else if(rows.Length==Repository.HistoryPageSize)
        {
            // A ref changed or the heavy cache was evicted. Recover the old range
            // from Git, then resolve both the selection and the top row by hash.
            var source=repo!;
            bool Missing(string? id)=>id!=null&&!rows.Any(r=>r.Id==id);
            if(view.Range.Offset>0||view.Range.Count>rows.Length||Missing(view.Selected)||Missing(view.Top.Id)||
                view.Selection.Length>1&&view.Selection.Any(Missing))
            {
                int start=Math.Max(0,view.Range.Offset-Repository.HistoryPageSize);
                int count=Math.Min(5000,view.Range.Count+2*Repository.HistoryPageSize);
                var part=await Task.Run(()=>source.History(start,count:count,ct:token),token);
                token.ThrowIfCancellationRequested();
                if(part.Length>0){rows=part;historyOffset=start;hasOlder=part.Length==count;}
                // A large fetch can move the commit outside even the extended range.
                if(view.Selected is {} id&&Missing(id))
                {
                    try
                    {
                        int offset=historyOffset;
                        var target=await Task.Run(()=>source.LocateCommit(id,rows,offset,token),token);
                        token.ThrowIfCancellationRequested();
                        rows=target.Items;historyOffset=target.Offset;hasOlder=rows.Length==Repository.HistoryPageSize;
                    }
                    catch(InvalidOperationException) when(!token.IsCancellationRequested)
                    {
                        // A deleted branch or a rebase may have removed the old commit.
                    }
                }
            }
        }
        if(rows!=data.History)data=data with{History=rows};
        var visible=VisibleHistory(rows);
        int top=visible.FindIndex(i=>rows[i].Id==view.Top.Id);
        centerCommit=null;
        selected=Array.FindIndex(rows,r=>r.Id==view.Selected);
        if(view.History.Branch is {} branch&&selected>=0&&
            rows[selected].Labels.Any(l=>l.Reference==Repository.BranchReference(branch,view.History.Remote)))
        {
            locatedBranch=branch;locatedRemote=view.History.Remote;
        }
        restoreHistoryY=top>=0?top*RowHeight+view.Top.Y%RowHeight:0;
        if(view.Selection.Length>1)
        {
            selectedCommits=[..view.Selection];
            selectedCommits.IntersectWith(visible.Select(i=>rows[i].Id));
            if(selectedCommits.Count>0&&(selected<0||!selectedCommits.Contains(rows[selected].Id)))
                selected=visible.First(i=>selectedCommits.Contains(rows[i].Id));
            if(selectedCommits.Count>1)
            {
                historyAnchor=view.Pair.Anchor;reversed=view.Pair.Reversed;
                if(selectedCommits.Count==2)
                {
                    revisionBrowser=cache?.Pair;
                    if(revisionBrowser==null)LoadRevisionPair(view.Pair.File);
                }
                return;
            }
            selectedCommits.Clear();
        }
        if(selected<0)
        {
            if(visible.Count==0||page!="history"&&view.Selected==null)return;
            selected=visible[Math.Max(0,top)];
        }
        var row=rows[selected];
        if(top<0&&visible.BinarySearch(selected)>=0)centerCommit=row.Id;
        if(row.Id==view.Selected)
        {
            (treeDir,treeQuery,treeLimit)=view.Tree;
            if(view.Detail.Tab==0)detailPath=view.Detail.Path;
        }
        if(row.Id!=view.Selected||cache?.Detail==null&&view.Detail.Tab==0)
        {
            ReadSingle(row.Id);
            return;
        }
        var restored=cache?.Detail??await ReadDetail(repo!,row.Id,token);
        token.ThrowIfCancellationRequested();
        details=restored;
        changeLimit=view.Detail.Limit;
        if(view.Detail.Tab==1&&view.Detail.Path is {} path&&details.Files.FirstOrDefault(f=>f.Path==path) is {} file)
        {
            detailVersion=FileVersion.At(row,file);
            var prepared=ActiveSnapshot?.TakePatch(row.Id,file.Path,false);
            var text=cache?.Preview??prepared?.Source??(file.Binary?"二进制文件":await repo!.Patch(row.Id,file,token));
            token.ThrowIfCancellationRequested();
            if(mainDiff.Source!=text)
            {
                var options=DiffSettings;
                prepared??=await Task.Run(()=>options.Parse(file.Path,text,token),token);
                token.ThrowIfCancellationRequested();
                mainDiff.Prepared=prepared;
            }
            preview=text;
            if(preview.Length==0&&!prefs.IgnoreCrAtEol)preview="仅文件属性发生变化";
            detailPath=path;detailTab=1;
        }
        else if(view.Detail.Tab==1)
        {
            detailPath=view.Detail.Path;detailTab=1;
        }
        else if(view.Detail.Tab==2)
        {
            var paths=cache?.Paths??await repo!.Files(row.Id);
            token.ThrowIfCancellationRequested();
            treePaths=paths;
            detailPath=view.Detail.Path;
            var text=cache?.Preview??(detailPath!=null&&paths.Contains(detailPath)?await repo!.PreviewFile(row.Id,detailPath):"");
            token.ThrowIfCancellationRequested();
            preview=text;
            detailTab=2;
        }
        _=WarmNeighbors(row.Id);
    }
}
