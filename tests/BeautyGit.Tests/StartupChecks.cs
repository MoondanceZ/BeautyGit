using BeautyGit.Core;

static class StartupChecks
{
    public static async Task Run(DirectoryInfo root,Action<bool,string> check)
    {
        string profile=Path.Combine(root.FullName,"startup-settings.json");
        File.WriteAllText(profile,"{\"Avatars\":false,\"Templates\":null}",System.Text.Encoding.Unicode);
        var preferences=Preferences.Load(profile);
        preferences.Templates.RemoveAt(0);
        preferences.Session=new(["one","two"],"two","work"){Pinned=["one"]};
        preferences.Save(profile);
        var restored=Preferences.Load(profile);
        check(restored.Session is {Active:"two",Page:"work",Pinned:["one"]}&&restored.Templates.Count==2&&
            !restored.DetailAvatars&&new Preferences().Templates.Count==3,
            "startup profile round-trip preserves previous defaults, tab order and private template lists");

        var presets=CommitTemplate.Defaults();
        var old=CommitTemplate.Defaults();
        old[0]=old[0] with{Prompt=old[0].Prompt.Replace("必要时空一行，补充具体变化。","标题不超过 72 个字符。必要时空一行，补充一到三条具体变化。").ReplaceLineEndings("\n")};
        old[1]=old[1] with{Prompt=old[1].Prompt.Replace("具体动词开头。","具体动词开头，控制在 36 个汉字以内。").ReplaceLineEndings("\r\n")};
        old[2]=old[2] with{Prompt=old[2].Prompt.Replace("目的。空一行后分条说明","目的，不超过 72 个字符。空一行后用短列表说明")};
        old.Add(new("团队模板",old[1].Prompt));
        new Preferences{Templates=old,Template=2}.Save(profile);
        var upgraded=Preferences.Load(profile);
        check(upgraded.Template==2&&upgraded.Templates.SequenceEqual([..presets,old[3]]),
            "saved presets lose length caps without changing the default or custom copies");
        old[0]=old[0] with{Prompt=old[0].Prompt+"\n团队要求"};
        new Preferences{Templates=old}.Save(profile);
        check(Preferences.Load(profile).Templates[0]==old[0],"edited preset text stays intact");

        var repo=await Repository.Init(root.CreateSubdirectory("startup checks").FullName);
        async Task Git(params string[] args)=>(await Runner.Run(repo.Root,"git",args)).Require();
        await Git("config","commit.gpgsign","false");
        await Git("config","core.hooksPath",Path.Combine(repo.Root,"disabled-hooks"));
        await repo.SetIdentity("Startup","startup@example.invalid");
        string first=new string('a',8191)+"\r";
        string last="src/带空格 𠮷\nfile.cs";
        var key=(await Runner.Run(repo.Root,"git",["hash-object","-w","--stdin"],first+"\0"+last+"\0")).Require().Trim();
        List<string> result=[];
        (await Runner.Run(repo.Root,"git",["cat-file","blob",key],stdoutLine:result.Add,nulDelimited:true)).Require();
        check(result.SequenceEqual([first,last]),"NUL records preserve terminal CR and embedded newlines across reads");

        File.WriteAllText(repo.WorkPath("App.cs"),"class App {}");
        await repo.Stage(null);
        await repo.Commit("first");
        await Git("branch","feature/中文");
        await Git("tag","v1.0");
        await Git("update-ref","refs/remotes/origin/topic","HEAD");
        await Git("symbolic-ref","refs/remotes/origin/HEAD","refs/remotes/origin/topic");
        await Git("remote","add","origin",Path.Combine(root.FullName,"offline"));
        await Git("branch","--set-upstream-to=origin/topic","main");
        await Git("pack-refs","--all");
        int stashCalls=0;
        repo.CommandLogged+=e=>{if(e.Name=="stash")Interlocked.Increment(ref stashCalls);};
        var state=await repo.Load();
        check(stashCalls==0&&state.Stashes.Length==0&&state.LocalRefs.ContainsKey("feature/中文")&&
            state.Upstream=="origin/topic"&&state.Tags.Contains("v1.0"),
            "packed branches, tracking and tags load without an empty stash process");
        File.WriteAllText(repo.WorkPath("App.cs"),"edited");
        await Git("stash","push","-m","shared");
        string linked=Path.Combine(root.FullName,"linked startup");
        await Git("worktree","add","--detach",linked,"HEAD");
        var other=await Repository.Open(linked);
        var snapshots=await Task.WhenAll(repo.Load(),other.Load());
        check(stashCalls==1&&snapshots.All(s=>s.Stashes.Length==1)&&snapshots[0].Stashes[0].Id==snapshots[1].Stashes[0].Id,
            "linked worktree discovers shared stash even without a local stash reflog");
        File.WriteAllText(repo.WorkPath("新 文件.cs"),"class Other {}");
        var summary=await RepoSummary.Read(repo.Root,CancellationToken.None);
        check(summary.Branch=="main"&&summary.Changes==1&&summary.Technology.Languages["C#"]==2,
            "parallel recent summary combines tracked and untracked sources with current status");
    }
}
