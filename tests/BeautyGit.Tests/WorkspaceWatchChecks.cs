using BeautyGit.Core;

static class WorkspaceWatchChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var repo = await Repository.Init(dir.CreateSubdirectory("工作区 监听").FullName);
        async Task Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await repo.SetIdentity("Test", "test@example.invalid");
        const string path = "src/界面 a.cs";
        Directory.CreateDirectory(Path.Combine(repo.Root, "src"));
        var file = repo.WorkPath(path);
        File.WriteAllText(file, "one\n");
        File.WriteAllText(repo.WorkPath(".gitignore"), "*.ignored\n");
        await repo.Stage(null);
        await repo.Commit("initial");

        static async Task<bool> Notified(WorkspaceWatch watch, long version)
        {
            for (int i = 0; watch.Version == version && i < 100; i++)
                await Task.Delay(30);
            return watch.Version > version;
        }
        using var monitor = repo.WatchWorkspace();
        var start = monitor.Version;
        File.WriteAllText(file, "two\n");
        test(await Notified(monitor, start) && (await repo.ReadChanges()).Single() is { Path: path, Unstaged: true }, "external save triggers status for nested Unicode path");
        var changes = await repo.ReadChanges();
        File.WriteAllText(file, "three\n");
        test(Enumerable.SequenceEqual(changes, await repo.ReadChanges()) && (await repo.Diff(changes.Single(), false)).Contains("+three"), "same status, new patch");
        await Task.Delay(200);
        start = monitor.Version;
        await Git("add", "--", path);
        test(await Notified(monitor, start) && (await repo.ReadChanges()).Single() is { Staged: true, Unstaged: false }, "external Git add signals index replacement");
        File.WriteAllText(file, "four\n");
        File.WriteAllText(repo.WorkPath("out.ignored"), "output");
        File.WriteAllText(repo.WorkPath("new.txt"), "new");
        changes = await repo.ReadChanges();
        test(changes.Length == 2 && changes.Any(x => x.Staged && x.Unstaged) && changes.Any(x => x.Index == '?'), "mixed status and untracked entries respect ignore rules");
        var fresh = await repo.Load();
        test(Enumerable.SequenceEqual(changes, fresh.Changes), "live status agrees with full refresh");
        int logged = 0;
        void Record(GitCommandEntry entry) => Interlocked.Increment(ref logged);
        repo.CommandLogged += Record;
        var warm = await repo.Preload(default);
        test(
            warm.Head == fresh.Head
                && warm.Branch == fresh.Branch
                && warm.Changes.SequenceEqual(changes)
                && warm.History.Select(r => r.Id).SequenceEqual(fresh.History.Select(r => r.Id))
                && logged == 0,
            "a local tab preload returns working state and history without foreground log entries"
        );
        bool cancelled = false;
        try
        {
            await repo.Preload(new CancellationToken(true));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        test(cancelled && logged == 0, "cancel a tab preload without affecting active commands");
        await repo.ReadChanges();
        repo.CommandLogged -= Record;
        test(logged == 1, "foreground command logging survives a preload");
        await Task.Delay(200);
        start = monitor.Version;
        File.Move(repo.WorkPath("new.txt"), repo.WorkPath("moved.txt"));
        test(await Notified(monitor, start) && (await repo.ReadChanges()).Any(c => c.Path == "moved.txt"), "external file rename");
        File.Delete(file);
        test((await repo.ReadChanges()).Any(c => c.Path == path && c.Tree == 'D'), "deletion after staging");
        var other = dir.CreateSubdirectory("linked worktree").FullName;
        await Git("worktree", "add", "-b", "other", other, "HEAD");
        var linked = await Repository.Open(other);
        using var linkedWatch = linked.WatchWorkspace();
        await linked.Unstage(null);
        File.WriteAllText(linked.WorkPath(path), "five\n");
        await Task.Delay(250);
        start = linkedWatch.Version;
        await linked.Stage(null);
        test(await Notified(linkedWatch, start) && (await linked.ReadChanges()).Single().Staged, "observe index outside linked worktree");
        await Task.Delay(250);
        start = linkedWatch.Version;
        await linked.ReadChanges();
        await Task.Delay(250);
        test(linkedWatch.Version == start, "read-only status does not cause a watch loop");
        linkedWatch.Dispose();
        start = linkedWatch.Version;
        File.WriteAllText(linked.WorkPath(path), "six\n");
        await Task.Delay(250);
        test(linkedWatch.Version == start, "disposed monitor stops receiving events");
    }
}
