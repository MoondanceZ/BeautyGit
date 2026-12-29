using System.Globalization;

namespace BeautyGit;

public sealed partial class MainPage
{
    CommitDetail? details;
    int detailTab;
    bool expanded;
    string? detailPath;
    FileVersion? detailVersion;
    string preview="",treeDir="",treeQuery="";
    string[]? treePaths;
    int treeLimit=150,changeLimit=24;
    void ClearInspector()
    {
        ResetSelection();
        selected=-1;details=null;detailTab=0;detailPath=null;detailVersion=null;preview=treeDir=treeQuery="";
        treePaths=null;treeLimit=150;
        changeLimit=Math.Max(24,(int)((HostWindow?.ClientSize.Height??900)*.73/29)+6);
    }
    static int Hue(string key)=>key.Aggregate(0,(a,c)=>(a*31+c)%Colors.Length);
    static Node Avatar(Revision r,int size)
    {
        var initial=StringInfo.GetNextTextElement(r.Author.Trim()).ToUpperInvariant();
        return Box("avatar hue"+Hue(r.Mail.Length==0?r.Author:r.Mail)+(size>22?" largeAvatar":""),
            T(initial.Length==0?"?":initial,"medium"));
    }
    // Use the same fonts as the view. Code-unit counts cannot predict how much
    // space a mixture of Latin, CJK and punctuation will need.
    int TextWidth(string text,int size=13,int weight=400)
    {
        var style=new AwAUI.Text.ParagraphStyle{
            WhiteSpace=AwAUI.Text.WhiteSpace.Pre,
            TextStyle=new AwAUI.Text.TextStyle{
                FontFamilies=["Segoe UI","Microsoft YaHei UI"],
                FontSize=size,FontWeight=new AwAUI.Graphics.Text.FontWeight(weight)}};
        return (int)Math.Ceiling(Root!.TextEngine!.CreateLayout(text,style,float.PositiveInfinity).MaxIntrinsicWidth);
    }

    Node CurrentBranchName(string name,string? hint=null)
    {
        int width=HostWindow!.ClientSize.Width<=1250?135:163;
        if(data is {} s)
        {
            if(s.Ahead>0)width-=TextWidth("↑"+s.Ahead,14)+9;
            if(s.Behind>0)width-=TextWidth("↓"+s.Behind,14)+9;
        }
        if(TextWidth(name,14,600)<=width)
            return Box("grow currentName",Hint(hint??name,T(name,"strong grow")));

        // Wrap at word boundaries and fit complete lines into the fixed-height toolbar.
        var style=new AwAUI.Text.ParagraphStyle{
            WhiteSpace=AwAUI.Text.WhiteSpace.PreWrap,OverflowWrap=AwAUI.Text.OverflowWrap.Anywhere,
            TextWrapStyle=AwAUI.Text.TextWrapStyle.Balance,
            TextStyle=new AwAUI.Text.TextStyle{
                FontFamilies=["Segoe UI","Microsoft YaHei UI"],FontSize=12,FontWeight=new AwAUI.Graphics.Text.FontWeight(600)}};
        var layout=Root!.TextEngine!.CreateLayout(name,style,Math.Max(30,width));
        var label=Box("column grow");
        for(int i=0;i<Math.Min(3,layout.LineCount);i++)
        {
            var line=layout.GetLine(i);
            int end=i==2?name.Length:line.EndOffset;
            label.Children.Add(T(name[line.StartOffset..end],"strong branchPart"));
        }
        return Box("grow currentName",Hint(hint??name,label));
    }

