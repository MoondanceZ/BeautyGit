using BeautyGit.Core;

static class RebaseChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        string[] names = ["select", "feature/B", "codex/one", "master", "main", "codex/team/two", "feature/A"];
        var tree = BranchNode.Build(names.Reverse());
        test(tree.Select(n => n.Name).SequenceEqual(["master", "main", "codex", "feature", "select"]), "root branches pinned, siblings ordered");
        test(
            tree.SelectMany(n => n.Leaves()).SequenceEqual(["master", "main", "codex/one", "codex/team/two", "feature/A", "feature/B", "select"]),
            "nested branches display a short name and retain full path"
        );
        test(BranchNode.Build(["abc", "Master", "MAIN", "foo/master"])[0].Path == "Master", "case-insensitive priority for root master and main only");
        test(BranchNode.Build(["feature/a", "Feature/a"]).Length == 2, "case-sensitive folder identity");
        var repo = await Repository.Init(root.CreateSubdirectory("变基流程").FullName);
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "nohooks"));
        await Git("config", "rebase.updateRefs", "true");
        await repo.SetIdentity("作者", "author@example.invalid");
        async Task Save(string file, string text)
        {
            File.WriteAllText(Path.Combine(repo.Root, file), text + "\n");
            await repo.Stage(null);
            await repo.Commit(text);
        }
        await Save("shared", "共同版本");
        await Git("branch", "feature/clean");
        await Git("branch", "feature/conflict");
        await Save("shared", "主线");
        var main = await Git("rev-parse", "HEAD");
        var before = (await repo.Load()).OrderedBranches.ToArray();
        await repo.Execute("switch", "feature/clean");
        await Save("new", "分支独立修改");
        await Git("branch", "backup");
        var plan = await repo.PrepareRebase("main");
        test(plan.Branch == "feature/clean" && plan.Target == "main" && plan.TargetCount == 1 && plan.LocalCount == 1, "rebase direction and preview counts");
        await repo.Execute("switch", "backup");
        var rejected = false;
        try
        {
            await repo.StartRebase(plan);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        test(rejected && await Git("rev-parse", "HEAD") == plan.Head, "stale source branch blocked even at same commit");
        await repo.Execute("switch", "feature/clean");
        using (var trace = new ExecutionTrace())
        {
            await repo.StartRebase(plan);
            test(trace.LastOperation == $"git rebase {plan.Onto[..8]}" && trace.Current.Command == "", "rebase retains the destination after completion");
            test(trace.Lines().Any(l => l.Contains("变基第 1/1 步")), "live rebase observes replay steps");
        }
        test(
            await Git("rev-parse", "HEAD^") == main && await Git("rev-parse", "refs/heads/main") == main && await Git("rev-parse", "backup") == plan.Head,
            "only the current branch rebased onto selected target"
        );
        test((await repo.Load()).OrderedBranches.Where(x => x != "backup").SequenceEqual(before), "checkout and rebase do not move branch rows");
        await repo.Execute("switch", "feature/conflict");
        await Save("shared", "功能分支");
        plan = await repo.PrepareRebase("main");
        using (var trace = new ExecutionTrace())
        {
            await repo.StartRebase(plan);
            test(trace.Lines().Any(l => l.Contains("检测到合并冲突")) && !trace.Lines().Any(l => l.Contains("shared")), "rebase reports conflicts without file names");
        }
        var paused = await (await Repository.Open(repo.Root)).Load();
        test(paused.Rebase is { Branch: "feature/conflict", Step: 1, Total: 1 } && paused.Changes.Single().Conflict, "reopen interrupted rebase and read progress");
        rejected = false;
        try
        {
            await repo.ResumeRebase(paused.Rebase!, RebaseAction.Continue);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        test(rejected, "cannot continue with unresolved files");
        await repo.ResumeRebase(paused.Rebase!, RebaseAction.Abort);
        var aborted = await repo.Load();
        test(aborted.Rebase == null && aborted.Head == plan.Head && aborted.Branch == plan.Branch && aborted.Changes.Length == 0, "abort restores branch, commit and files");
        await repo.StartRebase(plan);
        var retry = await repo.Load();
        var editor = await MergeSession.Open(repo, retry.Changes.Single());
        test(editor.Ranges.Any(r => r.Left?.Contains("主线") == true && r.Right?.Contains("功能分支") == true), "rebase conflict sides are upstream and replayed commit");
        editor.ChooseRest(false);
        await editor.Apply();
        await repo.ResumeRebase(retry.Rebase!, RebaseAction.Continue);
        var finished = await repo.Load();
        test(
            finished.Rebase == null
                && finished.Branch == plan.Branch
                && await Git("rev-parse", "HEAD^") == main
                && await repo.HeadMessage() == "功能分支"
                && await Git("show", "HEAD:shared") == "功能分支",
            "continue resolved rebase with original message"
        );
        await Git("switch", "-c", "test/skip", plan.Head);
        var skip = await repo.PrepareRebase("main");
        await repo.StartRebase(skip);
        await repo.ResumeRebase((await repo.Load()).Rebase!, RebaseAction.Skip);
        test(await Git("rev-parse", "HEAD") == main && (await repo.Load()).Rebase == null, "skip omits only paused commit");
        await Save("first", "first");
        await Save("second", "second");
        await Save("third", "third");
        await Save("fourth", "fourth");
        var edit = await repo.PrepareRebase("main");
        var steps = await repo.ReplayList(edit);
        test(steps.Select(c => c.Subject).SequenceEqual(["first", "second", "third", "fourth"]), "interactive rebase oldest first");
        await repo.StartRebase(edit, replay: [steps[1], steps[0], steps[2] with { Action = ReplayAction.Fixup }, steps[3] with { Action = ReplayAction.Drop }]);
        test(
            (await Git("log", "--format=%s", "main..HEAD")).Replace("\r", "") == "first\nsecond"
                && await Git("show", "HEAD:third") == "third"
                && !File.Exists(Path.Combine(repo.Root, "fourth")),
            "interactive reorder, fixup and drop in native Git"
        );
        await repo.SetBranchDescription("test/skip", "变基测试");
        test(await repo.BranchDescription("test/skip") == "变基测试", "branch description");
        var archive = Path.Combine(root.FullName, "export.zip");
        await repo.ArchiveBranch("test/skip", archive, default);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(archive))
            test(zip.GetEntry("third") != null && zip.GetEntry("fourth") == null, "archive selected branch only");
        var other = root.CreateSubdirectory("另一个工作树").FullName;
        await repo.AddWorktree("main", other, default);
        test(
            (await (await Repository.Open(other)).Load()).Branch == "main" && (await repo.Load()).LocalRefs["main"].Worktree.Length > 0,
            "worktree checked out without leaving current branch"
        );
        var upstream = root.CreateSubdirectory("上游仓库").FullName;
        await Git("init", "--bare", upstream);
        await Git("remote", "add", "origin", upstream);
        await repo.PushBranch("test/skip", (await repo.Load()).LocalRefs["test/skip"], "origin", default);
        test((await repo.RemoteBranches()).Contains("origin/test/skip"), "push explicit branch to a local bare remote");
        await repo.EditBranch("new", "main", "test/downstream");
        await repo.Track("test/downstream", "origin/test/skip");
        var info = (await repo.Load()).LocalRefs["test/downstream"];
        test(info.CanFastForward && info.TracksRemote && info.TrackingName == "origin/test/skip", "track upstream with a different name");
        await repo.FastForward("test/downstream", info);
        test(await Git("rev-parse", "test/downstream") == await Git("rev-parse", "HEAD"), "fast-forward a non-current branch");
        await Save("last", "last");
        await repo.PushBranch("test/skip", (await repo.Load()).LocalRefs["test/skip"], "origin", default);
        await repo.FetchInto("test/downstream", info, default);
        test(await Git("rev-parse", "test/downstream") == await Git("rev-parse", "HEAD"), "fetch non-current branch without checkout");
        await repo.Track("test/downstream", null);
        test(!(await repo.Load()).LocalRefs["test/downstream"].TracksRemote, "unset tracking only");
    }
}
