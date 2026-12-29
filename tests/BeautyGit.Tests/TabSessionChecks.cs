using BeautyGit.Core;

static class TabSessionChecks
{
    public static void Run(DirectoryInfo temp,Action<bool,string> check)
    {
        var root=temp.CreateSubdirectory("恢复标签");
        string Repo(string name,bool linked=false)
        {
            var folder=root.CreateSubdirectory(name);
            if(linked)File.WriteAllText(Path.Combine(folder.FullName,".git"),"gitdir: ../shared");
            else folder.CreateSubdirectory(".git");
            return folder.FullName;
        }
        string a=Repo("仓库 1"),b=Repo("linked",true),c=Repo("app"),d=Repo("测试/app");
        string missing=Path.Combine(root.FullName,"moved");
        var paths=new List<string>{a,b,c,d};
        check(TabSession.Move(paths,a,4)&&paths.SequenceEqual([b,c,d,a]),"drag to far right preserves the other tabs");
        check(TabSession.Move(paths,d,0)&&paths.SequenceEqual([d,b,c,a]),"drag to far left, duplicate names use full paths");
        check(TabSession.Move(paths,b,3)&&paths.SequenceEqual([d,c,b,a]),"insert between tabs from the left");
        check(TabSession.Move(paths,b,1)&&paths.SequenceEqual([d,b,c,a]),"insert between tabs from the right");
        check(!TabSession.Move(paths,b,1)&&!TabSession.Move(paths,b,2)&&!TabSession.Move(paths,a,-1)&&
            !TabSession.Move(paths,missing,0)&&!TabSession.Move(paths,c,5)&&paths.SequenceEqual([d,b,c,a]),"cancel or drop next to self leaves order intact");
        var settings=Path.Combine(root.FullName,"prefs.json");
        var prefs=new Preferences{Recent=[a,b],Session=new([..paths],b,"work")};
        prefs.Save(settings);
        var restored=Preferences.Load(settings).Session!.Available();
        check(restored.Paths.SequenceEqual(paths)&&restored.Active==b&&restored.Page=="work","session is independent of recents and survives a settings round trip");
        var clean=new TabSession([a,"",b,"relative",missing,a,b,c],missing,"stash").Available();
        check(clean.Paths.SequenceEqual([a,b,c])&&clean.Active==c&&clean.Page=="history","drop stale and duplicate tabs and select surviving neighbor");
        check(new TabSession([b,a,missing],missing,"work").Available().Active==a,"missing last tab restores its left neighbor");
        check(new TabSession([missing],missing,"work").Available()==TabSession.Empty,"no surviving tabs opens home");
        check(new TabSession([c,d],null,"home").Available() is {Active:null,Page:"home",Paths.Length:2},"remember explicit home selection");
        check(new TabSession([b,a],b,"stash").Available().Page=="stash"&&new TabSession([b],b,"modal").Available().Page=="history",
            "restore stash view but never a dialog or transient operation");
        File.WriteAllText(settings,"{}");
        check(Preferences.Load(settings).Session==null,"existing profiles without session data remain compatible");
    }
}
