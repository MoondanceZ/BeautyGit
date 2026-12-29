#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    Action<string>? testErrorCopy;

    async Task CheckWorkspaceFlow(string output,Func<string,int,Task> click,Func<string,Task> capture,
        Func<Element,IEnumerable<Element>> walk)
    {
        string log=Path.Combine(output,"next.log");
        void Check(bool ok,string name)
        {
            if(!ok)throw new Exception($"{name} / {page} / {title} / {error} / {toast?.Message}");
            File.AppendAllText(log,name+"\n");
        }
        Element[] All(string cls)=>walk(Root!.RootElement).Where(x=>x.HasClass(cls)).ToArray();
        Element Find(string cls,int n=0)=>All(cls).ElementAtOrDefault(n)??throw new Exception($"Missing {cls}[{n}] / {title} / {page}");
        async Task Wait(Func<bool> ready)
        {
            for(int i=0;i<240&&!ready();i++)await Task.Delay(40);
            if(!ready())throw new Exception($"Timeout {page} / {title} / {busy} / {error} / {toast?.Message}");
            await Task.Delay(140);
        }
        Task Idle()=>Wait(()=>tabRead==null&&busy==""&&previewRead==null&&historySearch==null&&branchLookup==null&&singleRequest==null);
        async Task Key(PhysicalKey key,KeyModifiers mods=KeyModifiers.None)
        {
            foreach(var type in new[]{RawKeyEventType.Down,RawKeyEventType.Up})
                Root!.Input.DispatchKey(new RawKeyEvent(type,key,mods,false,0,TimeSpan.FromMilliseconds(Environment.TickCount64)),
                    key.ToString().Replace("Key",""));
            await Idle();
        }
        long clock=Environment.TickCount64;
        async Task Mouse(Element target,PointerButtons button=PointerButtons.Left,KeyModifiers mods=KeyModifiers.None)
        {
            var point=target.BoundingRect.Center;
            clock+=650;
            foreach(var type in new[]{RawPointerEventType.Move,RawPointerEventType.Down,RawPointerEventType.Up})
                Root!.Input.DispatchPointer(new RawPointerEvent(type,PointerType.Mouse,1,point,
                    type==RawPointerEventType.Move?PointerButtons.None:button,type==RawPointerEventType.Down?button:PointerButtons.None,
                    mods,TimeSpan.FromMilliseconds(clock+=24),0,0,0,false));
            await Idle();
        }
        async Task<Repository> NewRepo(string name)
        {
            var path=Path.Combine(output,name);
            if(Directory.Exists(path))throw new Exception("Use a fresh isolated test directory");
            var source=await Repository.Init(path);
            await source.SetIdentity("BeautyGit Tests","workspace@example.invalid");
            File.WriteAllText(source.WorkPath("Example.cs"),"// before\nclass A {}\n");
            await source.Stage(null);await source.Commit("first marker");
            return source;
        }
        prefs.Avatars=prefs.DetailAvatars=false;
        prefs.HideProjects=true;
        var first=await NewRepo("Library");
        var source=await NewRepo("App");
        var imports=new System.Text.StringBuilder();
        for(int i=0;i<90;i++)
            imports.Append($"commit refs/heads/main\ncommitter Local <test@example.invalid> {1800000000+i} +0000\ndata 6\nrev {i:D2}\n"+(i==0?"from refs/heads/main^0\n":"")+"\n");
        (await Runner.Run(source.Root,"git",["fast-import","--quiet"],imports.ToString())).Require();
        string sample=source.WorkPath("Example.cs");
        var lines=Enumerable.Range(1,20000).Select(i=>i%200==0?$"// find-me-{i}":$"int item{i} = {i};");
        File.WriteAllText(sample,string.Join("\n",lines)+"\n");
        File.WriteAllText(source.WorkPath("Small.cs"),"class Small {}\n");
        await Open(first.Root);await Idle();
        await Open(source.Root);await Idle();
        Check(tabs.Count==2&&All("tabDirty").Length==1,"tab state and dirty marker");
        File.WriteAllText(first.WorkPath("new.cs"),"class Inactive {}");
        await Wait(()=>All("tabDirty").Length==2);
        Check(IsActiveTab(source.Root),"inactive tab notices external edits");
        await Mouse(Find("commitRow",2));var a=ViewedCommit;
        await Mouse(Find("commitRow",5));var b=ViewedCommit;
        await Mouse(Find("commitRow",3),PointerButtons.X1);
        Check(ViewedCommit==a&&a!=b,"back button");
        await Mouse(Find("commitRow",3),PointerButtons.X2);
        Check(ViewedCommit==b,"forward button");
        await Key(PhysicalKey.F5);
        Check(ViewedCommit==b,"refresh retains selected commit");
        await Mouse(Find("commitRow",7),mods:KeyModifiers.Control);
        var pair=selectedCommits.ToArray();
        await Key(PhysicalKey.F5);
        Check(pair.Length==2&&selectedCommits.SetEquals(pair),"refresh retains pair comparison");
        await Mouse(Find("commitRow",5));
        await Key(PhysicalKey.KeyP,KeyModifiers.Control);
        Root!.Input.DispatchTextInput("Library");await Task.Delay(220);
        Check(All("quickItem").Length==1,"Ctrl+P filters repositories");
        await capture("quick");
        await Key(PhysicalKey.Escape);
        Check(dialog==null&&IsActiveTab(source.Root),"quick picker cancel");
        await Key(PhysicalKey.Tab,KeyModifiers.Control);
        Check(IsActiveTab(first.Root),"Ctrl+Tab switches to previous repository");
        await Key(PhysicalKey.Tab,KeyModifiers.Control|KeyModifiers.Shift);
        Check(IsActiveTab(source.Root),"reverse MRU");
        FilterHistory("first marker");await Idle();
        Check(HistoryRows.Length==1&&All("commitRow").Length==1,"full repository search");
        await Mouse(Find("commitRow"));var older=ViewedCommit;
        FilterHistory("");await Idle();
        Check(older!=null&&ViewedCommit==older&&historyOffset>0,"search back to graph");
        await click("nav",1);await Wait(()=>picked!=null);
        Root.Input.DispatchClick(Find("changeItem",0));
        Root.Input.DispatchClick(Find("changeItem",1));
        await Idle();
        Check(picked?.Name=="Small.cs"&&busy=="","superseded diff ignored");
        await Mouse(Find("changeItem"));
        Check(mainDiff.Layout is {Virtual:true}&&All("codePair").Length<220,"bounded 20k row diff");
        await Mouse(Find("selectableLine",0));
        Check(mainDiff.Selected.Count==1,"pick line");
        await Key(PhysicalKey.Escape);
        Check(mainDiff.Selected.Count==0,"cancel line selection");
        await Mouse(Find("selectableLine",0));await Mouse(Find("selectableLine",6),mods:KeyModifiers.Shift);
        Check(mainDiff.Selected.Count==3,"range selection");
        await capture("stage-lines");
        await click("stageLines",0);
        Check(data!.Changes.Any(c=>c.Staged)&&data.Changes.Any(c=>c.Unstaged),"stage selected lines");
        await Key(PhysicalKey.KeyF,KeyModifiers.Control);
        Root.Input.DispatchTextInput("find-me-");await Task.Delay(300);
        Check(mainDiff.Hits.Count==100,"code search count");
        await Key(PhysicalKey.Enter,KeyModifiers.Shift);
        Check(mainDiff.MatchAt==99&&mainDiff.ActiveScroll.OffsetY>300000&&All("codePair").Length<220,"find wraps to last match");
        await capture("find-large");
        await Key(PhysicalKey.Escape);
        await click("parallelMode",0);await click("fullMode",0);
        await Key(PhysicalKey.KeyF,KeyModifiers.Control);
        Check(mainDiff.Full!=null&&mainDiff.FindOpen&&mainDiff.Hits.Count==100,"full file search");
        await Key(PhysicalKey.Escape);await click("inlineMode",0);
        await click("parallelMode",0);
        await Key(PhysicalKey.KeyF,KeyModifiers.Control);
        Check(mainDiff.Hits.Count==100&&mainDiff.Layout?.Split==true,"parallel view search");
        await Key(PhysicalKey.Escape);await click("inlineMode",0);
        commit="原有草稿";
        await OfferDraft(data!,"AI 新草稿",lifetime.Token);await Idle();
        await Key(PhysicalKey.Escape);
        Check(commit=="原有草稿"&&dialog==null,"AI preview cancel");
        HostWindow!.Resize(new Size(1080,660));await Task.Delay(350);
        await OfferDraft(data!,"AI 新草稿",lifetime.Token);await Idle();
        await capture("ai-preview");
        await Mouse(Find("applyDialog"));
        Check(commit=="AI 新草稿","AI preview accept");
        LinkedList(false);await Idle();await capture("worktrees");
        await Mouse(Find("addTree"));await Key(PhysicalKey.Escape);
        Check(title.StartsWith("工作树"),"cancel creation returns to worktrees");
        await Key(PhysicalKey.Escape);
        LinkedList(true);await Idle();await Mouse(Find("addModule"));
        await Key(PhysicalKey.Escape);
        Check(title.StartsWith("子模块"),"cancel submodule returns to list");
        await Key(PhysicalKey.Escape);await click("nav",0);
        (await Runner.Run(source.Root,"git",["switch","-c","feature/external"])).Require();
        await Wait(()=>data!.Branch=="feature/external");
        Check(page=="history","external checkout refreshes history");
        await Key(PhysicalKey.KeyP,KeyModifiers.Control);await Task.Delay(200);
        await capture("quick-compact");await Key(PhysicalKey.ArrowDown);await Key(PhysicalKey.Enter);
        Check(IsActiveTab(first.Root),"quick picker keyboard selection");
        foreach(var item in toasts.ToArray())RemoveToast(item);
        for(int i=0;i<4;i++)Notify(ToastKind.Success,"已完成 "+(i+1));
        await Idle();
        NotifyError("模拟错误\n详细信息");await Idle();
        Check(toasts.Count==5&&toasts.Take(4).Any(t=>t.Kind==ToastKind.Error&&t.Repository==first.Root)&&toasts[4].Timer==null,
            "error priority and repository name");
        await capture("stack-priority");
        string? copied=null;
        testErrorCopy=value=>copied=value;
        try{await Mouse(Find("toastError"),PointerButtons.Right);}
        finally{testErrorCopy=null;}
        Check(copied=="模拟错误\n详细信息","right-click copies complete error text");
        await Mouse(Find("closeToast"));await Idle();
        Check(All("toast").Length==4&&toasts[0].Shift<1,"stack settles");
        await capture("compact");
    }
}
#endif
