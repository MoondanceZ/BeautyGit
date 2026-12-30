using System.IO.Compression;
using BeautyGit.Core;

static class CommitMenuChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var repo = await Repository.Init(dir.CreateSubdirectory("提交 右键").FullName);
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        foreach (var key in new[] { "commit.gpgsign", "tag.gpgsign", "core.autocrlf", "rerere.enabled" })
            await Git("config", key, "false");
        await repo.SetIdentity("小李", "li@example.invalid");
        string PathOf(string name) => Path.Combine(repo.Root, name);
        async Task<string> Save(string file, string value)
        {
            File.WriteAllText(PathOf(file), value + "\n");
            await Git("add", "--", file);
            await repo.Commit(value + "\n\n正文 " + value);
            return await Git("rev-parse", "HEAD");
        }
        async Task<bool> Refused(Func<Task> op)
        {
            try
            {
                await op();
                return false;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                return true;
            }
        }
        async Task<HistoryTarget> At(string sha)
        {
            var rev = (await repo.History()).First(r => r.Id == sha);
            return new(rev, await Git("rev-parse", "--abbrev-ref", "HEAD"), await Git("rev-parse", "HEAD"));
        }
        var first = await Save("base.txt", "基础");
        var next = await Save("main.txt", "第二条");
        var last = await Save("last.txt", "第三条");
        var target = await At(next);
        test(await repo.IsAncestor(next, last) && !await repo.IsAncestor(last, next), "commit menu determines ancestry");
        var text = await repo.ReadCommitText(next);
        test(
            text.Message == "第二条\n\n正文 第二条" && text.Author == "小李 <li@example.invalid>" && text.Committer == text.Author && text.CommitDate.Length > 10,
            "copy message, author and committer"
        );
        await repo.CreateAt(target, "v-test", true, annotation: "发布说明");
        await repo.CreateAt(target, "轻量", true);
        test(
            await Git("cat-file", "-t", "v-test") == "tag" && await Git("cat-file", "-t", "轻量") == "commit" && await Git("rev-parse", "v-test^{}") == next,
            "annotated and lightweight tag point to the selected commit"
        );
        string remote = dir.CreateSubdirectory("标签远程").FullName;
        await Git("init", "--bare", "-b", "main", remote);
        await repo.SaveRemote(null, "origin", remote);
        await Git("push", "origin", first + ":refs/heads/demo");
        await repo.Track("main", "origin/demo");
        var tracking = (await repo.Load()).RemoteByName("origin/demo")!;
        await repo.PushThrough(target, tracking);
        test(
            await Git("--git-dir", remote, "rev-parse", "demo") == next && await Git("rev-parse", "HEAD") == last,
            "push through selected commit never sends the later branch tip"
        );
        test(await Refused(() => repo.PushThrough(target, tracking)), "push through protects changed upstream");
        File.WriteAllText(PathOf("main.txt"), "新版本\n");
        File.WriteAllText(PathOf("untracked.txt"), "未跟踪\n");
        var live = await repo.CompareWorkingTree(target);
        var modified = live.Changes.Files.Single(f => f.Path == "main.txt");
        test(live.Changes.Files.Length == 2 && (await repo.FileComparison(live, modified)).Contains("+新版本"), "working tree comparison includes tracked files only");
        var swapped = await repo.CompareBranches(live.Right, live.Left);
        test((await repo.FileComparison(swapped, swapped.Changes.Files.Single(f => f.Path == "main.txt"))).Contains("-新版本"), "working tree comparison reverses direction");
        var workPatch = Path.Combine(dir.FullName, "work.patch");
        await repo.SaveComparison(live, workPatch);
        await Git("apply", "--check", "--reverse", workPatch);
        test(File.ReadAllText(workPatch).Contains("main.txt"), "working tree comparison patch applies");
        await Git("restore", "--", "main.txt");
        await repo.UpdateTagAt("v-test", next, "origin");
        test(await Git("--git-dir", remote, "rev-parse", "refs/tags/v-test^{}") == next, "push one annotated tag");
        test(await Refused(() => repo.UpdateTagAt("v-test", first, null)), "tag deletion protects moved target");
        await repo.UpdateTagAt("v-test", next, null);
        test((await Git("tag", "-l", "v-test")) == "" && await Git("--git-dir", remote, "cat-file", "-t", "v-test") == "tag", "tag deletion stays local");
        await repo.CreateAt(target, "save/topic", false);
        test(await Git("rev-parse", "save/topic") == next && await Git("rev-parse", "HEAD") == last, "create branch at earlier commit");
        test(
            await Refused(() => repo.CreateAt(target, "--unsafe", false)) && await Refused(() => repo.CreateAt(target, "main", false, true)),
            "reject invalid and existing branch names"
        );
        await repo.DetachAt(target);
        var detached = await repo.Load();
        test(detached.Branch == "HEAD" && detached.Head == next && await Git("rev-parse", "main") == last, "checkout detaches without moving original branch");
        test(await Refused(() => repo.ResetAt(target, ResetMode.Hard)), "stale reset blocked");
        await repo.CreateAt(await At(first), "scratch", false, true);
        test(await Git("rev-parse", "HEAD") == first && await Git("branch", "--show-current") == "scratch", "new branch and checkout from detached HEAD");
        string patch = Path.Combine(dir.FullName, "第二条.patch");
        await repo.SaveCommit(target.Commit, patch, false);
        await Git("apply", "--check", patch);
        test(File.ReadAllText(patch).Contains("Subject: [PATCH]") && await Refused(() => repo.SaveCommit(target.Commit, patch, false)), "mail patch applies and refuses overwrite");
        string zip = Path.Combine(dir.FullName, "旧版本.zip");
        await repo.SaveCommit(target.Commit, zip, true);
        using (var archive = ZipFile.OpenRead(zip))
            test(archive.GetEntry("main.txt") != null && archive.GetEntry("last.txt") == null, "archive selected tree");
        string rootPatch = Path.Combine(dir.FullName, "root.patch");
        await repo.SaveCommit((await At(first)).Commit, rootPatch, false);
        test(File.ReadAllText(rootPatch).Contains("base.txt"), "root patch includes first files");
        await repo.ApplyCommit(await At(next), CommitAction.CherryPick);
        test(await Git("rev-parse", "HEAD^") == first && (await repo.HeadMessage()).Contains(next), "cherry-pick automatically commits with source");
        await repo.ApplyCommit(await At(next), CommitAction.Revert);
        test(!File.Exists(PathOf("main.txt")) && (await repo.HeadMessage()).Contains(next), "revert creates an inverse commit");
        var before = await Git("rev-parse", "HEAD");
        await repo.ApplyCommit(await At(next), CommitAction.CherryPick, false);
        test(await Git("rev-parse", "HEAD") == before && await Git("diff", "--cached", "--name-only") == "main.txt", "manual cherry-pick stops in staging");
        test(await Refused(() => repo.ApplyCommit(new(target.Commit, "scratch", before), CommitAction.Revert)), "staged work protected");
        await repo.Commit("手动提交");
        await repo.ApplyCommit(await At(next), CommitAction.Revert, false);
        test(!File.Exists(PathOf("main.txt")) && await Git("diff", "--cached", "--name-only") == "main.txt", "manual revert stops in staging");
        await repo.Commit("手动回滚");

        await Git("switch", "-c", "reset-test", last);
        await repo.ResetAt(await At(next), ResetMode.Soft);
        test(await Git("rev-parse", "HEAD") == next && await Git("diff", "--cached", "--name-only") == "last.txt", "soft reset retains index");
        await repo.ResetAt(await At(first), ResetMode.Mixed);
        test(await Git("diff", "--cached", "--name-only") == "" && File.Exists(PathOf("main.txt")), "mixed reset preserves worktree");
        await repo.ResetAt(await At(last), ResetMode.Hard);
        await repo.ResetAt(await At(first), ResetMode.Hard);
        test(!File.Exists(PathOf("main.txt")) && !File.Exists(PathOf("last.txt")), "hard reset restores selected tree");

        await Git("switch", "-c", "conflict", first);
        var ours = await Save("main.txt", "我的版本");
        var source = await At(next);
        await repo.ApplyCommit(source, CommitAction.CherryPick);
        var reopened = await Repository.Open(repo.Root);
        var pending = (await reopened.Load()).Pending!;
        test(pending == new PendingCommit(CommitAction.CherryPick, next) && await reopened.HasConflicts(), "detect cherry-pick conflict after reopen");
        test(await Refused(() => reopened.ResumeCommit(pending, RebaseAction.Continue)), "cannot continue unresolved cherry-pick");
        await reopened.ResumeCommit(pending, RebaseAction.Abort);
        test(await Git("rev-parse", "HEAD") == ours && !await repo.HasConflicts(), "abort cherry-pick restores original files");
        await repo.ApplyCommit(source, CommitAction.CherryPick);
        await reopened.ResumeCommit(pending, RebaseAction.Skip);
        test((await repo.Load()).Pending == null && await Git("rev-parse", "HEAD") == ours, "skip conflicted cherry-pick");
        await repo.ApplyCommit(source, CommitAction.CherryPick);
        File.WriteAllText(PathOf("main.txt"), "合并结果\n");
        await Git("add", "main.txt");
        await repo.ResumeCommit(pending, RebaseAction.Continue);
        test((await repo.Load()).Pending == null && await Git("rev-parse", "HEAD^") == ours, "continue resolved cherry-pick");
        await repo.ApplyCommit(await At(next), CommitAction.Revert);
        var revert = (await repo.Load()).Pending!;
        test(revert == new PendingCommit(CommitAction.Revert, next), "detect revert conflict");
        await repo.ResumeCommit(revert, RebaseAction.Abort);
        test(!await repo.HasConflicts() && await Refused(() => repo.ResumeCommit(revert, RebaseAction.Abort)), "abort revert and guard stale operation");

        await Git("switch", "-c", "merge-test", first);
        await Save("other", "分支文件");
        var mergePlan = await repo.PrepareMerge(await At(next));
        await repo.Merge(mergePlan, MergeMode.NoFastForward);
        var merged = await Git("rev-parse", "HEAD");
        var mergeTarget = await At(merged);
        test(mergeTarget.Commit.Parents.Length == 2 && await Refused(() => repo.ApplyCommit(mergeTarget, CommitAction.Revert)), "commit merge and mainline requirement");
        await repo.ApplyCommit(mergeTarget, CommitAction.Revert, mainline: 1);
        test(!File.Exists(PathOf("main.txt")) && File.Exists(PathOf("other")), "revert relative to selected parent");
        await repo.ApplyCommit(await At(merged), CommitAction.CherryPick, mainline: 1);
        test(File.Exists(PathOf("main.txt")), "cherry-pick merge relative to parent");

        await Git("switch", "-c", "replay", last);
        var plan = await repo.PrepareRebase(await At(next), ReplayAction.Reword);
        var steps = await repo.ReplayList(plan);
        test(steps[0].Id == next && steps[1].Id == last, "reword starts at chosen commit");
        await repo.StartRebase(plan, replay: [steps[0] with { Action = ReplayAction.Reword, Message = "改写说明" }, steps[1]]);
        test(await Git("show", "-s", "--format=%s", "HEAD^") == "改写说明", "history reword targets correct commit");
        var head = await Git("rev-parse", "HEAD");
        plan = await repo.PrepareRebase(await At(head), ReplayAction.Drop);
        await repo.StartRebase(plan, replay: [(await repo.ReplayList(plan)).Single() with { Action = ReplayAction.Drop }]);
        test(await Git("rev-parse", "HEAD") == plan.Onto, "drop just the tip");
        await Git("switch", "-c", "fold", last);
        plan = await repo.PrepareRebase(await At(next), ReplayAction.Fixup);
        steps = await repo.ReplayList(plan);
        test(plan.Root && steps[0].Id == first && steps[1].Id == next, "fold can include root");
        await repo.StartRebase(plan, replay: [steps[0], steps[1] with { Action = ReplayAction.Fixup }, steps[2]]);
        test(await Git("rev-list", "--count", "HEAD") == "2" && await Git("rev-parse", "HEAD^{tree}") == await Git("rev-parse", last + "^{tree}"), "fold into root keeps content");
        var nonancestor = await At(ours);
        plan = await repo.PrepareRebase(nonancestor);
        test(plan.Onto == ours && plan.TargetCount > 0, "commit rebase uses exact target");
    }
}
