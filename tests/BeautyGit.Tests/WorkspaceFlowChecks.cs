using BeautyGit.Core;

static class WorkspaceFlowChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        async Task<Repository> Create(string folder)
        {
            var source = await Repository.Init(root.CreateSubdirectory(folder).FullName);
            await source.SetIdentity("作者 A", "workspace@example.invalid");
            await Git(source, "config", "core.autocrlf", "false");
            await Git(source, "config", "commit.gpgsign", "false");
            await Git(source, "config", "core.hooksPath", Path.Combine(root.FullName, "empty-hooks"));
            return source;
        }
        static async Task<string> Git(Repository source, params string[] args) => (await Runner.Run(source.Root, "git", args)).Require();
        static async Task<bool> Rejected(Func<Task> action)
        {
            try
            {
                await action();
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
        var repo = await Create("flow tests");
        const string name = "多行 file.cs";
        var path = repo.WorkPath(name);
        var original = string.Join("\r\n", Enumerable.Range(1, 48).Select(i => "line " + i));
        File.WriteAllText(path, original);
        await repo.Stage(null);
        await repo.Commit("早期提交: unique-key");
        var initial = await repo.Load();
        await repo.CheckCommitSnapshot(initial);
        var updated = original.Replace("line 3\r\n", "first\r\nsecond\r\n").Replace("line 48", "last");
        File.WriteAllText(path, updated);
        await repo.CheckCommitSnapshot(initial);
        var file = (await repo.ReadChanges()).Single();
        var preview = await repo.Diff(file, false);
        await repo.StageLines(file, false, preview, [0, 1, 3, 4]);
        var subset = updated.Replace("second\r\n", "");
        test(await Git(repo, "show", ":" + name) == subset && File.ReadAllText(path) == updated, "selected lines across hunks preserve CRLF and no final newline");
        test(await Rejected(() => repo.StageLines(file, false, preview, [2])), "stale selection rejected");
        var staged = await repo.Load();
        var both = staged.Changes.Single();
        await repo.CheckCommitSnapshot(staged);
        await repo.StageLines(both, true, await repo.Diff(both, true), [0, 1]);
        test(await Git(repo, "show", ":" + name) == original.Replace("line 48", "last"), "reverse selected lines leave other staged hunk alone");
        test(await Rejected(() => repo.CheckCommitSnapshot(staged)), "same file and status, different staged blob blocks commit");
        await repo.Stage(null);
        await repo.Commit("second");
        test(await Rejected(() => repo.CheckCommitSnapshot(initial)), "moved HEAD invalidates reviewed commit");
        var head = (await Git(repo, "rev-parse", "HEAD")).Trim();
        var history = new System.Text.StringBuilder();
        for (var i = 1; i <= 85; i++)
            history.Append(
                $"commit refs/heads/more\ncommitter History Test <other@example.invalid> {1900000000 + i} +0000\ndata 5\nextra\n" + (i == 1 ? "from " + head + "\n" : "") + "\n"
            );
        (await Runner.Run(repo.Root, "git", ["fast-import", "--quiet"], history.ToString())).Require();
        test(
            !(await repo.History()).Any(r => r.Id == initial.Head)
                && (await repo.SearchHistory("UNIQUE-key")).Single().Id == initial.Head
                && (await repo.SearchHistory(initial.Head![..11])).Single().Id == initial.Head,
            "search title and hash past first history page"
        );
        test((await repo.SearchHistory("作者 A")).Length == 2 && (await repo.SearchHistory("workspace@example")).Length == 2, "search author and email");
        using (var cancel = new CancellationTokenSource())
        {
            cancel.Cancel();
            try
            {
                await repo.SearchHistory("extra", cancel.Token);
                test(false, "cancelled search");
            }
            catch (OperationCanceledException)
            {
                test(true, "cancelled search");
            }
        }
        var folder = Path.Combine(root.FullName, "新建 worktree");
        var only = (await repo.Load()).Worktrees.Single();
        test(only.Main && only.Current && only.Folder == repo.Root && only.Branch == "main", "standalone checkout remains visible");
        await repo.CreateWorktree("feature/demo", folder, true);
        var tree = (await repo.Worktrees()).Single(w => !w.Main);
        test(tree.Branch == "feature/demo" && !tree.Current && (await repo.Worktrees()).Single(t => t.Main).Current, "worktree porcelain parses Unicode directory and identities");
        var secondary = await Repository.Open(folder);
        var active = (await secondary.Load()).Worktrees.Single(w => w.Current);
        test(active == tree with { Current = true } && await Rejected(() => secondary.ManageWorktree(active, "remove")), "linked snapshot protects its current checkout");
        test(await Rejected(() => repo.ManageWorktree(tree, "prune")), "cannot clean up a live worktree");
        await repo.ManageWorktree(tree, "lock");
        var locked = (await repo.Worktrees()).Single(w => !w.Main);
        test(locked.Locked && await Rejected(() => repo.ManageWorktree(tree, "remove")), "locked or changed worktree protected");
        test((await repo.ReloadReferences(await repo.Load())).Worktrees.Contains(locked), "sidebar refresh includes locked worktrees");
        await repo.ManageWorktree(locked, "unlock");
        var local = Path.Combine(folder, "local.tmp");
        File.WriteAllText(local, "keep");
        test(await Rejected(() => repo.ManageWorktree(tree, "remove")) && File.Exists(local), "worktree with untracked data protected");
        File.Delete(local);
        await repo.ManageWorktree(tree, "remove");
        test(!Directory.Exists(folder) && (await repo.Worktrees()).Length == 1, "clean linked worktree removal");
        await repo.CreateWorktree("feature/demo", folder, false);
        var moved = Path.Combine(root.FullName, "moved");
        Directory.Move(folder, moved);
        var missing = (await repo.Load()).Worktrees.Single(w => !w.Main);
        test(missing.Missing && missing.Prunable && await Rejected(() => repo.ManageWorktree(missing, "remove")), "missing worktrees only allow explicit cleanup");
        Directory.Move(moved, folder);
        test(await Rejected(() => repo.ManageWorktree(missing, "prune")) && Directory.Exists(folder), "reconnected worktree survives stale cleanup confirmation");
        Directory.Move(folder, moved);
        await repo.ManageWorktree(missing, "prune");
        var cleaned = await repo.Load();
        test(
            cleaned.Worktrees.Length == 1 && cleaned.LocalRefs["feature/demo"].Worktree == "" && Directory.Exists(moved),
            "cleaning a stale record preserves the branch and moved files"
        );
        var child = await Create("child-library");
        File.WriteAllText(child.WorkPath("readme.md"), "module");
        await child.Stage(null);
        await child.Commit("module");
        // Only this fixture may clone a local path. Never loosen the user's Git configuration.
        var key = Environment.GetEnvironmentVariable("GIT_ALLOW_PROTOCOL");
        try
        {
            Environment.SetEnvironmentVariable("GIT_ALLOW_PROTOCOL", "file");
            await repo.AddSubmodule(child.Root, "libs/模块 A");
            var module = (await repo.Submodules()).Single();
            test(module.Head == module.Target && module.Path == "libs/模块 A", "add and inspect submodule with spaces");
            await repo.UpdateSubmodule(module, true);
            await repo.Commit("register module");
            await Git(repo, "submodule", "deinit", "--", module.Path);
            var empty = (await repo.Submodules()).Single();
            test(empty.Head == null && await Rejected(() => repo.UpdateSubmodule(module, false)), "reject stale submodule operation");
            await repo.UpdateSubmodule(empty, false);
            test((await repo.Submodules()).Single() == module, "initialize submodule at index target");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_ALLOW_PROTOCOL", key);
        }
    }
}
