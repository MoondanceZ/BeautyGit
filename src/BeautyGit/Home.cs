namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument[] Shapes=[L.Layers,L.LayoutGrid,L.Package,L.Terminal,L.Globe,L.Server,L.Folder];
    static readonly SvgDocument CollapseProjectsIcon=BranchIcon("M7 4l5 5 5-5M7 20l5-5 5 5");
    static readonly string[] Colors=["#009D87","#6761DB","#D87827","#6A788B","#347CC8","#C45385","#78912C"];
    static Node Mark(ProjectGroup? g,bool mini=false)
    {
        int c=Math.Clamp(g?.Color??3,0,Colors.Length-1);
        return Box((mini?"smallMark":"mark")+" hue"+c,Icon(g==null?L.Archive:Shapes[Math.Clamp(g.Mark,0,Shapes.Length-1)],mini?15:18));
    }
    Node BadgeIcon(string path,int size)
    {
        var item=summaries.GetValueOrDefault(path);
        var tech=item?.Technology??Technology.Empty;
        return Hint(item?.Error??(item==null?"正在识别":tech.Description),Logo(tech.Icon,size));
    }
    static bool Match(string? s,string q)=>s?.Contains(q.Trim(),StringComparison.OrdinalIgnoreCase)==true;

    static Node? ProjectState(RepoSummary? summary,Snapshot? state)
    {
        if(state?.Changes.Any(c=>c.Conflict)??summary?.Conflict==true)
            return Hint("存在冲突",Icon(L.CircleAlert,14,"error"));
        int ahead=state?.Ahead??summary?.Ahead??0,behind=state?.Behind??summary?.Behind??0;
        if(ahead==0&&behind==0)return null;
        return Hint($"待推送 {ahead} · 待拉取 {behind}",T((ahead>0?"↑"+ahead:"")+(behind>0?"↓"+behind:""),"tiny accent"));
    }

    Node Rail()
    {
        var blocks=new List<Node>();
        bool canFold=false,anyOpen=false;
        foreach(var g in prefs.Projects)
        {
            string name=g.Name;
            var members=g.Members;
            var shown=members.Where(p=>Match(name,filter)||Match(projects.DisplayName(p),filter)||Match(Path.GetFileName(p),filter)||summaries.GetValueOrDefault(p)?.Technology.Matches(filter.Trim())==true).ToArray();
            if(shown.Length==0 && !Match(name,filter))continue;
            bool folded=filter.Length==0&&g.Folded;
            if(shown.Length>0){canFold=true;anyOpen|=!folded;}
            void Toggle()=>Update(()=>{filter="";g.Folded=!folded;},true);
            var header=Box("groupHead",Hit("line grow",()=>Home(g),Mark(g),
                T(name,"groupName"+(home&&selectedGroup==g?" accent":"")),T(members.Count.ToString(),"count")),
                Tool(L.Ellipsis,"管理项目",()=>GroupEditor(g),"manageProject"),
                members.Count>0?Tool(folded?L.ChevronRight:L.ChevronDown,folded?"展开":"折叠",Toggle):null);
            AttachActions(header,menu=>{
                menu.Add("projectFetch",L.Cloud,"抓取项目中的所有仓库",()=>FetchProject(g),enabled:members.Count>0);
                menu.Add("editProject",L.Settings,"管理项目",()=>GroupEditor(g));
            });
            var block=Box("group",header);
            block.Key=name;
            if(!folded)
            {
                foreach(var p in shown)
                {
                    var item=summaries.GetValueOrDefault(p);
                    bool active=!home&&repo?.Root==p;
                    int count=active?data!.Changes.Length:item?.Changes??0;
                    string branch=active?data!.Branch:item?.Branch??"…";
                    var repoName=projects.DisplayName(p);
                    var changes=count>0?T(count.ToString(),"count changeCount"):null;
                    var status=Transferring(p)?Icon(L.LoaderCircle,13,"actionRing accent"):ProjectState(item,active?data:null);
                    int content=projectsWidth-(NarrowWindow?66:78)-(status==null?0:51);
                    int size=prefs.Fonts.UiSize;
                    bool stack=LabelWidth(repoName,size-1,500)+LabelWidth(branch,Math.Max(11,size-2),400)
                        +52+(count>0?34:0)>content;
                    var label=Hint(repoName,T(repoName,"repoName"));
                    var reference=Hint(branch,T(stack?BranchLabel(branch,content-45,Math.Max(11,size-2)):branch,"branchText"));
                    var row=Hit("repoRow"+(active?" chosen":""),()=>SelectTab(p),BadgeIcon(p,17),
                        stack?Box("column grow",Box("line",label,changes,status),
                            Box("line repoBranch",Icon(Graphic("branch"),12,"muted"),reference)):label,
                        stack?null:changes,stack?null:Gap(),stack?null:status,stack?null:Icon(Graphic("branch"),12,"muted"),stack?null:reference);
                    row.AriaLabel=repoName+" · "+branch;
                    var tree=Box(stack?"twig stackedRepo":"twig",Box("elbow"),p!=shown.Last()?Box("stem"):null,row);
                    tree.Key=p;block.Children.Add(tree);
                }
            }
            blocks.Add(block);
        }
        void ToggleAll()=>Update(()=>{filter="";foreach(var g in prefs.Projects)g.Folded=anyOpen;},true);
        return Box(projectsWidth<260+12*ExtraFontSize?"rail slimRail":"rail",Box("railTitle",T("项目","headline"),Gap(),
                canFold?Tool(anyOpen?CollapseProjectsIcon:L.ChevronsUpDown,anyOpen?"全部收起":"全部展开",ToggleAll):null),
            Search("搜索项目、仓库或语言",filter,s=>Update(()=>filter=s),"railSearch"),
            ListBox(HostWindow?.IsMaximized==true?"groupList":"groupList resizeInset",
                blocks.Count==0&&!string.IsNullOrWhiteSpace(filter)?[T("没有匹配的项目","muted")]:blocks),
            Box("line projectActions",Btn("从文件夹添加",AddProjectFolder,L.FolderPlus,"outline grow addFolder"),
                Btn("新建项目",()=>GroupEditor(null),L.Plus,"outline grow")));
    }

    Node HomeView()
    {
        bool group=selectedGroup!=null||ungroupedOnly;
        IEnumerable<string> rows=group?prefs.Recent.Where(p=>projects.For(p)==selectedGroup):homeTab switch{
            0=>prefs.Recent.Where(p=>prefs.LastOpened.ContainsKey(p)),1=>prefs.Recent.Where(p=>prefs.Favorites.Contains(p,Projects.Paths)),_=>prefs.Recent.OrderBy(projects.DisplayName)};
        var visible=rows.Where(p=>Match(p,query)||Match(projects.DisplayName(p),query)||Match(projects.For(p)?.Name,query)||summaries.GetValueOrDefault(p)?.Technology.Matches(query.Trim())==true).ToArray();
        var labels=new[]{"最近打开","已收藏","全部仓库"};
        SvgDocument[] icons=[L.Clock,L.Star,L.Bookmark];
        Node RootBtn()=>Btn("仓库中心",()=>Home(),L.House,"flat");
        Node heading=group?Box("line",RootBtn(),Icon(L.ChevronRight),Mark(selectedGroup),T(selectedGroup?.Name??"未分组","title grow"),
            selectedGroup?.Folder is {} folder?Btn("扫描新仓库",()=>Rescan(folder),L.RefreshCw,"outline rescan"):null,
            selectedGroup!=null?Btn("管理项目",()=>GroupEditor(selectedGroup),L.Settings):null,
            visible.Length>0?Btn("打开全部",()=>{
                foreach(var p in visible)if(!tabs.Contains(p,Projects.Paths))tabs.Add(p);
                SelectTab(visible[0]);
                _=PreloadTabs();
                Invalidate();
            },L.LayoutGrid,"primary"):null):
            Box("line",T("仓库中心","title"),Gap(),prefs.HideProjects&&prefs.Recent.Count>0?Btn("从文件夹添加项目",AddProjectFolder,L.FolderPlus):null,
                Btn("新建仓库",()=>LocationDialog(false),L.Plus),
                Btn("克隆仓库",()=>LocationDialog(true),L.Download),Btn("打开仓库",()=>Run("选择仓库",Pick),L.FolderOpen,"primary"));
        var nav=Box("homeNav");
        if(!group)for(int i=0;i<3;i++)
        {
            int n=i;nav.Children.Add(Hit("homeTab"+(i==homeTab?" under":""),()=>Update(()=>homeTab=n),Icon(icons[n]),T(labels[n])));
        }
        else nav.Children.Add(T($"项目仓库    {visible.Length}","strong"));
        if(selectedGroup?.Folder is {} root)
            nav.Children.Add(Box("line grow",Icon(L.Folder,14,"muted"),Hint(root,T(FitLabel(root,264,prefs.Fonts.UiSize-1,path:true),"small muted grow"))));
        else nav.Children.Add(Gap());
        nav.Children.Add(Search("搜索名称、路径或语言",query,s=>Update(()=>query=s),"homeSearch"));
        return Box("home",heading,nav,Box("tableHead",T("仓库名称","grow"),T(group?"项目类型":"所属项目","projectCol"),T("当前分支","branchCol"),
            T("工作区","stateCol"),T("上次打开","timeCol"),Box("toolsCol")),
            visible.Length>0?ListBox("scroll grow",visible.Select(p=>RepoLine(p,group))):EmptyHome());
    }
    Node EmptyHome()
    {
        Node Empty(string header,string message,Node? action=null)=>Box("empty",Icon(L.FolderOpen,32,"muted"),
            T(header,"headline"),T(message,"muted"),action);
        if(!string.IsNullOrWhiteSpace(query))return Empty("没有匹配的仓库","试试其他仓库名、路径或语言。",Btn("清空搜索",()=>Update(()=>query=""),L.X));
        if(selectedGroup is {} group)return Empty("项目中还没有仓库","可以在「管理项目」中选择已添加的仓库。",
            Btn("选择仓库",()=>GroupEditor(group),L.Plus));
        if(prefs.Recent.Count==0||ungroupedOnly)
            return Empty(prefs.Recent.Count==0?"添加你的第一个项目":"没有未分组的仓库",
                "拖入主文件夹自动创建项目，或拖入单个 Git 仓库直接打开。",
                Box("line",Btn("从文件夹添加项目",AddProjectFolder,L.FolderPlus,"primary addFolder"),
                    Btn("打开单个仓库",()=>Run("选择仓库",Pick),L.FolderOpen)));
        if(homeTab==1)return Empty("还没有收藏的仓库","点击仓库右侧的星标即可收藏。",Btn("查看全部仓库",()=>Update(()=>homeTab=2)));
        return Empty("最近还没有打开仓库","打开过的仓库会按最近访问的时间排列。",Btn("查看全部仓库",()=>Update(()=>homeTab=2)));
    }
    string DisplayPath(string path)
    {
        if(selectedGroup?.Folder is not {} root)return path;
        var relative=Path.GetRelativePath(root,path);
        if(relative=="."||Path.IsPathRooted(relative)||relative.StartsWith(".."+Path.DirectorySeparatorChar))return path;
        return Path.Combine(Path.GetFileName(root),relative);
    }
    Node RepoLine(string p,bool group)
    {
        var item=summaries.GetValueOrDefault(p);
        var tech=item?.Technology??Technology.Empty;
        var g=projects.For(p);
        bool starred=prefs.Favorites.Contains(p,Projects.Paths);
        void Star()=>Update(()=>{if(starred)prefs.Favorites.RemoveAll(x=>Projects.Paths.Equals(x,p));else prefs.Favorites.Add(p);},true);
        void OpenHere()=>SelectTab(p);
        int table=(int)((panelWindowWidth-projectsWidth)*(NarrowWindow?1:.92))-(NarrowWindow?65:17);
        int nameWidth=(int)(table*(NarrowWindow?0.43:0.46))-170;
        int branchWidth=(int)(table*(NarrowWindow?.18:.14))-25;
        int size=prefs.Fonts.UiSize-1;
        var branch=item?.Branch??"…";
        var row=Hit("repoLine",OpenHere,
            Box("line grow",Box("glyph",BadgeIcon(p,23)),Box("names",T(projects.DisplayName(p),"strong"),Hint(p,T(FitLabel(DisplayPath(p),nameWidth,size,path:true),"small muted")))),
            group?T(Shorten(tech.Kind,16),"projectCol"):Hit("projectCol line",()=>Home(g,g==null),Mark(g,true),T(Shorten(g?.Name??"未分组",12),"small")),
            Box("line branchCol",Icon(Graphic("branch"),14,"muted"),Hint(branch,T(BranchLabel(branch,branchWidth,size),"grow small"))),
            Box("line stateCol",item==null?T("读取中","small muted"):item.Error!=null?T("不可用","error small"):
                item.Conflict?Box("line",Icon(L.CircleAlert,14,"error"),T("有冲突","small error")):
                item.Changes>0?Box("line",Box("dot"),T(item.Changes+" 项更改","small")):Box("line",Icon(L.Check,14,"cleanCheck"),T("无更改","small muted"))),
            T(prefs.LastOpened.TryGetValue(p,out var time)?Since(time):"—","timeCol small muted"),
            Box("toolsCol line",Tool(L.Star,starred?"取消收藏":"收藏",Star,starred?"gold":""),
                Tool(L.Ellipsis,"仓库信息与分组",()=>RepoEditor(p),"manageRepo")));
        row.Key=p;return row;
    }
}
