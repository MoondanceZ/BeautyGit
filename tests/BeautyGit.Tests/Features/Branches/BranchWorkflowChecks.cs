using BeautyGit.Core;

static class BranchWorkflowChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var repo = await Repository.Init(dir.CreateSubdirectory("分支 工作流").FullName);
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "tag.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await Git("config", "rerere.enabled", "false");
        await repo.SetIdentity("测试", "tests@example.invalid");
        async Task<string> Save(string file, string text)
        {
            File.WriteAllText(Path.Combine(repo.Root, file), text + "\n");
            await repo.Stage(null);
            await repo.Commit(text);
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
        var first = await Save("基础.txt", "base");
        await Git("switch", "-c", "topic/source");
        await Git("mv", "基础.txt", "重命名.txt");
        await Save("feature.txt", "feature");
        var second = await Git("rev-parse", "HEAD");
        await Git("switch", "main");
        var cmp = await repo.CompareBranches("HEAD", "main", "refs/heads/topic/source", "topic/source");
        test(
            cmp.LeftCount == 0 && cmp.RightCount == 1 && cmp.Changes.Files.Any(f => f.Previous == "基础.txt" && f.Path == "重命名.txt"),
            "comparison tracks rename and exclusive commit counts"
        );
        test((await repo.FileComparison(cmp, cmp.Changes.Files.Single(f => f.Path == "feature.txt"))).Contains("+feature"), "comparison reads one file");
        var path = Path.Combine(dir.FullName, "分支.patch");
        await repo.SaveComparison(cmp, path);
        await Git("apply", "--check", path);
        test(await Refused(() => repo.SaveComparison(cmp, path)), "exported patch applies and never overwrites a file");
        var preview = await repo.PrepareMerge("main", first, "topic/source");
        test(preview.Incoming == 1 && (await repo.CheckMerge(preview)).Length == 0, "clean merge preview");
        await repo.Merge(preview, MergeMode.FastForward);
        test(await Git("rev-parse", "HEAD") == second, "merge fast forwards");
        var reversed = await repo.CompareBranches(cmp.Right, cmp.Left);
        test(reversed.LeftCount == 1 && reversed.Changes.Files.Any(f => f.Path == "feature.txt" && f.Status == 'D'), "swap comparison still uses the reviewed commits");
        test(await Refused(() => repo.Merge(preview, MergeMode.Default)), "merge rejects stale HEAD");
        await Git("switch", "-c", "forced", first);
        await repo.Merge(await repo.PrepareMerge("forced", first, "topic/source"), MergeMode.NoFastForward, "合并主题\n\n详细说明");
        test(await repo.HeadMessage() == "合并主题\n\n详细说明" && (await Git("show", "-s", "--format=%P")).Split(' ').Length == 2, "no-ff commit has two parents and edited body");
        await Git("switch", "-c", "staged", first);
        await repo.Merge(await repo.PrepareMerge("staged", first, "topic/source"), MergeMode.NoCommit);
        test((await repo.Load()).Merging && await Git("rev-parse", "HEAD") == first, "uncommitted merge can be aborted");
        await repo.Execute("abort");
        await repo.Merge(await repo.PrepareMerge("staged", first, "topic/source"), MergeMode.Squash);
        var squashed = await repo.Load();
        test(!squashed.Merging && squashed.Head == first && squashed.Changes.Any(c => c.Staged), "squash leaves a staged single-parent change");
        await repo.Commit("压缩");
        await Git("switch", "-c", "conflict", first);
        var own = await Save("feature.txt", "local");
        var clash = await repo.PrepareMerge("conflict", own, "topic/source");
        test((await repo.CheckMerge(clash)).Contains("feature.txt") && !await repo.HasLocalChanges(), "conflict forecast leaves index and files intact");
        test(await Refused(() => repo.Merge(clash, MergeMode.FastForward)), "divergent fast-forward refused");
        await repo.Merge(clash, MergeMode.Default);
        test(await repo.HasConflicts(), "real merge conflict detected");
        await repo.Execute("abort");

        await Git("switch", "-c", "edit-test", "main");
        await Save("file1", "one");
        await Save("file2", "two");
        await Save("file3", "three");
        var plan = await repo.PrepareRebase("main");
        var list = await repo.ReplayList(plan);
        var msg = "重写说明 ' & $(echo hello) \u0022quoted\u0022\n\n保留正文";
        await repo.StartRebase(
            plan,
            replay: [list[0] with { Action = ReplayAction.Reword, Message = msg }, list[1] with { Action = ReplayAction.Squash }, list[2] with { Action = ReplayAction.Edit }]
        );
        var editing = await repo.Load();
        test(editing.Rebase?.Editing == true, "edit stops on the selected commit");
        var combined = await Git("show", "-s", "--format=%B", "HEAD^");
        test(combined.Contains(msg) && combined.Contains("two") && !combined.Contains("three"), "squash combines messages with literal reword text");
        await repo.AmendRebase(editing.Rebase!, editing.Head!, "修改第三条");
        await repo.ResumeRebase((await repo.Load()).Rebase!, RebaseAction.Continue);
        test((await repo.Load()).Rebase == null && await repo.HeadMessage() == "修改第三条", "amend edit and continue");
        await Git("switch", "conflict");
        await Save("after", "after");
        var stoppedPlan = await repo.PrepareRebase("main");
        var stopList = await repo.ReplayList(stoppedPlan);
        await repo.StartRebase(stoppedPlan, replay: [stopList[0], stopList[1] with { Action = ReplayAction.Reword, Message = "冲突后的说明" }]);
        var stop = (await repo.Load()).Rebase!;
        test(stop != null && await repo.HasConflicts(), "interactive replay pauses before later reword");
        var reopened = await Repository.Open(repo.Root);
        await reopened.ResumeRebase(stop!, RebaseAction.Abort);
        test(await Git("rev-parse", "HEAD") == stoppedPlan.Head && !await reopened.HasConflicts(), "aborting reword plan restores original branch");
        await Git("switch", "-c", "rewrite-conflict");
        await repo.StartRebase(await repo.PrepareRebase("main"), replay: [stopList[0] with { Action = ReplayAction.Reword, Message = "已处理冲突的提交" }, stopList[1]]);
        var conflicted = (await reopened.Load()).Rebase!;
        File.WriteAllText(Path.Combine(repo.Root, "feature.txt"), "both\n");
        await Git("add", "--", "feature.txt");
        await reopened.ResumeRebase(conflicted, RebaseAction.Continue);
        test(
            await Git("show", "-s", "--format=%B", "HEAD^") == "已处理冲突的提交" && await repo.HeadMessage() == "after",
            "reword at a conflict survives resolution and does not affect the next commit"
        );
        await Git("switch", "conflict");
        await repo.StartRebase(stoppedPlan, replay: [stopList[0], stopList[1] with { Action = ReplayAction.Reword, Message = "冲突后的说明" }]);
        await reopened.ResumeRebase((await reopened.Load()).Rebase!, RebaseAction.Skip);
        test(await repo.HeadMessage() == "冲突后的说明", "reword survives process restart and skipped conflict");
        var deletion = await repo.PrepareDelete("edit-test");
        test(deletion.Unique > 0 && await Refused(() => repo.DeleteLocal(deletion)), "unmerged local protected by default");
        await repo.DeleteLocal(deletion, true);
        test(!(await repo.Load()).Branches.Contains("edit-test"), "explicit force delete works");
        var stale = await repo.PrepareDelete("staged");
        await Git("branch", "-f", "staged", first);
        test(await Refused(() => repo.DeleteLocal(stale, true)), "force delete protects new tip");

        var remote = dir.CreateSubdirectory("服务器 A").FullName;
        var another = dir.CreateSubdirectory("服务器 B").FullName;
        await Git("init", "--bare", "-b", "main", remote);
        await Git("init", "--bare", "-b", "main", another);
        await repo.SaveRemote(null, "one", remote);
        await repo.SaveRemote(null, "privacy", "https://example.invalid/fixture.git");
        await Git("remote", "set-url", "privacy", "https://user:fake@example.invalid/fixture.git?test=hidden");
        var masked = await repo.GetRemote("privacy");
        test(
            masked.Url == "https://example.invalid/fixture.git" && await repo.RemoteAddress("privacy") == masked.Url,
            "remote editor and copy action omit credentials and query strings"
        );
        await Git("remote", "set-url", "--add", "privacy", another);
        var multiple = await repo.GetRemote("privacy");
        test(multiple.Multiple && await Refused(() => repo.SaveRemote(multiple, "privacy", remote)), "editing cannot silently replace multiple URLs");
        await repo.RemoveRemote(multiple);
        var config = await repo.GetRemote("one");
        await repo.SaveRemote(config, "origin", another, remote);
        var saved = await repo.GetRemote("origin");
        test(saved.Url == another && saved.PushUrl == remote, "rename remote and configure independent push URL");
        await repo.SaveRemote(saved, "origin", remote);
        test((await repo.GetRemote("origin")).PushUrl == "" && await Refused(() => repo.RemoveRemote(saved)), "reset push URL and guard stale removal");
        test(
            await Refused(() => repo.SaveRemote(null, "bad", "ext::command")) && await Refused(() => repo.SaveRemote(null, "origin", another)),
            "reject invalid address and duplicate remote"
        );
        await Git("switch", "main");
        await Git("tag", "v4");
        await repo.Push(new("main", "origin", "release/latest", true, true, true));
        var pushed = await repo.Load();
        test(
            pushed.LocalRefs["main"].TrackingName == "origin/release/latest" && await Git("--git-dir", remote, "rev-parse", "v4") == second,
            "push to named remote destination, tags, upstream"
        );
        var lease = pushed.RemoteByName("origin/release/latest")!;
        test(pushed.CurrentPull() is { Remote: "origin", RemoteBranch: "refs/heads/release/latest" }, "quick pull follows differently named upstream");
        await repo.Pull("main", second, "origin", "release/latest", PullMode.FastForward, requireUpstream: true);
        await repo.Track("main", null);
        test((await repo.Load()).CurrentPull() == null, "quick pull does not guess a branch without tracking");
        test(await Refused(() => repo.Pull("main", second, "origin", "release/latest", PullMode.FastForward, requireUpstream: true)), "queued pull refuses a changed upstream");
        await repo.Track("main", "origin/release/latest");
        await Git("update-ref", "-d", "refs/remotes/origin/release/latest");
        test((await repo.Load()).CurrentPull() == null, "quick pull requests a source after upstream pruning");
        await Git("update-ref", "refs/remotes/origin/release/latest", second);
        await Git("--git-dir", remote, "update-ref", "-d", "refs/heads/release/latest");
        var missing = false;
        try
        {
            await repo.Pull("main", second, "origin", "release/latest", PullMode.FastForward, requireUpstream: true);
        }
        catch (PullSourceUnavailableException)
        {
            missing = true;
        }
        test(missing && await Git("rev-parse", "HEAD") == second, "server-side deletion requests a new source without changing HEAD");
        await Git("--git-dir", remote, "update-ref", "refs/heads/release/latest", second);
        await repo.Push(new("staged", "origin", "release/latest", Lease: lease));
        test(await Git("--git-dir", remote, "rev-parse", "refs/heads/release/latest") == first, "force-with-lease permits reviewed non-fast-forward");
        var old = (await repo.Load()).RemoteByName("origin/release/latest")!;
        await Git("push", remote, "main:refs/heads/release/latest");
        test(
            await Refused(() => repo.Push(new("staged", "origin", "release/latest", Lease: old)))
                && await Git("--git-dir", remote, "rev-parse", "refs/heads/release/latest") == second,
            "force-with-lease rejects unseen server changes"
        );
        await Git("switch", "-c", "diverged", first);
        var unique = await Save("unique", "work");
        await Git("branch", "for-merge");
        test(await Refused(() => repo.Pull("diverged", unique, "origin", "release/latest", PullMode.FastForward)), "pull fast forward only rejects divergence");
        File.AppendAllText(Path.Combine(repo.Root, "unique"), "dirty\n");
        await repo.Pull("diverged", unique, "origin", "release/latest", PullMode.Rebase, true);
        test(await Git("rev-parse", "HEAD^") == second && await repo.HasLocalChanges(), "rebase pull restores auto-stashed work");
        await Git("restore", "--", "unique");
        await Git("switch", "for-merge");
        await repo.Pull("for-merge", unique, "origin", "release/latest", PullMode.Merge);
        test((await Git("show", "-s", "--format=%P")).Split(' ').Length == 2, "merge pull creates a merge on divergence");
        await repo.RemoveRemote(await repo.GetRemote("origin"));
        test((await repo.Load()).Remotes.Length == 0 && await Git("--git-dir", remote, "rev-parse", "refs/heads/release/latest") == second, "remove remote only in local config");
    }
}
