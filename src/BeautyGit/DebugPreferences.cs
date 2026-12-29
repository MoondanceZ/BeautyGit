#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckPreferences(string output,Func<string,int,Task> click,Func<string,Task> capture,
        Func<Element,IEnumerable<Element>> walk)
    {
        var path=SettingsPath;
        Preferences Disk()=>Preferences.Load(path);
        void Check(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException(message+" / "+error+" / "+notice+" / "+title+" / "+(dialog!=null));
            File.AppendAllText(Path.Combine(output,"prefs.log"),message+"\n");
        }
        Task Tap(string cls,int index=0)=>click(cls,index);
        Element Find(string cls)=>walk(Root!.RootElement).First(e=>e.HasClass(cls));
        void Type(string value,int index=0,string cls="edit")
        {
            var panel=walk(Find("prefsContent")).ToList();
            var row=panel.Where(e=>e.Classes.Contains(cls)).ElementAtOrDefault(index)??
                throw new InvalidOperationException($"Missing {cls}[{index}] in {title} / {string.Join(' ',panel.SelectMany(e=>e.Classes).Distinct())}");
            var field=walk(row).OfType<InputElement>().First();
            field.Focus();field.SelectAll();Root!.Input.DispatchTextInput(value);
        }
        async Task Key(PhysicalKey key,KeyModifiers modifiers=KeyModifiers.None)
        {
            foreach(var type in new[]{RawKeyEventType.Down,RawKeyEventType.Up})
                Root!.Input.DispatchKey(new RawKeyEvent(type,key,modifiers,false,0,TimeSpan.FromMilliseconds(Environment.TickCount64)),
                    key.ToString().Replace("Key",""));
            await Task.Delay(160);
            while(busy!="")await Task.Delay(50);
        }
        async Task Rejected(string reason,int tab)
        {
            try{await Tap("savePrefs");}
            catch(Exception) when(error?.Contains(reason)==true){}
            await Task.Delay(150);
            Check(InPreferences&&error?.Contains(reason)==true&&Find("prefsTab"+tab).HasClass("navHere"),
                "校验失败保留草稿并显示对应页面 · "+reason);
        }
        Settings();await Tap("prefsTab4");await Tap("pullMerge");
        await Tap("prefsTab0");await Tap("savePrefs");
        Check(!InPreferences&&home&&Disk().Sync.DefaultPull==PullMode.Merge&&Disk().RepositoryPullModes.Count==0,
            "未打开仓库时可以从其他页保存全局拉取方式");
        Settings();await Tap("prefsTab4");await Tap("pullFF");await Tap("pullMerge");
        Check(!walk(Find("prefsNav")).Any(e=>e.HasClass("prefsChanged")),"改回原值后清除未保存标记");
        await Tap("pullFF");await Tap("savePrefs");
        var source=await Repository.Init(Path.Combine(output,"Demo"));
        await source.SetIdentity("林雨","demo@example.invalid");
        await Open(source.Root);
        var original=(await source.ReadGitSettings()).Local;
        var originalFile=File.ReadAllText(path);
        Settings();await Task.Delay(230);
        await Tap("avatarCheck");await Tap("hue1");
        await Tap("prefsTab1");await capture("initial-git");Type("New Author",0,"repoUser");await Tap("ignoreCr");
        await Tap("prefsTab4");await Tap("repoPullMerge");await Tap("syncTimerCheck");Type("31");
        await Tap("prefsTab2");Type("https://example.invalid/v1");Type("private-session",1);
        Type("demo-model",0,"modelPicker");
        await Tap("prefsTab3");await Tap("newTemplate");await Tap("defaultCheck");
        await Task.Delay(850);
        Check(walk(Find("prefsNav")).Count(e=>e.HasClass("prefsChanged"))==5&&
            prefs.Avatars&&apiKey==""&&File.ReadAllText(path)==originalFile&&(await source.ReadGitSettings()).Local==original,
            "五页同时编辑，停顿、失焦和切页均不写入");
        await Tap("cancelPrefs");
        Check(!InPreferences&&prefs.Templates.Count==3&&prefs.RepositoryPull(source.Root)==null&&
            File.ReadAllText(path)==originalFile&&(await source.ReadGitSettings()).Local==original,"取消丢弃所有页和仓库设置的修改");
        HostWindow!.Resize(new Size(1080,660));
        Settings();await Task.Delay(230);
        await Tap("avatarCheck");
        Settings();await Task.Delay(160);
        await Tap("showCatalog");await Tap("catalogLicense");
        await Tap("modalClose");
        Check(dialog!=null&&title==CatalogTitle,"从图标许可返回图标库");
        await Tap("modalClose");
        Check(InPreferences&&walk(Find("prefsNav")).Any(e=>e.HasClass("prefsChanged"))&&prefs.Avatars,
            "再次点击设置、查看技术栈图标和许可后保留草稿");
        await Tap("closePrefs");
        Check(!InPreferences&&prefs.Avatars&&File.ReadAllText(path)==originalFile,"关闭按钮丢弃修改");
        Settings();await Task.Delay(220);
        Type("#123456");await Key(PhysicalKey.Escape);
        Check(!InPreferences&&File.ReadAllText(path)==originalFile,"Esc 丢弃输入中的修改");
        Settings();await Task.Delay(220);
        double bottom=Find("savePrefs").BoundingRect.Bottom;
        foreach(int tab in new[]{0,1,2,3,4})
        {
            await Tap("prefsTab"+tab);
            var save=Find("savePrefs").BoundingRect;
            var cancel=Find("cancelPrefs").BoundingRect;
            Check(Math.Abs(save.Bottom-bottom)<1&&cancel.Right<save.Left&&save.Bottom<=Find("prefsSurface").BoundingRect.Bottom&&
                save.Top>Find("prefTitle").BoundingRect.Bottom,"最小窗口固定底栏 · "+tab);
        }
        var panel=Find("syncSettings");
        var scroll=panel.ScrollController??panel.GetScrollContainer()!;
        scroll.JumpTo(0,scroll.MaxOffset.Y);await Task.Delay(200);
        Check(Math.Abs(Find("savePrefs").BoundingRect.Bottom-bottom)<1,"滚动同步页时底部按钮不移动");
        await Tap("syncTimerCheck");await Tap("pullRebase");await Tap("repoPullMerge");Type("9999");
        await Tap("prefsTab0");await Tap("avatarCheck");
        await Rejected("1440",4);await capture("invalid");
        Type("31");await Tap("prefsTab1");Type("Editor",0,"repoUser");Type("unfinished@",0,"repoEmail");
        await Tap("ignoreCr");await Tap("prefsTab3");await Tap("newTemplate");
        Type(prefs.Templates[0].Name);await Tap("defaultCheck");
        await Rejected("模板名称重复",3);Type("团队模板");Type("按以下差异编写说明",0,"promptEditor");
        await Tap("prefsTab2");Type("https://example.invalid/v1");Type("private-session",1);
        await Rejected("模型",2);Type("demo-model",0,"modelPicker");
        await Tap("prefsTab0");await Rejected("邮箱",1);
        Check(File.ReadAllText(path)==originalFile&&(await source.ReadGitSettings()).Local==original,
            "有校验错误时，其他页及 Git 身份均不写入");
        Type("editor@example.invalid",0,"repoEmail");
        await Tap("prefsTab3");await capture("compact-templates");
        await Tap("prefsTab0");await capture("compact-appearance");
        await Tap("savePrefs");
        var saved=Disk();
        Check(!InPreferences&&!saved.Avatars&&saved.Sync is {FetchMinutes:31,DefaultPull:PullMode.Rebase}&&
            saved.RepositoryPull(source.Root)==PullMode.Merge&&saved.IgnoreCrAtEol&&saved.Template==3&&
            saved.Templates[3].Name=="团队模板"&&saved.Templates[3].Prompt=="按以下差异编写说明"&&
            saved.Model=="demo-model"&&saved.ApiBase=="https://example.invalid/v1"&&
            (await source.ReadGitSettings()).Local is {UserName:"Editor",Email:"editor@example.invalid"},
            "从外观页一次保存五个页面并重新读取");
        Check(apiKey=="private-session"&&!File.ReadAllText(path).Contains(apiKey),"密钥仅保留在当前会话");
        PreferencesPage(2);await Task.Delay(240);
        Type("https://other.invalid/v1");await Tap("cancelPrefs");
        Check(apiKey=="private-session"&&prefs.ApiBase==saved.ApiBase,"取消切换地址不会更换会话密钥");
        Settings();await Task.Delay(220);Type("#16805F");await Key(PhysicalKey.KeyS,KeyModifiers.Control);
        Check(!InPreferences&&Disk().Accent=="#16805F","输入框内 Ctrl+S 统一保存");
        PreferencesPage(1);await Task.Delay(200);
        while(busy!="")await Task.Delay(50);
        Type("Temporary",0,"repoUser");await Tap("prefsTab0");await Tap("avatarCheck");
        try
        {
            Environment.SetEnvironmentVariable("BEAUTYGIT_SETTINGS",Path.Combine(path,"bad.json"));
            await Rejected("无法保存设置",0);
            Check(!prefs.Avatars&&!Disk().Avatars&&(await source.ReadGitSettings()).Local.UserName=="Editor",
                "设置文件写入失败时恢复仓库身份，保留原配置");
        }
        finally{Environment.SetEnvironmentVariable("BEAUTYGIT_SETTINGS",path);}
        await Tap("cancelPrefs");
        Settings();await Task.Delay(210);await Tap("avatarCheck");await Tap("prefsTab1");Type("Not saved",0,"repoUser");
        // The debug harness now closes the native window with unsaved input.
    }
}
#endif