    Node Subject(Revision r,bool active,int laneHue,int graphWidth)
    {
        var row=Box("line grow subject");
        var labels=r.Labels.OrderByDescending(label=>
            active&&label.Reference==locatedReference?4:label.Current?3:label.Tag?0:label.Remote?1:2).ToArray();
        // Leave a readable start of the subject beside the refs, including at minimum window size.
        int window=(int)HostWindow!.ClientSize.Width;
        bool narrow=window<=1250;
        int content=window-(narrow?196:224)-(RailVisible?(narrow?266:302):0);
        int available=content-graphWidth-(narrow?282:384);
        int budget=Math.Max(80,available-Math.Clamp(available/4,76,165));
        int shown=0;
        foreach(var value in labels)
        {
            int hue=value.Tag?2:laneHue;
            var icon=value.Reference=="HEAD"?DetachIcon:value.Tag?L.Tag:value.Current?L.Check:value.Remote?L.Cloud:Graphic("branch");
            int needed=TextWidth(value.Name,12,value.Current?600:500)+34;
            int limit=budget-(shown+1<labels.Length?30:0);
            if(shown>0&&needed>limit)break;
            if(shown==0&&needed>limit)limit+=Math.Min(24,Math.Max(0,available-budget-56));
            var pill=Box("line refPill hue"+hue+(value.Current?" headBadge":""),Icon(icon,12),
                T(value.Name,value.Current?"strong":"medium"));
            pill.AriaLabel=value.Name;
            if(value.Remote&&data!.RemoteByName(value.Name) is {} remote)
                AttachBranchMenu(pill,new(value.Name,remote));
            else if(value.Reference.StartsWith("refs/heads/",StringComparison.Ordinal)&&data!.LocalRefs.ContainsKey(value.Name))
                AttachBranchMenu(pill,new(value.Name));
            if(needed>limit)pill.Style=$"max-width:{Math.Max(68,limit)}px;";
            row.Children.Add(Hint(value.Display,pill));
            budget-=needed;
            shown++;
        }
        if(labels.Length>shown)row.Children.Add(Hint(string.Join("\n",labels.Skip(shown).Select(x=>x.Display)),
            T("+"+(labels.Length-shown),"tiny muted")));
        int prefix=r.Subject.IndexOfAny([':','：']);
        if(prefix>0&&prefix<24&&!active)
        {
            row.Children.Add(T(r.Subject[..(prefix+1)],"strong prefix"));
            row.Children.Add(T(r.Subject[(prefix+1)..].TrimStart(),"grow"));
        }
        else row.Children.Add(T(r.Subject,"grow"+(active?" strong":"")));
        return row;
    }
    Node CopyButton(string text,string label)=>Tool(L.Copy,label,()=>Run(label,async()=>{
        notice=await Platform.Clipboard.SetTextAsync(text)?"已复制到剪贴板":"剪贴板不可用";
    }));
    static readonly Dictionary<string,string> FileIcons=new();
    static Node FileIcon(string path)
    {
        string key=Path.GetExtension(path).ToLowerInvariant();
        if(key.Length==0||key.Length>12)return Icon(L.File,14,"muted");
        if(!FileIcons.TryGetValue(key,out var id))
        {
            id=TechnologyDetector.Analyze(["file"+key]).Icon;
            if(FileIcons.Count<500)FileIcons[key]=id;
        }
        return id=="repo"?Icon(L.FileText,14,"muted"):Logo(id,14);
    }

