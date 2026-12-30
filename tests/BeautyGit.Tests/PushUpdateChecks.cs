using BeautyGit.Core;

static class PushUpdateChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var root = dir.CreateSubdirectory("推送与更新");
        var repo = await Repository.Init(Path.Combine(root.FullName, "local"));
        string bare = Path.Combine(root.FullName, "server.git");
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        async Task<bool> Refused(Func<Task> operation)
        {
            try
            {
                await operation();
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
        async Task Configure(Repository r)
        {
            await r.SetIdentity("测试", "sync@example.invalid");
            foreach (var (key, value) in new[] { ("core.autocrlf", "false"), ("commit.gpgsign", "false"), ("core.hooksPath", Path.Combine(root.FullName, "nohooks")) })
                (await Runner.Run(r.Root, "git", ["config", key, value])).Require();
        }
        async Task Write(Repository r, string file, string text)
        {
            File.WriteAllText(Path.Combine(r.Root, file), text + "\n");
            await r.Stage(null);
            await r.Commit(text);
        }
        await Configure(repo);
        await Write(repo, "common.txt", "base");
        await Git("init", "--bare", "-b", "team/dev", bare);
        await Git("remote", "add", "team", bare);
        var opts = new PushOptions("main", "team", "team/dev", CheckSubmodules: true);
        await repo.Push(opts with { SetUpstream = true });
        var state = await repo.Load();
        test(
            state.CurrentPush() == new PushOptions("main", "team", "team/dev", LocalTip: state.Head),
            "commit and push proposes the real upstream even when remote and branch names differ"
        );
        var other = await Repository.Init(Path.Combine(root.FullName, "peer"));
        await Configure(other);
        await other.SaveRemote(null, "origin", bare);
        await other.FetchRemote("origin", default);
        await other.CheckoutRemote((await other.Load()).RemoteByName("origin/team/dev")!, "team/dev", default);
        async Task<string> Incoming(string file, string value)
        {
            (await Runner.Run(other.Root, "git", ["pull", "--no-rebase", "--ff-only"])).Require();
            await Write(other, file, value);
            await other.Push(new("team/dev", "origin", "team/dev"));
            return await Server();
        }
        Task<string> Server() => Git("--git-dir", bare, "rev-parse", "refs/heads/team/dev");
        async Task<RejectedPush> Rejected() => await repo.PushOrRequestUpdate(opts) ?? throw new Exception("Expected a non-fast-forward rejection.");

        await Write(repo, "one.txt", "one");
        test(await repo.PushOrRequestUpdate(opts) == null && await Server() == await Git("rev-parse", "HEAD"), "ordinary push uses explicit differently named upstream");
        string incoming = await Incoming("remote.txt", "remote");
        await Write(repo, "one.txt", "local 1");
        await Write(repo, "two.txt", "local 2");
        string local = await Git("rev-parse", "HEAD");
        var pending = await Rejected();
        test(
            pending.Options.LocalTip == local && await Server() == incoming && await Git("rev-parse", "HEAD") == local && await Git("rev-parse", "@{u}") != incoming,
            "asking leaves the branch and tracking ref alone"
        );
        test(
            await Refused(() => repo.PushOrRequestUpdate(opts with { SetUpstream = true })) && await Refused(() => repo.PushOrRequestUpdate(opts with { IncludeTags = true })),
            "no update on first publication or tag pushes"
        );
        await Git("switch", "-c", "elsewhere");
        test(
            await Refused(() => repo.UpdateAndRetry(pending, PullMode.Rebase)) && await Refused(() => repo.PushOrRequestUpdate(opts)),
            "changing branches cancels automatic update"
        );
        await Git("switch", "main");
        await Git("config", "remote.team.pushurl", Path.Combine(root.FullName, "alternate"));
        test(await Refused(() => repo.UpdateAndRetry(pending, PullMode.Rebase)), "changed push URL invalidates confirmation");
        await Git("config", "--unset", "remote.team.pushurl");
        string dirty = Path.Combine(repo.Root, "common.txt");
        File.WriteAllText(dirty, "my draft\n");
        test(
            await Refused(() => repo.UpdateAndRetry(pending, PullMode.Rebase)) && await Git("rev-parse", "HEAD") == local,
            "uncommitted edits stop update unless autostash is enabled"
        );
        test(
            await repo.UpdateAndRetry(pending, PullMode.Rebase, true)
                && await Server() == await Git("rev-parse", "HEAD")
                && await Git("rev-parse", "HEAD~2") == incoming
                && await Git("log", "-1", "--format=%s") == "local 2"
                && File.ReadAllText(dirty) == "my draft\n",
            "fetch first, replay two commits, restore edits and retry normal push"
        );
        await Git("restore", "--", "common.txt");
        incoming = await Incoming("remote.txt", "second");
        await repo.FetchRemote("team", default);
        await Write(repo, "one.txt", "third");
        local = await Git("rev-parse", "HEAD");
        test(
            await repo.UpdateAndRetry(await Rejected(), PullMode.Merge)
                && await Server() == await Git("rev-parse", "HEAD")
                && await Git("log", "-1", "--format=%P") == local + " " + incoming,
            "already fetched non-fast-forward supports merging"
        );

        incoming = await Incoming("common.txt", "incoming conflict");
        await Write(repo, "common.txt", "my conflict");
        local = await Git("rev-parse", "HEAD");
        test(!await repo.UpdateAndRetry(await Rejected(), PullMode.Rebase) && await repo.HasConflicts() && await Server() == incoming, "conflict pauses rebase without pushing");
        await repo.ResumeRebase((await repo.Load()).Rebase!, RebaseAction.Abort);
        test(await Git("rev-parse", "HEAD") == local, "aborting an auto-update restores the local commit");
        await Git("reset", "--hard", incoming);
        incoming = await Incoming("common.txt", "incoming draft conflict");
        await Write(repo, "two.txt", "safe");
        File.WriteAllText(dirty, "draft conflict\n");
        test(
            !await repo.UpdateAndRetry(await Rejected(), PullMode.Rebase, true)
                && await repo.HasConflicts()
                && (await repo.ReadStashes()).Length == 1
                && await Server() == incoming,
            "autostash restore conflict stops even after successful rebase"
        );
        await Git("reset", "--hard", "HEAD");
        await repo.Push(opts);

        incoming = await Incoming("remote.txt", "before retry");
        await Write(repo, "hook.txt", "denied");
        pending = await Rejected();
        string hook = Path.Combine(bare, "hooks", "pre-receive");
        await Git("--git-dir", bare, "config", "core.hooksPath", Path.GetDirectoryName(hook)!);
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "#!/bin/sh\necho 'non-fast-forward (fetch first)' >&2\nexit 1\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        int attempts = 0;
        repo.Record = line =>
        {
            if (line.Contains("git push "))
                attempts++;
        };
        test(
            await Refused(() => repo.UpdateAndRetry(pending, PullMode.Rebase)) && attempts == 1 && await Server() == incoming,
            "retry is bounded and never forces a rejected push"
        );
        test(await Refused(() => repo.PushOrRequestUpdate(opts)), "server rejection cannot trigger update from stderr text");
    }
}
