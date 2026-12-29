#if DEBUG
using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckRefreshPerformance(string output,Func<int,Task> select,Func<Func<bool>,Task> wait,
        Action<bool,string> check,Func<Element,IEnumerable<Element>> walk,Func<string,Task> capture)
    {
        if(tabs.Count!=11||!File.Exists(Path.Combine(output,"performance-fixture"))||
            tabs.Where((path,i)=>!Projects.Paths.Equals(path,Path.Combine(output,"Tab"+(i+1)))).Any())
            throw new InvalidOperationException("Use the isolated performance fixture.");
        Element Find(string css,int index=0)=>walk(Root!.RootElement).Where(e=>e.HasClass(css)).ElementAt(index);
        TabSnapshot Tab(int index)=>snapshots.Single(t=>Projects.Paths.Equals(t.Source.Root,tabs[index]));
        async Task Git(int i,params string[] args)=>(await Runner.Run(tabs[i],GitInstallation.Executable,args)).Require();
        async Task Frame()
        {
            var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Root!.RequestAfterLayout(()=>done.TrySetResult());
            Invalidate();
            await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        async Task<long> MeasureFrame(Action action,Func<bool> rendered)
        {
            // Capture the matching layout itself. A polling delay followed
            // by an extra frame can inflate short operations by 20–40 ms.
            var clock=new Stopwatch();
            var done=new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Layout(UIRoot root)
            {
                if(rendered())done.TrySetResult(clock.ElapsedMilliseconds);
            }
            Root!.LayoutCompleted+=Layout;
            try
            {
                clock.Start();
                action();
                return await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally{Root.LayoutCompleted-=Layout;}
        }

        var a=Tab(1);
        using(var stop=new CancellationTokenSource())
        {
            var first=a.Read(this,ReadScope.Workspace,stop.Token);
            var second=a.Read(this,ReadScope.Workspace,lifetime.Token);
            stop.Cancel();
            try{await first;}catch(OperationCanceledException){}
            check((await second).Status!=null&&performance.Shared==1,"Two waiters share one status read and cancel independently");
        }
        await Git(1,"branch","perf/ref","HEAD");
        await wait(()=>a.Watch.MetadataVersion!=a.MetadataVersion||a.State.LocalRefs.ContainsKey("perf/ref"));
        await select(1);
        await wait(()=>data!.LocalRefs.ContainsKey("perf/ref")&&!a.VerifyingRefs);
        check(ActiveSnapshot==a&&data!.History[0].Labels.Any(l=>l.Name=="perf/ref"),"Ref-only switch retains the snapshot and refreshes labels");
        var id=ViewedCommit;
        var oldGraph=graph;
        await Git(1,"commit","-q","--allow-empty","-m","external");
        await wait(()=>data!.History[0].Subject=="external");
        await Frame();
        check(ViewedCommit==id&&selected==1&&ReferenceEquals(oldGraph[1],graph[2]),"New head preserves selection and graph tail");
        var b=Tab(2);
        await Git(2,"branch","perf/idle","HEAD");
        await wait(()=>b.State.LocalRefs.ContainsKey("perf/idle"));
        check(ActiveSnapshot==a&&Tab(2)==b,"Inactive ref updates before the next click");
        await select(2);
        check(data!.LocalRefs.ContainsKey("perf/idle"),"Tab opens with the new reference");
        await select(1);

        // Simulate a released view with a bookmark well away from HEAD.
        var saved=data!.History[3];
        PickCommit(saved.Id,KeyModifiers.None,3);
        await wait(()=>details!=null&&singleRequest==null);
        InspectTab(1,saved,details!);
        await wait(()=>previewRead==null&&detailTab==1);
        await select(2);
        tabViews[a.Source.Root].Content=null;
        a.ReleaseDetails();
        await WarmSelection(a);
        check(a.Details.Has(saved.Id)&&a.WarmPatch?.Commit==saved.Id,"Preload targets the selected commit and file");
        await select(1);
        check(ViewedCommit==saved.Id&&detailPath=="Test.cs"&&a.WarmPatch==null,"Restored cached patch at the saved commit");

        Root!.Input.DispatchClick(Find("nav",1));
        await wait(()=>InWork&&!checkWorkspace);
        var file=Path.Combine(tabs[1],"Test.cs");
        var changeMs=await MeasureFrame(()=>File.AppendAllText(file,"// changed once\n"),
            ()=>patch.Contains("changed once")&&mainDiff.Source==patch&&mainDiff.Layout!=null);
        check(picked?.Path=="Test.cs",$"Selected file change to rendered diff {changeMs}ms");
        int skipped=performance.Skipped;
        var original=mainDiff.Patch;
        File.WriteAllText(Path.Combine(tabs[1],"Other.cs"),"// independent\n");
        await wait(()=>data!.Changes.Length==2);
        check(performance.Skipped>skipped&&original==mainDiff.Patch,"Unrelated save updates the list without reading the selected diff");
        File.AppendAllText(file,"// same status\n");
        await wait(()=>patch.Contains("same status"));
        check(data!.Changes.Length==2,"Same modified status shows new contents");
        await select(2);
        File.AppendAllText(file,"// inactive edit\n");
        await wait(()=>a.WarmPatch?.Prepared.Source.Contains("inactive edit")==true);
        await select(1);
        check(InWork&&patch.Contains("inactive edit")&&a.WarmPatch==null,"Inactive workspace prepares selected diff before click");

        var large=Path.Combine(tabs[1],"Large.cs");
        File.WriteAllLines(large,Enumerable.Range(0,12000).Select(i=>"// source line "+i));
        await wait(()=>data!.Changes.Length==3);
        await Frame();
        Element Large()=>walk(Root!.RootElement).First(e=>e.HasClass("changeItem")&&e.AriaLabel=="Large.cs");
        Root!.Input.DispatchClick(Large());
        await select(0);
        check(!InWork&&previewRead==null,"Leaving a pending large diff cancels its selection");
        await select(1);
        var target=Large();
        var diffMs=await MeasureFrame(()=>Root!.Input.DispatchClick(target),
            ()=>previewRead==null&&picked?.Path=="Large.cs"&&mainDiff.Layout?.Path=="Large.cs");
        check(mainDiff.Layout is {Virtual:true,Rows.Count:>12000}&&mainDiff.Layout.End<300,
            $"12000-line diff first viewport {diffMs}ms");
        await select(0);
        await select(1);
        check(mainDiff.Layout is {Virtual:true}&&picked?.Path=="Large.cs","Warm file selection restored");
        foreach(var small in new[]{false,true})
        {
            if(small){HostWindow!.Resize(new Size(1080,660));await Task.Delay(300);}
            Root!.Input.DispatchClick(Find("openCommandLog"));await Frame();
            var button=Find("perfToggle");
            void Key(PhysicalKey key)
            {
                foreach(var type in new[]{RawKeyEventType.Down,RawKeyEventType.Up})
                    Root!.Input.DispatchKey(new RawKeyEvent(type,key,KeyModifiers.None,false,0,
                        TimeSpan.FromMilliseconds(Environment.TickCount64)),key.ToString());
            }
            if(small){button.Focus();Key(PhysicalKey.Enter);}else Root.Input.DispatchClick(button);
            await Frame();
            check(Find("perfRow").BoundingRect.Height>0&&Find("commandDialog").BoundingRect.Bottom<=HostWindow!.ClientSize.Height,
                small?"Compact keyboard performance panel":"Regular mouse performance panel");
            await capture(small?"compact":"regular");
            Key(PhysicalKey.Escape);await Frame();
            check(dialog==null,"Escape returns to the same tab");
        }
    }
}
#endif
