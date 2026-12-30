using BeautyGit.Core;

static class SelectionStashChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var repo = await Repository.Init(dir.CreateSubdirectory("多选和储藏").FullName);
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        foreach (var key in new[] { "commit.gpgsign", "core.autocrlf", "rerere.enabled" })
            await Git("config", key, "false");
        await repo.SetIdentity("测试", "test@example.invalid");
        string PathOf(string name) => Path.Combine(repo.Root, name);
        void Write(string name, string contents) => File.WriteAllText(PathOf(name), contents + "\n");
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
        test(await Refused(async () => await repo.PushStash(await repo.Load(), "empty")), "stash refuses unborn repository");
        Write("a.cs", "a1");
        Write("b.cs", "b1");
        Write("c.cs", "c1");
        Write(".gitignore", "*.cache");
        await repo.Stage(null);
        await repo.Commit("root");
        Write("a.cs", "a2");
        await repo.Stage(null);
        await repo.Commit("update");
        await Git("mv", "c.cs", "c 2.cs");
        await repo.Commit("rename");
        var history = await repo.History();
        var pair = await repo.CompareBranches(history[2].Id, "from", history[0].Id, "to");
        var f = pair.Changes.Files.Single(x => x.Path == "a.cs");
        test(
            pair.Changes.Files.Length == 2 && pair.Changes.Files.Any(x => x.Previous == "c.cs") && (await repo.FileComparison(pair, f)).Contains("+a2"),
            "compare nonadjacent commits including rename"
        );
        var swapped = await repo.CompareBranches(pair.Right, pair.Left);
        test((await repo.FileComparison(swapped, f)).Contains("+a1"), "swap comparison direction");
        Write("a.cs", "index edit");
        await Git("add", "a.cs");
        Write("a.cs", "overlapping edit");
        var overlap = await repo.Load();
        var change = overlap.Changes.Single();
        async Task<string> Read(FileVersion version) => (await repo.ReadFile(version)).Text;
        test(
            await Read(FileVersion.At(pair, f)) == "a2\n" && await Read(FileVersion.At(swapped, f)) == "a1\n",
            "full file follows comparison direction independently of working copy"
        );
        test(
            await Read(FileVersion.At(change, true, overlap.Head)) == "index edit\n" && await Read(FileVersion.At(change, false, overlap.Head)) == "overlapping edit\n",
            "full file distinguishes index and working tree"
        );
        test(
            await Read(FileVersion.At(change with { Tree = 'D' }, false, overlap.Head)) == "index edit\n"
                && await Read(FileVersion.At(change with { Index = 'D' }, true, overlap.Head)) == "a2\n",
            "deletions show the preceding side of each diff"
        );
        test(
            await Refused(() => repo.PushStash(overlap, "overlap", StashMode.Staged))
                && (await repo.ReadStashes()).Length == 0
                && await Git("show", ":a.cs") == "index edit"
                && File.ReadAllText(PathOf("a.cs")).Trim() == "overlapping edit",
            "overlapping staged removal refused before storing or changing files"
        );
        Write("a.cs", "a3");
        Write("b.cs", "b2");
        Write("c 2.cs", "c3");
        Write("草稿 [1].cs", "draft");
        Write("other.cache", "ignored");
        await Git("add", "a.cs", "b.cs");
        var s = await repo.Load();
        test(await Refused(() => repo.PushStash(s, "", selected: [])), "refuse empty file selection");
        await repo.PushStash(s, "选定的更改", selected: s.Changes.Where(x => x.Path != "b.cs").ToArray());
        var saved = await repo.Load();
        var entry = saved.Stashes.Single();
        test(saved.Changes is [{ Path: "b.cs", Staged: true, Unstaged: false }] && File.Exists(PathOf("other.cache")), "stash only selected files keeps unrelated staged file");
        test(entry.Branch == "main" && entry.Message == "选定的更改" && entry.Index == 0 && entry.Parents.Length == 3 && entry.When.Year > 2020, "stash list metadata and UTF-8");
        test(saved.History.Select(x => x.Id).SequenceEqual(history.Select(x => x.Id)), "stash commits excluded from graph");
        var preview = await repo.PreviewStash(entry);
        test(preview.Changes.Files.Length == 3 && preview.Changes.Files.All(x => x.Path != "b.cs"), "stash snapshot excludes unrelated staged file");
        test((await repo.StashFile(preview, preview.Changes.Files.Single(x => x.Path == "草稿 [1].cs"))).Contains("+draft"), "preview untracked file including literal path");
        test((await repo.StashFile(preview, preview.Changes.Files.Single(x => x.Path == "a.cs"))).Contains("+a3"), "preview tracked file");
        var storedIndex = await repo.PreviewStash(entry, true);
        test(storedIndex.Changes.Files is [{ Path: "a.cs" }], "preview stored index");
        test(
            await Read(FileVersion.At(preview, preview.Changes.Files.Single(x => x.Path == "草稿 [1].cs"))) == "draft\n"
                && await Read(FileVersion.At(storedIndex, storedIndex.Changes.Files.Single())) == "a3\n",
            "full file reads untracked and staged stash snapshots"
        );
        string patch = Path.Combine(dir.FullName, "stash.patch");
        await repo.ExportStash(entry, patch);
        test(File.ReadAllText(patch).Contains("+draft") && await Refused(() => repo.ExportStash(entry, patch)), "export stash patch without overwriting");
        test(await Refused(() => repo.ApplyStash(saved, entry, false, true)), "protect staged files during index restoration");
        await repo.PushStash(saved, "", StashMode.Staged);
        var next = await repo.Load();
        test(next.Stashes.Length == 2 && next.Changes.Length == 0 && next.Stashes[1].Id == entry.Id, "stash staged only");
        test(await Refused(() => repo.DropStash(entry)) && await Refused(() => repo.ApplyStash(next, entry, true, false)), "stale stash index cannot drop or pop new entry");
        await repo.ApplyStash(next, next.Stashes[1], true, true);
        var restored = await repo.Load();
        test(restored.Stashes.Length == 1 && restored.Changes.Length == 3 && restored.Changes.Single(x => x.Staged).Path == "a.cs", "pop restores index and untracked file");
        await repo.PushStash(restored, "keep", StashMode.KeepIndex, false);
        var kept = await repo.Load();
        test(kept.Changes.Any(c => c.Staged) && kept.Changes.Any(c => c.Index == '?') && kept.Changes.Length == 2, "keep staged excludes untracked");
        await repo.PushStash(kept, "staged", StashMode.Staged);
        var onlyUntracked = await repo.Load();
        test(
            onlyUntracked.Changes is [{ Index: '?' }] && await Refused(() => repo.PushStash(onlyUntracked, "none", includeUntracked: false)),
            "staged only leaves untracked untouched"
        );
        await repo.PushStash(onlyUntracked, "untracked only");
        var clean = await repo.Load();
        await repo.ApplyStash(clean, clean.Stashes[0], false, false);
        test(File.Exists(PathOf("草稿 [1].cs")) && (await repo.ReadStashes()).Length == clean.Stashes.Length, "apply keeps stash");
        await repo.DropStash(clean.Stashes[0]);
        test((await repo.ReadStashes()).Length == clean.Stashes.Length - 1, "delete single stash");
        await repo.PushStash(await repo.Load(), "draft");
        var branch = await repo.Load();
        await repo.BranchFromStash(branch, branch.Stashes[0], "restore/draft");
        test(
            await Git("branch", "--show-current") == "restore/draft" && File.Exists(PathOf("草稿 [1].cs")) && (await repo.ReadStashes()).Length == branch.Stashes.Length - 1,
            "restore stash on new branch"
        );
        // A rename covers both paths. A separate staged file must not enter either stored tree.
        await Git("mv", "c 2.cs", "改名 [old].cs");
        Write("b.cs", "another");
        await Git("add", "b.cs");
        var renamed = await repo.Load();
        var rename = renamed.Changes.Single(c => c.From == "c 2.cs");
        await repo.PushStash(renamed, "rename only", selected: [rename]);
        var renamedSaved = await repo.Load();
        test(
            renamedSaved.Changes.Any(c => c.Staged && c.Path == "b.cs")
                && File.Exists(PathOf("c 2.cs"))
                && !File.Exists(PathOf(rename.Path))
                && (await repo.PreviewStash(renamedSaved.Stashes[0])).Changes.Files is [{ Status: 'R', Previous: "c 2.cs" }],
            "selectively stash a rename beside unrelated staged changes"
        );
        await Git("rm", "c 2.cs");
        var remove = await repo.Load();
        await repo.PushStash(remove, "delete only", selected: [remove.Changes.Single(c => c.Index == 'D')]);
        var deleted = await repo.Load();
        test(
            File.Exists(PathOf("c 2.cs"))
                && deleted.Changes.Single(c => c.Staged).Path == "b.cs"
                && (await repo.PreviewStash(deleted.Stashes[0])).Changes.Files is [{ Status: 'D', Path: "c 2.cs" }],
            "stash selected staged deletion"
        );
        await repo.DropStash(deleted.Stashes[0]);
        Write("a.cs", "temp");
        Write("extra.cs", "unrelated");
        var dirty = await repo.Load();
        await repo.PushStash(dirty, "unstaged only", selected: [dirty.Changes.Single(c => c.Path == "a.cs")]);
        var mixed = await repo.Load();
        test(
            mixed.Changes.Any(c => c.Staged && c.Path == "b.cs")
                && File.Exists(PathOf("extra.cs"))
                && (await repo.PreviewStash(mixed.Stashes[0])).Changes.Files is [{ Path: "a.cs" }],
            "unstaged selection leaves staged and other untracked files alone"
        );
        await repo.ApplyStash(mixed, mixed.Stashes[0], true, false);
        var reapplied = await repo.Load();
        test(reapplied.Changes.Single(c => c.Staged).Path == "b.cs" && File.ReadAllText(PathOf("a.cs")).Trim() == "temp", "plain pop preserves an unrelated staged file");
        await repo.PushStash(reapplied, "one new file", selected: [reapplied.Changes.Single(c => c.Path == "extra.cs")]);
        var newFile = await repo.Load();
        test(
            newFile.Changes.Any(c => c.Staged && c.Path == "b.cs")
                && File.Exists(PathOf("草稿 [1].cs"))
                && !File.Exists(PathOf("extra.cs"))
                && (await repo.PreviewStash(newFile.Stashes[0])).Changes.Files is [{ Path: "extra.cs" }],
            "selectively stash one untracked file"
        );
        await repo.DropStash(newFile.Stashes[0]);
        await repo.DropStash((await repo.ReadStashes())[0]);
        Write("a.cs", "conflicting");
        await repo.Stage(null);
        await repo.Commit("conflict");
        var conflict = await repo.Load();
        test(
            await Refused(() => repo.ApplyStash(conflict, conflict.Stashes[0], true, false))
                && (await repo.ReadStashes())[0].Id == conflict.Stashes[0].Id
                && (await repo.Load()).Changes.Any(c => c.Conflict),
            "failed pop retains stash on conflict"
        );
    }
}
