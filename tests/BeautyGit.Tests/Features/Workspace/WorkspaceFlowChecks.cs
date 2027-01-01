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
        test(Projects.Paths.Equals(repo.CommonDirectory, secondary.CommonDirectory), "linked worktrees share a Git directory for write coordination");
        test(
            (await RepoSummary.Read(folder, default)).IsLinkedWorktree && !(await RepoSummary.Read(repo.Root, default)).IsLinkedWorktree,
            "tab summaries distinguish linked and main worktrees"
        );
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
        var nested = await Create("worktree defaults");
        var ignoreFile = nested.WorkPath(".gitignore");
        File.WriteAllText(ignoreFile, "/.worktrees/already-ignored/\n");
        await nested.Stage(null);
        await nested.Commit("initial");
        var profilePath = Path.Combine(root.FullName, "worktree-profile.json");
        File.WriteAllText(profilePath, "{}");
        var profile = Preferences.Load(profilePath);
        var container = Repository.ResolveWorktreeDirectory(nested.Root, profile.WorktreeDirectory);
        var suggested = Repository.DefaultWorktreeFolder(container, "feature/登录");
        test(suggested == Path.Combine(nested.Root, ".worktrees", "feature-登录") && !Directory.Exists(container), "old profiles suggest .worktrees without writing on preview");
        var edit = profile.SettingsDraft();
        edit.WorktreeDirectory = "  builds/[team] trees  ";
        test(profile.WorktreeDirectory == ".worktrees", "editing a worktree location leaves saved preferences untouched");
        profile.SaveSettings(edit, TabSession.Empty, profilePath);
        var customBase = Repository.ResolveWorktreeDirectory(nested.Root, Preferences.Load(profilePath).WorktreeDirectory);
        test(customBase == Path.Combine(nested.Root, "builds", "[team] trees"), "persist a trimmed path relative to the repository");
        edit.WorktreeDirectory = " ";
        profile.SaveSettings(edit, TabSession.Empty, profilePath);
        test(Preferences.Load(profilePath).WorktreeDirectory == ".worktrees", "blank worktree directory restores default");
        var existingTrees = await nested.Worktrees();
        var excludes = (await Git(nested, "rev-parse", "--path-format=absolute", "--git-path", "info/exclude")).Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(excludes)!);
        File.WriteAllText(excludes, "/existing-rule");
        await nested.CreateWorktree("feature/登录", suggested, true);
        test(await nested.TryExcludeWorktree(suggested, existingTrees) && !await nested.HasLocalChanges(), "default worktree stays out of the parent status");
        var saved = File.ReadAllText(excludes);
        test(
            saved.StartsWith("/existing-rule\n") && await nested.TryExcludeWorktree(suggested, existingTrees) && File.ReadAllText(excludes) == saved,
            "local exclude preserves existing rules and does not duplicate"
        );
        File.WriteAllText(Path.Combine(container, "keep.txt"), "visible");
        test((await nested.ReadWorkspace()).Changes.Single().Path == ".worktrees/keep.txt", "unrelated files in .worktrees remain visible");
        var alreadyIgnored = Repository.DefaultWorktreeFolder(container, "already-ignored");
        await nested.CreateWorktree("already-ignored", alreadyIgnored, true);
        test(
            await nested.TryExcludeWorktree(alreadyIgnored, existingTrees)
                && File.ReadAllText(excludes) == saved
                && File.ReadAllText(ignoreFile) == "/.worktrees/already-ignored/\n",
            "honor existing project ignore rules without edits"
        );
        var external = Path.Combine(root.FullName, "external trees");
        var outside = Repository.DefaultWorktreeFolder(Repository.ResolveWorktreeDirectory(nested.Root, external), "external");
        await nested.CreateWorktree("external", outside, true);
        test(
            outside == Path.Combine(external, "external") && await nested.TryExcludeWorktree(outside, existingTrees) && File.ReadAllText(excludes) == saved,
            "external worktrees do not change excludes"
        );
        var fromLinked = await Repository.Open(outside);
        var entries = await fromLinked.Worktrees();
        var customTree = Repository.DefaultWorktreeFolder(customBase, "custom/branch");
        await fromLinked.CreateWorktree("custom/branch", customTree, true);
        test(await fromLinked.TryExcludeWorktree(customTree, entries), "ignore the actual checkout created from another worktree");
        await Git(nested, "add", ".");
        test(
            (await Git(nested, "diff", "--cached", "--name-only")).Trim() == ".worktrees/keep.txt",
            "git add skips nested worktrees without hiding siblings or changing .gitignore"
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
            var configPath = repo.WorkPath(".gitmodules");
            var originalConfig = File.ReadAllBytes(configPath);
            await Git(repo, "config", "--file", ".gitmodules", $"submodule.{module.Path}.url", "https://demo:example@example.invalid/repo.git?key=value");
            test((await repo.Submodules()).Single().Url == "https://example.invalid/repo.git", "module address hides credentials and query parameters");
            File.WriteAllBytes(configPath, originalConfig);
            await repo.UpdateSubmodule(module, true);
            await repo.Commit("register module");
            test(module.Url.Length > 0 && (await repo.Load()).Submodules?.Single() == module, "submodule summary includes configured URL");
            await repo.ManageSubmodule(module, ModuleAction.Deinit);
            var empty = (await repo.Submodules()).Single();
            test(empty.Head == null && await Rejected(() => repo.UpdateSubmodule(module, false)), "reject stale submodule operation");
            await repo.UpdateSubmodule(empty, false);
            test((await repo.Submodules()).Single() == module, "initialize submodule at index target");
            await repo.ManageSubmodule(module, ModuleAction.SetBranch, "main");
            var tracked = (await repo.Submodules()).Single();
            test(tracked.Branch == "main" && await Rejected(() => repo.UpdateSubmodule(module, false)), "branch configuration invalidates stale selection");
            await repo.ManageSubmodule(tracked, ModuleAction.SetBranch);
            await repo.ManageSubmodule(module, ModuleAction.SetUrl, child.Root.Replace('\\', '/'));
            await repo.Stage(null);
            await repo.Commit("module settings", amend: true);
            var configured = (await repo.Submodules()).Single();
            test(configured.Url == child.Root.Replace('\\', '/') && configured.Branch == "", "change URL and restore default tracking");
            var extra = repo.WorkPath(module.Path + "/extra.txt");
            File.WriteAllText(extra, "preserve");
            var dirty = (await repo.Submodules()).Single();
            test(
                dirty.Dirty
                    && await Rejected(() => repo.UpdateSubmodule(dirty, false))
                    && await Rejected(() => repo.ManageSubmodule(dirty, ModuleAction.Remove))
                    && File.Exists(extra),
                "protect untracked submodule changes"
            );
            File.Delete(extra);
            var cache = repo.WorkPath(module.Path + "/local.cache");
            var checkout = await Repository.Open(repo.WorkPath(module.Path));
            var ignore = (await Git(checkout, "rev-parse", "--git-path", "info/exclude")).Trim();
            File.AppendAllText(Path.GetFullPath(ignore, checkout.Root), "\nlocal.cache\n");
            File.WriteAllText(cache, "keep");
            test(await Rejected(() => repo.ManageSubmodule(configured, ModuleAction.Deinit)) && File.Exists(cache), "protect ignored files on deinit");
            File.Delete(cache);
            await repo.ManageSubmodule(configured, ModuleAction.Move, "libs/shared.v2");
            var movedModule = (await repo.Submodules()).Single();
            test(movedModule.Path == "libs/shared.v2" && movedModule.Url == configured.Url, "move module retaining its original section name");
            await repo.AddSubmodule(child.Root, "libs/child.two", branch: "main");
            await repo.Commit("two modules");
            var pair = await repo.Submodules();
            test(pair.Single(m => m.Path == "libs/child.two").Branch == "main", "add with tracking branch");
            await repo.ManageSubmodule(pair[0], ModuleAction.Deinit);
            var second = repo.WorkPath(pair[1].Path + "/local.txt");
            File.WriteAllText(second, "untracked");
            test(
                await Rejected(async () => await repo.UpdateSubmodules(await repo.Submodules())) && (await repo.Submodules())[0].Head == null,
                "preflight entire batch before initializing"
            );
            File.Delete(second);
            await repo.UpdateSubmodules(await repo.Submodules(), recursive: true);
            test((await repo.Submodules()).SequenceEqual(pair), "initialize multiple selected modules recursively");
            await repo.UpdateSubmodules(pair, sync: true, recursive: true);
            File.WriteAllText(child.WorkPath("readme.md"), "version 2");
            await child.Stage(null);
            await child.Commit("new revision");
            await repo.UpdateSubmodules([pair[0]], remote: true);
            var ahead = (await repo.Submodules())[0];
            test(ahead.Head != ahead.Target && await Rejected(() => repo.ManageSubmodule(ahead, ModuleAction.Remove)), "protect a module at a different revision");
            await repo.UpdateSubmodule(ahead, false);
            await repo.ManageSubmodule(pair[0], ModuleAction.Remove);
            test((await repo.Submodules()).Single() == pair[1] && Directory.Exists(repo.WorkPath(pair[1].Path)), "remove only the selected module");
            test(await Rejected(() => repo.UpdateSubmodules([])), "empty update cannot target all modules");
            await repo.ManageSubmodule(pair[1], ModuleAction.Deinit);
            var unrelated = repo.WorkPath(pair[1].Path + "/unrelated.txt");
            File.WriteAllText(unrelated, "preserve");
            var blocked = (await repo.Submodules()).Single();
            test(
                blocked.Broken && !blocked.CanUpdate && await Rejected(() => repo.ManageSubmodule(blocked, ModuleAction.Remove)) && File.Exists(unrelated),
                "protect nonempty directory replacing a module"
            );
            File.Delete(unrelated);
            var uninitialized = (await repo.Submodules()).Single();
            await repo.ManageSubmodule(uninitialized, ModuleAction.Remove);
            test((await repo.Submodules()).Length == 0, "remove a deinitialized module");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_ALLOW_PROTOCOL", key);
        }
    }
}
