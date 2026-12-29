#if DEBUG
using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckWarmTabs(string output,string step,Func<Element,IEnumerable<Element>> walk,Func<string,Task> capture)
    {
        var log=Path.Combine(output,step+".log");
        File.WriteAllText(log,"");
        void Check(bool ok,string text)
        {
            if(!ok||error!=null)throw new Exception($"{text} {error} {busy}");
            File.AppendAllText(log,text+"\n");
        }
        Element? Find(string cls,int index=0)=>walk(Root!.RootElement).Where(e=>e.HasClass(cls)).ElementAtOrDefault(index);
        async Task Switch(int i)
        {
            var target=Find("repoTab",i)!;
            var clock=Stopwatch.StartNew();
            Root!.Input.DispatchClick(target);
            if(step is "click" or "queue"&&busy!="")
                Check(Projects.Paths.Equals(openingTab,tabs[i]),"Pending indicator belongs to clicked tab");
            while(busy!=""&&clock.ElapsedMilliseconds<10000)await Task.Delay(4);
            var frame=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Root.RequestAfterLayout(()=>frame.TrySetResult());
            Invalidate();
            await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var elapsed=clock.ElapsedMilliseconds;
            Check(IsActiveTab(tabs[i])&&data!.History.Length>=1&&openingTab==null&&Find("openingTab")==null,$"Tab {i} {elapsed}ms");
            await Task.Delay(180);
        }
        async Task WaitFor(Func<bool> ready)
        {
            for(int i=0;i<1000&&!ready();i++)await Task.Delay(20);
            if(!ready())throw new TimeoutException($"Only {snapshots.Count} of {tabs.Count} loaded. {busy} {error}");
        }
        await WaitFor(()=>busy==""&&!restoringTabs&&preloading!=null);
        var first=preloading!;
        var active=repo;
        Check(snapshots.Count<tabs.Count&&busy=="","Foreground usable before queue completes");
        if(step=="close")
        {
            CloseTab(first.Path);
            await WaitFor(()=>preloading==null);
            Check(repo==active&&!tabs.Contains(first.Path)&&snapshots.Count==tabs.Count&&
                snapshots.All(t=>t.Source.Root!=first.Path),"Closed tab is never resurrected");
            return;
        }
        if(step is "click" or "queue")
        {
            int target=step=="click"?tabs.IndexOf(first.Path):tabs.Count-1;
            await Switch(target);
            var current=repo;
            if(step=="queue")Check(snapshots.Count<tabs.Count,"Foreground bypasses remaining queue");
            await WaitFor(()=>preloading==null);
            Check(repo==current&&snapshots.Count==tabs.Count&&
                snapshots.Select(t=>t.Source.Root).Distinct(Projects.Paths).Count()==tabs.Count,"Background preserves activation and exactly one watcher per tab");
            if(step=="click")
            {
                bool duplicate;
                lock(commands)duplicate=commands.Any(c=>Projects.Paths.Equals(c.Root,first.Path)&&c.Name=="for-each-ref");
                Check(!duplicate,"Concurrent click shared the pending Git read");
            }
            return;
        }
        if(step=="bad")
        {
            await WaitFor(()=>preloading==null);
            Check(snapshots.Count==tabs.Count-1&&active==repo,"Unreadable tab isolated");
            return;
        }
        await WaitFor(()=>preloading==null&&snapshots.Count==tabs.Count);
        if(step=="many")
        {
            Check(tabs.Count>16&&home&&repo==null,"Restored home and preloaded all open repositories");
            await Switch(tabs.Count-1);
            CloseTab(tabs[^1],CloseScope.Others);
            Check(snapshots.Count==1&&IsActiveTab(tabs[0]),"Closed tabs release their watchers");
            return;
        }
        await Task.Delay(400);
        if(step=="loading")
        {
            foreach(bool danger in new[]{true,false})
            {
                if(!danger){HostWindow!.Resize(new Size(1080,660));await Task.Delay(260);}
                var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                int calls=0;
                Show(danger?"丢弃未暂存的更改":"新建分支",
                    ()=>Box("form",T(danger?"将跟踪文件恢复到暂存区版本。已暂存的内容会保留。":"从 main 创建分支。","wrap"),
                        Box("line",Icon(L.FileCode),T(danger?"Program.cs":"feature/preview"))),
                    danger?"确认丢弃":"创建",async()=>{
                        calls++;
                        await gate.Task;
                        if(danger)throw new InvalidOperationException("测试错误，请重试。");
                    });
                await Task.Delay(220);
                var btn=Find("applyDialog")!;
                var box=btn.BoundingRect;
                var modal=Find("modal")!.BoundingRect;
                var cancel=Find("cancelDialog")!.BoundingRect;
                void Key(string key,PhysicalKey physical)
                {
                    foreach(var type in new[]{RawKeyEventType.Down,RawKeyEventType.Up})
                        Root!.Input.DispatchKey(new RawKeyEvent(type,physical,KeyModifiers.None,false,0,
                            TimeSpan.FromMilliseconds(Environment.TickCount64)),key);
                }
                if(danger)Root!.Input.DispatchClick(btn);
                else {btn.Focus();Key("Enter",PhysicalKey.Enter);}
                await Task.Delay(140);
                Check(Find("blockedAction")?.AriaLabel==(danger?"正在丢弃":"正在创建"),"Action-specific loading label");
                Check(Find("actionSpinner")!=null&&Find("blockedAction")?.BoundingRect==box&&
                    Find("modal")?.BoundingRect==modal&&Find("cancelDialog")?.BoundingRect==cancel,"Stable pending button and modal");
                Root!.Input.DispatchClick(Find("blockedAction")!);
                Key("Enter",PhysicalKey.Enter);Key("Escape",PhysicalKey.Escape);
                Check(calls==1&&dialog!=null,"Repeated input ignored");
                await capture(danger?"pending-discard":"pending-create");
                if(danger)await capture("pending-next");
                gate.SetResult();await Task.Delay(250);
                if(danger)
                {
                    if(error==null||Find("applyDialog")?.BoundingRect!=box||Find("actionSpinner")!=null)
                        throw new Exception("Failed action not re-enabled");
                    Find("applyDialog")!.Focus();
                    Key("Escape",PhysicalKey.Escape);await Task.Delay(180);
                }
                Check(busy==""&&dialog==null&&Find("actionSpinner")==null,"Spinner released on completion or failure");
            }
            return;
        }
        Check(busy==""&&tabs.Count==11&&IsActiveTab(tabs[0])&&snapshots.Count==11,$"Initial {snapshots.Count} snapshots");
        for(int i=1;i<tabs.Count;i++)await Switch(i);
        await Switch(0);
        Check(snapshots.Count==11,"All 11 tabs cached");
        if(step!="after")return;
        var other=snapshots.Single(t=>Projects.Paths.Equals(t.Source.Root,tabs[1]));
        if(!Projects.Paths.Equals(Path.GetDirectoryName(other.Source.Root),output))throw new Exception("Unexpected test path");
        var name=Guid.NewGuid().ToString("N")+".cs";
        using(var marker=new FileStream(Path.Combine(other.Source.Root,name),FileMode.CreateNew,FileAccess.Write,
            FileShare.ReadWrite,1,FileOptions.DeleteOnClose))
        {
            await WaitFor(()=>other.Watch.Version!=other.FileVersion);
            await Switch(1);
            Check(ActiveSnapshot==other,"An editor save reuses the commit graph");
            await WaitFor(()=>data!.Changes.Any(c=>c.Path==name));
            Check(summaries[tabs[1]].Changes==1,"Background status sees external changes");
        }
        await WaitFor(()=>data!.Changes.Length==0);
        Check(summaries[tabs[1]].Changes==0,"Workspace badge reconciles after removing edit");
    }
}
#endif
