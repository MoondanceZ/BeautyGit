using BeautyGit.Core;

static class WorktreeRemovalChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        var source = await Repository.Init(root.CreateSubdirectory("checkout-removal").FullName);
        var folder = Path.Combine(root.FullName, "linked folder");
        var bare = root.CreateSubdirectory("checkout-upstream.git").FullName;
        async Task<string> Git(params string[] args) => (await Runner.Run(source.Root, "git", args)).Require();
        async Task<bool> Exists(string name) => (await Runner.Run(source.Root, "git", ["show-ref", "--verify", "--quiet", "refs/heads/" + name])).Code == 0;
        async Task<WorktreeRemovalPlan> Review() => await source.PrepareWorktreeRemoval((await source.Worktrees()).Single(t => !t.Main));
        async Task<bool> Blocked(WorktreeRemovalPlan plan, WorktreeRemovalOptions options)
        {
            try
            {
                await source.RemoveWorktree(plan, options);
                return false;
            }
            catch (InvalidOperationException)
            {
                return Directory.Exists(folder);
            }
        }

        await source.SetIdentity("Worktrees", "worktree@example.invalid");
        await Git("config", "commit.gpgsign", "false");
        await Git("init", "--bare", bare);
        await Git("remote", "add", "origin", bare);
        File.WriteAllText(source.WorkPath(".gitignore"), "build/\n");
        await source.Stage(null);
        await source.Commit("base");
        await source.CreateWorktree("topic", folder, true);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "build")).FullName, "output"), "ignored");
        var clean = await Review();
        test(clean is { Changes: 0, Local.Unique: 0, Remote: null } && await Blocked(clean, new(DeleteRemote: true)), "ignored output needs no force and no upstream is inferred");
        await source.RemoveWorktree(clean, new());
        test(!Directory.Exists(folder) && await Exists("topic"), "default removal deletes the entire ignored directory and preserves the branch");

        await source.CreateWorktree("topic", folder, false);
        await Git("-C", folder, "commit", "--allow-empty", "-m", "ahead");
        await Git("push", "-u", "origin", "topic:review");
        var dirty = Path.Combine(folder, "new.txt");
        File.WriteAllText(dirty, "one");
        var plan = await Review();
        test(plan is { Changes: 1, Local.Unique: 1, Remote.FullName: "origin/review" }, "worktree review resolves the configured upstream and unmerged commit count");
        test(await Blocked(plan, new()) && await Blocked(plan, new(DeleteLocal: true, ForceChanges: true)), "file loss and unmerged branch deletion need separate consent");
        var all = new WorktreeRemovalOptions(true, true, true, true);
        File.WriteAllText(dirty, "two");
        test(await Blocked(plan, all) && File.Exists(dirty), "same-size edits after review stop forced worktree removal");
        await Git("-C", folder, "add", "new.txt");
        var staged = await Review();
        File.WriteAllText(dirty, "three");
        await Git("-C", folder, "add", "new.txt");
        test(await Blocked(staged, all), "restaged content invalidates worktree removal");
        var ready = await Review();
        await Git("remote", "set-url", "--push", "origin", bare + "-other");
        test(await Blocked(ready, all), "changed push destination stops removal before deleting files");
        await Git("remote", "set-url", "--push", "origin", bare);
        var done = await source.RemoveWorktree(ready, all);
        test(
            done is { LocalDeleted: true, Error: null } && !Directory.Exists(folder) && !await Exists("topic") && (await Git("ls-remote", "--heads", "origin")).Length == 0,
            "confirmed cleanup deletes checkout, local and differently named upstream"
        );

        await source.CreateWorktree("keep-local", folder, true);
        await Git("push", "-u", "origin", "keep-local");
        var remoteOnly = await source.RemoveWorktree(await Review(), new(DeleteRemote: true));
        test(
            remoteOnly is { LocalDeleted: false, Error: null } && await Exists("keep-local") && (await Git("ls-remote", "--heads", "origin")).Length == 0,
            "remote removal is independent of local branch removal"
        );
        await source.CreateWorktree("merged", folder, true);
        await Git("push", "-u", "origin", "merged");
        var stale = await Review();
        await Git("-C", folder, "commit", "--allow-empty", "-m", "newer");
        await Git("branch", "newer", "merged");
        await Git("-C", folder, "reset", "--soft", "HEAD^");
        await Git("push", bare, "newer:merged");
        var partial = await source.RemoveWorktree(stale, new(DeleteLocal: true, DeleteRemote: true));
        test(
            partial is { LocalDeleted: true, Error: not null }
                && !Directory.Exists(folder)
                && (await Git("ls-remote", "--heads", "origin")).StartsWith((await Git("rev-parse", "newer")).Trim()),
            "stale remote lease reports partial completion and preserves server changes"
        );
        await Git("worktree", "add", "--detach", folder, "HEAD");
        var detached = await Review();
        test(detached is { Local: null, Remote: null } && await Blocked(detached, new(DeleteLocal: true)), "detached worktree has no branch targets");
        await source.RemoveWorktree(detached, new());
    }
}
