namespace BeautyGit;

public sealed partial class MainPage
{
    enum CloseScope { Single, Others, Right }
    string? tabMenuPath;
    static readonly SvgDocument CloseOtherTabsIcon=BranchIcon("M4 8V5a2 2 0 0 1 2-2h11M2 12a2 2 0 0 1 2-2h5v11H4a2 2 0 0 1-2-2zM13 9l8 8m0-8-8 8");
    static readonly SvgDocument CloseRightTabsIcon=BranchIcon("M9 4v16M14 9l6 6m0-6-6 6M5 5H4a2 2 0 0 0-2 2v10a2 2 0 0 0 2 2h1");

    bool IsActiveTab(string path)=>!home&&Projects.Paths.Equals(path,repo?.Root);

    Node RepositoryTab(string path,int index)
    {
        var tech=summaries.GetValueOrDefault(path)?.Technology??Technology.Empty;
        string name=projects.DisplayName(path);
        bool active=IsActiveTab(path);
        void Select()
        {
            if(IsActiveTab(path)){if(InPreferences)Dismiss();return;}
            Run("正在切换仓库",()=>Open(path));
        }
        var close=Hit("clear tabClose",()=>CloseTab(path),Icon(L.X,13));
        close.AriaLabel="关闭 "+name;
        var tab=Hit("tab repoTab"+(active?" current":"")+(Projects.Paths.Equals(tabMenuPath,path)?" menuAnchor":""),Select,
            Logo(tech.Icon,16),Hint(name+"\n"+path,T(name,"medium tabCaption")),close);
        tab.Key=path;
        tab.AriaLabel=path;
        AttachActions(tab,items=>TabActions(items,path));
        BindTabGestures(tab,path,index);
        return tab;
    }

    void TabActions(MenuItems menu,string path)
    {
        tabMenuPath=path;
        int index=tabs.FindIndex(p=>Projects.Paths.Equals(p,path));
        menu.Add("openRepoFolder",L.FolderOpen,"在文件资源管理器中打开",()=>OpenRepoFolder(path),"Ctrl+E");
        menu.Add("refreshTab",L.RefreshCw,"刷新",()=>RefreshTab(path),"F5");
        menu.Add("copyRepoPath",L.Copy,"复制仓库路径",()=>Run("复制仓库路径",async()=>{
            if(!await Platform.Clipboard.SetTextAsync(path))error="剪贴板不可用";
        }));
        menu.Divider();
        menu.Add("editTab",L.Pencil,"编辑",()=>RepoEditor(path,true));
        menu.Divider();
        menu.Add("closeTab",L.X,"关闭标签页",()=>CloseTab(path),"Ctrl+W");
        menu.Add("closeOthers",CloseOtherTabsIcon,"关闭其他标签页",()=>CloseTab(path,CloseScope.Others),enabled:tabs.Count>1);
        menu.Add("closeRight",CloseRightTabsIcon,"关闭右侧标签页",()=>CloseTab(path,CloseScope.Right),enabled:index>=0&&index<tabs.Count-1);
    }

    bool TabShortcut(KeyEvent e,string path)
    {
        if(e.IsComposing)return false;
        bool ctrl=e.HasPrimaryModifier&&(e.Modifiers&(KeyModifiers.Shift|KeyModifiers.Alt|KeyModifiers.AltGraph))==0;
        Action? action=e.Key.ToUpperInvariant() switch{
            "E" when ctrl=>()=>OpenRepoFolder(path),
            "W" when ctrl=>()=>CloseTab(path),
            "F5" when e.Modifiers==KeyModifiers.None=>()=>RefreshTab(path),
            _=>null};
        if(action==null)return false;
        e.PreventDefault();e.StopPropagation();
        if(!e.IsRepeat)
        {
            if(MenuVisible)CloseBranchMenu();
            action();
        }
        return true;
    }

    void OpenRepoFolder(string path)=>Run("打开仓库目录",()=>{
        if(!Directory.Exists(path))throw new DirectoryNotFoundException("找不到仓库目录。"+path);
        var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        var start=new System.Diagnostics.ProcessStartInfo(explorer){UseShellExecute=false};
        start.ArgumentList.Add(path);
        System.Diagnostics.Process.Start(start)?.Dispose();
        return Task.CompletedTask;
    });

    void RefreshTab(string path)=>Run("刷新仓库",async()=>{
        if(IsActiveTab(path)){await Refresh();return;}
        EvictSnapshot(path);
        // Explicit refresh also forces a fresh snapshot when this tab is opened.
        await Scan(path);
        if(summaries.GetValueOrDefault(path)?.Error is {} message)error=message;
    });

    void CloseTab(string path,CloseScope scope=CloseScope.Single)
    {
        int index=tabs.FindIndex(p=>Projects.Paths.Equals(path,p));
        if(index<0)return;
        var remaining=scope switch{
            CloseScope.Others=>new List<string>{tabs[index]},
            CloseScope.Right=>tabs.Take(index+1).ToList(),
            _=>tabs.Where((_,i)=>i!=index).ToList()};
        if(remaining.Count==tabs.Count)return;

        bool leave=!home&&repo!=null&&!remaining.Contains(repo.Root,Projects.Paths);
        void KeepRemaining()
        {
            tabs.Clear();
            tabs.AddRange(remaining);
            TrimSnapshots();
            Save();
            Invalidate();
        }
        if(!leave){KeepRemaining();return;}

        async Task SwitchAndClose()
        {
            // Load the replacement first, so a missing repository leaves the tabs usable.
            if(remaining.Count==0){merge=null;Home();}
            else await Open(remaining[Math.Min(index,remaining.Count-1)]);
            KeepRemaining();
        }
        if(merge!=null)
            Show("退出冲突编辑",()=>T("关闭标签页会丢弃未应用的冲突编辑，工作区文件保持不变。","wrap"),"退出并关闭",SwitchAndClose);
        else Run("关闭标签页",SwitchAndClose);
    }
}
