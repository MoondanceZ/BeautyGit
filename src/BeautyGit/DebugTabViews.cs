#if DEBUG
using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckTabViews(string output,Func<Element,IEnumerable<Element>> walk)
    {
        var log=Path.Combine(output,"views.log");
        File.WriteAllText(log,"");
        void Check(bool ok,string message)
        {
            if(!ok||error!=null)throw new Exception($"{message}: {repo?.Name} {page} #{selected} offset={historyScroll.OffsetY} {error}");
            File.AppendAllText(log,message+"\n");
        }
        Element Find(string name,int index=0)=>walk(Root!.RootElement).Where(e=>e.HasClass(name)).ElementAt(index);
        void Click(string name,int index=0)=>Root!.Input.DispatchClick(Find(name,index));
        async Task Settle()
        {
            for(int i=0;i<300&&(busy!=""||tabRead!=null||readingHistory||singleRequest!=null||stashBrowser is {Ready:false}||revisionBrowser is {Ready:false});i++)
                await Task.Delay(20);
            await Task.Delay(140);
        }
        async Task Switch(int i)
        {
            var target=Find("repoTab",i);
            var watch=Stopwatch.StartNew();
            Root!.Input.DispatchClick(target);
            for(int k=0;k<1000&&(busy!=""||tabRead!=null);k++)await Task.Delay(5);
            var frame=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Root.RequestAfterLayout(()=>frame.TrySetResult());
            Invalidate();
            await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
            long elapsed=watch.ElapsedMilliseconds;
            await Settle();
            Check(IsActiveTab(tabs[i]),$"Tab {i} {elapsed}ms");
        }
        Check(tabs.Count==11&&IsActiveTab(tabs[0]),"Eleven tabs");
        await Settle();
        showTags=true;tagLimit=120;showRemotes=false;Invalidate();await Settle();
        historyScroll.JumpTo(0,historyScroll.MaxOffset.Y);await Task.Delay(500);await Settle();
        Check(data!.History.Length>=150,"Load older history");
        historyScroll.JumpTo(0,94*RowHeight+7);await Settle();
        var revisions=data.History;
        var layout=graph;
        PickCommit(revisions[99].Id,KeyModifiers.None,99);await Settle();
        Click("inspect1");await Settle();Click("deltaRow",3);await Settle();
        panelScrolls["refs"].Scroll.JumpTo(0,180);
        await Settle();
        var y=historyScroll.OffsetY;
        var path=detailPath;var content=preview;
        Check(y>2800&&detailTab==1&&panelScrolls["refs"].Scroll.OffsetY>170,"Selected file inside commit 100");
        await Switch(1);
        Check(!showTags&&showRemotes&&historyFilter==""&&selected==0,"Independent sidebar and history");
        Click("nav",1);await Settle();
        var work=walk(Root!.RootElement).First(e=>e.HasClass("changeItem")&&e.AriaLabel=="Workspace25.cs");
        Root.Input.DispatchClick(work);await Settle();
        panelScrolls["workFiles"].Scroll.JumpTo(0,510);
        mainDiff.ActiveScroll.JumpTo(0,800);await Settle();
        var diff=mainDiff.Patch;
        Check(picked?.Path=="Workspace25.cs"&&mainDiff.ActiveScroll.OffsetY>770,"Workspace diff is scrolled");
        await Switch(2);
        Click("nav",2);await Settle();Click("stashRow",1);await Settle();
        Click("showIndex");await Settle();
        var shelf=selectedStash;var browser=stashBrowser;
        Check(shelf!=null&&stashIndex&&browser?.Ready==true,"Stash index preview ready");
        for(int i=3;i<tabs.Count;i++)await Switch(i);
        Check(snapshots.Count==tabs.Count,"All 11 recently used snapshots retained");
        var saved=snapshots.First(t=>t.Source.Root==tabs[0]);
        Check(saved.MetadataVersion==saved.Watch.MetadataVersion&&saved.Watch.CoversRepository,
            $"Watch {saved.MetadataVersion}/{saved.Watch.MetadataVersion}, worktree {saved.FileVersion}/{saved.Watch.Version}");
        await Switch(0);
        Check(ReferenceEquals(graph,layout),"Reused cached graph layout");
        Check(page=="history"&&data!.History==revisions&&selected==99&&Math.Abs(historyScroll.OffsetY-y)<2,
            "Deep history range and exact scroll position");
        Check(showTags&&!showRemotes&&Math.Abs(panelScrolls["refs"].Scroll.OffsetY-180)<2,"Branch tree scroll and expansion");
        Check(detailTab==1&&detailPath==path&&preview==content,"History diff and file");
        await Switch(1);
        Check(page=="work"&&picked?.Path=="Workspace25.cs"&&mainDiff.Patch==diff,"Workspace file and parsed patch reused");
        Check(Math.Abs(mainDiff.ActiveScroll.OffsetY-800)<2&&Math.Abs(panelScrolls["workFiles"].Scroll.OffsetY-510)<2,
            $"Workspace scrolls {mainDiff.ActiveScroll.OffsetY} / {panelScrolls["workFiles"].Scroll.OffsetY}");
        await Switch(2);
        Check(page=="stash"&&selectedStash?.Id==shelf!.Id&&stashIndex&&stashBrowser==browser,"Stash, preview and mode");
        await Switch(0);
        PickCommit(revisions[100].Id,KeyModifiers.Control);await Settle();
        var pair=revisionBrowser;
        Check(pair?.Ready==true,"Two commits ready");
        await Switch(1);await Switch(0);
        Check(selectedCommits.Count==2&&revisionBrowser==pair&&Math.Abs(historyScroll.OffsetY-y)<2,"Comparison restored");
        PickCommit(revisions[99].Id,KeyModifiers.None);await Settle();
        historyFilter="revision 5";FilterRefs("v1.0.3");Invalidate();await Settle();
        await Switch(1);await Switch(0);
        Check(historyFilter=="revision 5"&&refQuery=="v1.0.3"&&selected==99,"Search state restored");
        historyFilter="";FilterRefs("");Invalidate();await Settle();
        Home();await Settle();await Switch(0);
        Check(selected==99&&data!.History[selected].Id==revisions[99].Id,"Position after visiting home");
        await Switch(1);
        EvictSnapshot(tabs[0]);
        await Switch(0);
        Check(selected>=0&&data!.History[selected].Id==revisions[99].Id,"Lightweight position survives eviction");

        if(Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_EXTERNAL")!="1")return;
        async Task WaitForEdit(string id)
        {
            Check(true,"Waiting for "+id);
            var signal=Path.Combine(output,id+".done");
            for(int i=0;i<200&&!File.Exists(signal);i++)await Task.Delay(50);
            await Task.Delay(260);
            Check(File.Exists(signal),"Fixture edit "+id);
        }
        historyScroll.JumpTo(0,94*RowHeight+7);
        await Settle();
        await WaitForEdit("edit-work");
        await Switch(1);
        Check(picked?.Path=="Workspace25.cs"&&patch.Contains("// external edit"),"Updated diff for unchanged filename");
        Check(Math.Abs(mainDiff.ActiveScroll.OffsetY-800)<2,"Updated diff preserves scroll position");
        await WaitForEdit("add-commit");
        await Switch(0);
        Check(selected==100&&data!.History[selected].Id==revisions[99].Id&&Math.Abs(historyScroll.OffsetY-y-RowHeight)<2,
            "New commit preserves selected hash and top row");

        await Refresh();
        var edge=data!.History[Repository.HistoryPageSize-1];
        historyFilter=edge.Id;
        PickCommit(edge.Id,KeyModifiers.None);
        await Settle();
        Check(data.History.Length==Repository.HistoryPageSize&&selected==Repository.HistoryPageSize-1,"Selected last commit on first page");
        await Switch(1);
        await WaitForEdit("push-edge");
        await Switch(0);
        Check(selected==Repository.HistoryPageSize&&data.History[selected].Id==edge.Id&&historyFilter==edge.Id,
            "Selected commit pushed to the next page");
    }
}
#endif
