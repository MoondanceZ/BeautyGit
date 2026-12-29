#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckDialogLayout(string output,Func<Element,IEnumerable<Element>> walk)
    {
        const string topic="feat/customer-service";
        var path=Path.Combine(output,"Demo");
        if(Directory.Exists(path))throw new IOException("请使用新的弹窗测试目录。");
        var source=await Repository.Init(path);
        async Task<string> Git(params string[] args)=>(await Runner.Run(path,GitInstallation.Executable,args)).Require().Trim();
        await Git("config","commit.gpgsign","false");
        await Git("config","core.hooksPath",Path.Combine(output,"nohooks"));
        await source.SetIdentity("林雨","demo@example.invalid");
        var file=Path.Combine(path,"file.txt");
        File.WriteAllText(file,"Initial\n");
        await Git("add","file.txt");
        await Git("commit","-m","初始化项目");
        await Git("branch",topic,await Git("commit-tree","HEAD^{tree}","-p","HEAD","-m","更新客户服务入口"));
        for(int i=1;i<=6;i++)
        {
            File.AppendAllText(file,$"Line {i}\n");
            await Git("commit","-am",$"调整启动页内容 {i}");
        }
        await Git("remote","add","origin",Path.Combine(output,"local.git"));
        await Git("update-ref","refs/remotes/origin/main","HEAD");
        await Git("update-ref","refs/remotes/origin/topic",topic);
        await Git("branch","--set-upstream-to=origin/main","main");
        File.AppendAllText(file,"Local draft\n");
        prefs.Avatars=prefs.DetailAvatars=false;
        await Open(path,"history");
        StopWorkspaceWatch();
        var commit=new HistoryTarget(data!.History[1],data.Branch,data.Head);
        var remote=data.RemoteByName("origin/topic")!;
        string size="normal";
        long time=Environment.TickCount64;
        Element Find(string name)=>walk(Root!.RootElement).First(e=>e.HasClass(name));
        async Task Idle()
        {
            for(int i=0;i<400&&busy!="";i++)await Task.Delay(30);
            if(busy!=""||error!=null)throw new Exception(title+" "+busy+" "+error);
            for(int i=0;i<2;i++)
            {
                var frame=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Root!.RequestAfterLayout(()=>frame.TrySetResult());
                Invalidate();
                await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        void Tap(string key)
        {
            var point=Find(key).BoundingRect.Center;
            time+=700;
            foreach(var type in new[]{RawPointerEventType.Down,RawPointerEventType.Up})
                Root!.Input.DispatchPointer(new RawPointerEvent(type,PointerType.Mouse,1,point,PointerButtons.Left,
                    type==RawPointerEventType.Down?PointerButtons.Left:PointerButtons.None,KeyModifiers.None,
                    TimeSpan.FromMilliseconds(time+=45),0,0,0,false));
        }
        async Task InspectDialog(string key)
        {
            await Idle();
            var panel=Find("modal");
            var body=Find("modalBody");
            var scroll=body.ScrollController??body.GetScrollContainer();
            var offset=scroll?.MaxOffset??default;
            string label=$"{size}/{key} {title}";
            using var image=Root!.CaptureElementSnapshot(panel,1.25f)!;
            AwAUI.Imaging.PngCodec.Save(image,Path.Combine(output,size+"-"+key+".png"));
            var child=body.Children.First().BoundingRect;
            if(offset.X>0||offset.Y>0||child.Right>body.BoundingRect.Right+1||child.Bottom>body.BoundingRect.Bottom+1||
                panel.BoundingRect.Top<0||panel.BoundingRect.Bottom>HostWindow!.ClientSize.Height+1||
                Find("cancelDialog").BoundingRect.Top<body.BoundingRect.Bottom)
                throw new Exception($"{label} overflow {offset}, content {child}, viewport {body.BoundingRect}");
            foreach(var item in walk(body).Skip(1))
            {
                var area=item.ScrollController??item.GetScrollContainer();
                if(area==null)continue;
                bool longList=item.HasClass("logList")||item.HasClass("replayList")&&key=="interactive-replayReword"&&size=="compact";
                if(area.MaxOffset.X>0||area.MaxOffset.Y>0&&!longList)
                    throw new Exception($"{label} {string.Join('.',item.Classes)} overflow {area.MaxOffset}");
            }
            File.AppendAllText(Path.Combine(output,"dialogs.log"),$"{label} {offset.X:F2} {offset.Y:F2}\n");
        }
        async Task Check(string key,Action show,params string[] steps)
        {
            show();
            await InspectDialog(key);
            foreach(var step in steps)
            {
                Tap(step);
                await InspectDialog(key+"-"+step);
            }
            if(key=="rebase")
            {
                foreach(var type in new[]{RawKeyEventType.Down,RawKeyEventType.Up})
                    Root!.Input.DispatchKey(new RawKeyEvent(type,PhysicalKey.Escape,KeyModifiers.None,false,0,
                        TimeSpan.FromMilliseconds(time+=45)),"Escape");
            }
            else Tap("cancelDialog");
            await Idle();
            if(dialog!=null)throw new Exception("Cancel "+key);
        }
        foreach(bool compact in new[]{false,true})
        {
            size=compact?"compact":"normal";
            HostWindow!.Resize(compact?new Size(1080,660):new Size(1440,900));await Task.Delay(200);
            await Check("merge",()=>PreviewMerge(topic),"mergeFastForward","mergeNoFastForward","mergeEdit","testMerge","mergeSquash","mergeNoCommit");
            await Check("mergePicker",SelectMergeBranch);
            await Check("rebasePicker",ChooseRebaseTarget);
            await Check("rebase",()=>PreviewRebase(topic,false),"rebaseStash");
            await Check("interactive",()=>PreviewRebase(topic,true),"replayReword");
            await Check("delete",()=>ConfirmDeleteLocal(topic),"forceDelete");
            await Check("rename",()=>EditBranch(topic,"rename","重命名分支"));
            await Check("longName",()=>EditBranch("feat/"+new string('a',140),"new","新建分支"));
            await Check("description",()=>DescribeBranch(topic));
            await Check("track",()=>ChooseReference(topic,true));
            await Check("compare",()=>ChooseReference(topic,false));
            await Check("pull",()=>PullDialog(),"pickDestination");
            await Check("push",PushCurrent,"pushForce","pickDestination");
            await Check("remotes",ManageRemotes);
            await Check("editRemote",()=>RemoteEditor("origin"),"separatePush");
            await Check("newRemote",()=>RemoteEditor(null));
            await Check("removeRemote",()=>RemoveRemote("origin"));
            await Check("trackRemote",()=>NewTrackingBranch(remote,null));
            await Check("deleteRemote",()=>DeleteRemote(remote));
            await Check("newBranch",()=>NewAt(commit,false),"switchAfter");
            await Check("newTag",()=>NewAt(commit,true),"annotate");
            await Check("reset",()=>ResetDialog(commit),"resetHard");
            await Check("detach",()=>DetachDialog(commit));
            await Check("cherry",()=>ApplyDialog(commit,CommitAction.CherryPick));
            await Check("revert",()=>ApplyDialog(commit,CommitAction.Revert));
            await Check("stash",()=>StashDialog(),"storeCustom");
            await Check("discard",()=>ReviewFiles(data.Changes,WorkAction.Discard));
            await Check("ignore",()=>AssumeFiles(data.Changes));
            await Check("assumed",ManageAssumed);
            await Check("external",()=>ExternalWork(data.Changes.First(),false,"test"));
            await Check("timeline",()=>FileHistory("file.txt"));
            await Check("blame",()=>BlameView(data.Head!,"file.txt"));
            await Check("commands",ShowCommandLog);
            await Check("project",()=>GroupEditor(null));
            await Check("repo",()=>RepoEditor(repo!.Root));
            await Check("editRepo",()=>RepoEditor(repo!.Root,true));
            await Check("init",()=>LocationDialog(false));
            await Check("clone",()=>LocationDialog(true));
        }
    }
}
#endif
