using BeautyGit.Core;

static class RemoteChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        var groups = RemoteTree.Build(
            ["team", "team/upstream", "empty"],
            [("team/upstream/feature/customer/服务", "1"), ("team/main", "2"), ("team/master", "3"), ("team/abc", "4")]
        );
        test(
            groups[0].Nodes.Select(n => n.Name).SequenceEqual(["master", "main", "abc"])
                && groups[1].Nodes.Single().Leaves().Single() == "feature/customer/服务"
                && groups[2].Nodes.Length == 0,
            "longest remote prefix, stable primary branches, nested folders and empty remote"
        );

        var repo = await Repository.Init(root.CreateSubdirectory("远程分支").FullName);
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "tag.gpgsign", "false");
        await repo.SetIdentity("测试", "remote@example.invalid");
        var bare = root.CreateSubdirectory("团队上游").FullName;
        await Git("init", "--bare", "-b", "main", bare);
        await Git("remote", "add", "origin", bare);
        await Git("remote", "add", "upstream", bare);
        const string topic = "feature/customer/客服消息";
        const string name = "origin/" + topic;
        async Task<string> Save(string text)
        {
            File.WriteAllText(Path.Combine(repo.Root, text + ".txt"), text);
            await repo.Stage(null);
            await repo.Commit(text);
            return await Git("rev-parse", "HEAD");
        }
        string first = await Save("基础");
        await Git("branch", name);
        await Git("branch", topic);
        await Git("switch", "-c", "publisher");
        string published = await Save("远程");
        await Git("push", "origin", "main", "HEAD:refs/heads/" + topic);
        await Git("remote", "set-head", "origin", "main");
        await Git("switch", "main");
        await repo.FetchRemote("upstream", default);
        var s = await repo.Load();
        var origin = s.RemoteTrees.Single(t => t.Name == "origin");
        var branch = origin.Branches[topic];
        test(
            origin.Branches.Count == 2
                && origin.Nodes.First().Name == "main"
                && s.RemoteTrees.Last().Branches.Count == 2
                && branch.Tip == published
                && branch.FullName == name
                && branch.TrackedLocal(s) == null,
            "offline refs grouped per remote, no symbolic HEAD or false local tracking"
        );
        test(
            s.RemoteByName(name) == branch && s.RemoteByName("upstream/" + topic)?.Remote == "upstream" && s.RemoteByName(topic) == null,
            "history context menus resolve exact remote names"
        );
        await repo.SetBranchDescription(name, "本地说明");
        await repo.SetBranchDescription(name, "远程说明", true);
        test(
            await repo.BranchDescription(name, true) == "远程说明" && await repo.BranchDescription(name) == "本地说明",
            "descriptions of identically named local and remote branches are isolated"
        );
        await Git("remote", "add", "sample", "https://demo:sample@example.invalid/repo.git?key=example");
        test(await repo.RemoteAddress("sample") == "https://example.invalid/repo.git", "remote address excludes credentials and query parameters");
        await Git("remote", "remove", "sample");
        var remoteHit = await repo.LocateBranch(name, [], 0, remote: true);
        var localHit = await repo.LocateBranch(name, s.History, 0);
        test(
            remoteHit.Items[remoteHit.Index].Id == published
                && localHit.Items[localHit.Index].Id == first
                && s.History.Single(r => r.Id == published).Labels.Any(l => l.Remote && l.Name == name)
                && s.History.Single(r => r.Id == first).Labels.Any(l => !l.Remote && l.Name == name)
                && s.History.All(r => !r.Refs.Contains("origin/HEAD")),
            "history badges and navigation distinguish identically named local and remote refs"
        );
        test((await repo.CompareRefs("HEAD", branch.Reference)).Contains("远程.txt"), "compare remote against HEAD");
        await repo.EditBranch("new", name, "from-remote", true);
        await repo.EditBranch("tag", name, "from-tip", true);
        test(await Git("rev-parse", "from-remote") == published && await Git("rev-parse", "from-tip") == published, "create branch and tag at selected remote tip");
        string archive = Path.Combine(root.FullName, "remote-export.zip");
        await repo.ArchiveBranch(name, archive, default, true);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(archive))
            test(zip.GetEntry("远程.txt") != null, "archive uses qualified remote ref");
        bool blocked = false;
        try
        {
            await repo.CheckoutRemote(branch, topic, default);
        }
        catch (InvalidOperationException)
        {
            blocked = true;
        }
        test(
            blocked && await Git("rev-parse", "refs/heads/" + topic) == first && await Git("branch", "--show-current") == "main",
            "checkout never resets an unrelated existing local"
        );
        await repo.CheckoutRemote(branch, "track/customer", default);
        var tracked = await repo.Load();
        test(
            tracked.Head == published && tracked.Branch == "track/customer" && branch.TrackedLocal(tracked) == tracked.Branch,
            "create and find named tracking local, no detached HEAD"
        );
        string folder = root.CreateSubdirectory("remote-tree").FullName;
        await repo.CheckoutRemote(branch, "tree/customer", default, folder);
        var other = await (await Repository.Open(folder)).Load();
        test(
            other.Branch == "tree/customer" && other.LocalRefs[other.Branch].Upstream == branch.Reference && await Git("branch", "--show-current") == "track/customer",
            "remote checkout into an independent tracking worktree"
        );
        await Git("switch", "main");
        await Git("branch", "for-rebase");
        await repo.IntegrateRemote(branch, "main", false, default);
        test(await Git("rev-parse", "refs/heads/main") == published, "merge selected remote into local");
        await Git("switch", "for-rebase");
        await Save("独立修改");
        var plan = await repo.PrepareRebase(name, remote: true);
        test(plan.Remote && plan.Onto == published && plan.LocalCount == 1 && plan.TargetCount == 1, "remote rebase preview against same-name local collision");
        await repo.StartRebase(plan, replay: await repo.ReplayList(plan));
        test(await Git("rev-parse", "HEAD^") == published && await Git("rev-parse", "refs/heads/" + name) == first, "interactive rebase onto remote tip keeps same-name local");
        await Git("switch", "publisher");
        string updated = await Save("更新");
        await Git("push", bare, "HEAD:" + branch.Source);
        blocked = false;
        try
        {
            await repo.DeleteRemoteBranch(branch, default);
        }
        catch (InvalidOperationException)
        {
            blocked = true;
        }
        test(blocked && await Git("--git-dir", bare, "rev-parse", branch.Source) == updated, "remote delete lease rejects an unseen update");
        await repo.FetchRemoteBranch(branch, default);
        test(
            await Git("rev-parse", branch.Reference) == updated && await Git("rev-parse", "refs/remotes/upstream/" + topic) == published,
            "targeted fetch updates only selected remote"
        );
        await Git("switch", "main");
        await repo.IntegrateRemote(branch, "main", true, default);
        test(await Git("rev-parse", "HEAD") == updated, "ff-only pull uses the selected remote and source ref");
        var fresh = (await repo.Load()).RemoteTrees.First().Branches[topic];
        await repo.DeleteRemoteBranch(fresh, default);
        await repo.PruneRemote("upstream", default);
        test(
            (await repo.Load()).RemoteTrees.All(t => !t.Branches.ContainsKey(topic)) && await Git("rev-parse", "refs/heads/" + topic) == first,
            "delete and prune remove only remote refs, preserving local branches"
        );
    }
}