    void SelectDelta(Revision r,FileDelta f)=>Run("读取文件变更",async()=>{
        var text=f.Binary?"二进制文件":await repo!.Patch(r.Id,f);
        detailVersion=FileVersion.At(r,f);
        detailTab=1;detailPath=f.Path;preview=text.Length==0&&!prefs.IgnoreCrAtEol?"仅文件属性发生变化":text;
    });
    void InspectTab(int tab,Revision r,CommitDetail detail)
    {
        if(detailTab==tab)return;
        if(tab==1&&detail.Files.Length>0){SelectDelta(r,detail.Files[0]);return;}
        if(tab==2&&treePaths==null)
        {
            Run("读取文件树",async()=>{treePaths=await repo!.Files(r.Id);detailTab=2;detailPath=null;preview="";});
            return;
        }
        Update(()=>{detailTab=tab;detailPath=null;preview="";});
    }
    // Keep the lower pane mounted while Git reads the file statistics. Showing
    // only metadata from the selected row avoids displaying the previous commit.
    Node PendingInspector(Revision r)=>Box("inspector"+(expanded?" tall":""),
        Box("detailHeader",
            Box("detailTab under",T("提交详情","accent strong")),
            Box("detailTab",T("文件变更","medium")),Box("detailTab",T("文件树","medium")),Gap(),
                Tool(expanded?L.Minimize2:L.Maximize2,expanded?"还原高度":"展开面板",()=>Update(()=>expanded=!expanded))),
        Box("body",Message(r,null),Box("changePane grow",
            singleRequest!=null?null:Box("empty",Btn("重新读取",()=>PickCommit(r.Id,KeyModifiers.None),L.RefreshCw)))));
    Node Inspector(Revision r,CommitDetail d)
    {
        Node Tab(string label,int n)=>Hit("detailTab"+(detailTab==n?" under":"")+" inspect"+n,()=>InspectTab(n,r,d),
            T(label,detailTab==n?"accent strong":"medium"),n==1?T(d.Files.Length.ToString(),"count"):null);
        return Box("inspector"+(expanded?" tall":detailTab!=0?" extended":""),
            Box("detailHeader",Tab("提交详情",0),Tab("文件变更",1),Tab("文件树",2),Gap(),
                detailTab!=1?Btn("查看差异",()=>{expanded=true;InspectTab(1,r,d);},L.FileCode,"flat"):
                    Btn("完整补丁",()=>Run("读取补丁",async()=>{
                        var text=await repo!.Patch(r.Id);
                        Show("文件变更 · "+r.Short,()=>Document(text.Length>0?text:"本次提交没有可显示的差异。"));
                    }),L.FileText,"flat"),
                Box("vline"),Tool(expanded?L.Minimize2:L.Maximize2,expanded?"还原高度":"展开面板",()=>Update(()=>expanded=!expanded))),
            detailTab==0?Box("body",Message(r,d),DeltaPane(r,d)):
            Box("body",detailTab==1?DeltaPane(r,d):TreePane(r),
                Box("column grow",detailPath==null?Box("empty",Icon(L.FileText,22),T(detailTab==2?"选择文件预览内容":"没有文件变更","muted")):
                    detailTab==1?DiffView(detailVersion!,preview):
                    Box("column grow",Box("fileCaption",T(detailPath,"grow small medium"),CopyButton(detailPath,"复制文件路径")),Document(preview,false)))));
    }
    Node Message(Revision r,CommitDetail? d)
    {
        var body=Box("messageBody scroll grow",T(r.Subject,"strong wrap commitSubject"),
            d is {Body.Length:>0}?T(d.Body,"wrap small muted commitBody"):null);
        body.Key=r.Id;
        TrackPanel("message",body);
        var meta=Box("commitMeta",T("提交","tiny muted"),T(r.Short,"mono"),CopyButton(r.Id,"复制完整提交哈希"));
        if(r.Parents.Length>0)
        {
            meta.Children.Add(Box("vline"));meta.Children.Add(T("父提交","tiny muted"));
            foreach(var hash in r.Parents.Take(2))
            {
                int index=Array.FindIndex(data!.History,x=>x.Id==hash);
                meta.Children.Add(Hint(index>=0?"查看父提交":"复制父提交哈希",Hit("line parentLink",()=>{
                    if(index>=0)
                    {
                        if(VisibleHistory(data!.History).BinarySearch(index)<0)historyFilter="";
                        PickCommit(hash,KeyModifiers.None,index);
                    }
                    else Run("复制父提交哈希",async()=>{
                        if(await Platform.Clipboard.SetTextAsync(hash))notice="已复制父提交哈希";
                    });
                },T(hash[..8],"accent mono"))));
            }
        }
        return Box("messagePane",
            Box("line person",prefs.Avatars?Avatar(r,40):null,
                Box("column grow",T(r.Author,"strong"),T(r.Mail,"tiny muted")),T(Since(r.When.LocalDateTime),"tiny muted")),
            body,meta);
    }
    static Node DeltaMeter(FileDelta f,int max)
    {
        if(f.Binary)return T("二进制","tiny muted");
        int total=f.Added+f.Deleted;
        int width=total==0?0:Math.Clamp((int)Math.Ceiling(6*Math.Sqrt((double)total/max)),1,6);
        if(f.Added>0&&f.Deleted>0)width=Math.Max(2,width);
        int plus=f.Added==0?0:f.Deleted==0?width:Math.Clamp((int)Math.Round((double)f.Added*width/total),1,width-1);
        return Hint($"+{f.Added}   −{f.Deleted}",ListBox("deltaMeter",Enumerable.Range(0,6).Select(i=>Box("meterBit"+(i<plus?" ins":i<width?" del":"")))));
    }
    Node DeltaPane(Revision r,CommitDetail d)
    {
        bool compact=detailTab!=0;
        int max=d.Files.Select(f=>f.Added+f.Deleted).DefaultIfEmpty(1).Max();
        Node Row(FileDelta f)
        {
            var folder=Path.GetDirectoryName(f.Path)?.Replace('\\','/');
            string status=f.Status.ToString();
            var row=Hit("deltaRow"+(detailPath==f.Path?" chosen":""),()=>SelectDelta(r,f),
                Box("deltaKind kind"+status,T(status,"medium")),FileIcon(f.Path),
                T(Path.GetFileName(f.Path),"small"+(compact?" grow":" fileBase")),
                compact?null:T(f.Previous!=null?"原 "+f.Previous:folder??"","tiny muted grow"),
                compact?null:DeltaMeter(f,max));
            row.Key=f.Path;return row;
        }
        var files=ListBox("scroll deltaFiles grow",d.Files.Take(changeLimit).Select(Row));
        files.Key=r.Id;
        TrackPanel("changes",files);
        if(d.Files.Length>changeLimit)GrowAtEnd(files,()=>changeLimit+=100);
        return Box(compact?"browserPane":"changePane grow",
            Box("deltaSummary",T($"{d.Files.Length} 个文件变更","strong small grow"),T("+"+d.Added,"addedText mono"),T("−"+d.Deleted,"deletedText mono")),
            files);
    }
    Node TreePane(Revision r)
    {
        void Go(string dir)=>Update(()=>{treeDir=dir;treeQuery="";treeLimit=150;detailPath=null;preview="";});
        var names=treePaths!.Where(p=>p.StartsWith(treeDir,StringComparison.Ordinal)).Select(p=>p[treeDir.Length..]);
        bool search=!string.IsNullOrWhiteSpace(treeQuery);
        static string ChildName(string name)
        {
            int separator=name.IndexOf('/');
            return separator<0?name:name[..(separator+1)];
        }
        var children=search?names.Where(n=>Match(n,treeQuery)):
            names.Select(ChildName).Distinct().OrderByDescending(n=>n.EndsWith('/'));
        var visible=children.Take(treeLimit+1).ToArray();
        Node Entry(string name)
        {
            var path=treeDir+name;
            bool folder=name.EndsWith('/');
            void Open()
            {
                if(folder){Go(path);return;}
                Run("读取文件",async()=>{preview=await repo!.PreviewFile(r.Id,path);detailPath=path;});
            }
            var row=Hit("treeEntry"+(detailPath==path?" chosen":""),Open,folder?Icon(L.Folder,15,"muted"):FileIcon(name),
                T(name.TrimEnd('/'),"grow small"),folder?Icon(L.ChevronRight,12,"muted"):null);
            row.Key=path;return row;
        }
        var list=ListBox("scroll grow treeEntries",visible.Take(treeLimit).Select(Entry));
        list.Key=treeDir+"#"+treeQuery;
        TrackPanel("files",list);
        if(visible.Length>treeLimit)GrowAtEnd(list,()=>treeLimit+=150);
        if(visible.Length==0)list.Children.Add(T("暂无文件","muted small"));
        return Box("browserPane",Box("line treeTop",treeDir==""?null:Tool(L.ArrowLeft,"上级目录",()=>Go(treeDir[..(treeDir.TrimEnd('/').LastIndexOf('/')+1)])),
                Search(treeDir==""?"搜索版本文件":treeDir,treeQuery,q=>Update(()=>{treeLimit=150;treeQuery=q;}),"treeSearch")),list);
    }
}
