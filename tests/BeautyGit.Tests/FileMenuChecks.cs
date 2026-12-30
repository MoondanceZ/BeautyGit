using BeautyGit.Core;

static class FileMenuChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var repo = await Repository.Init(dir.CreateSubdirectory("工作区 菜单").FullName);
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        foreach (var key in new[] { "commit.gpgsign", "core.autocrlf", "rerere.enabled" })
            await Git("config", key, "false");
        await repo.SetIdentity("张三", "test@example.invalid");
        void Write(string path, string value)
        {
            string full = repo.WorkPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, value + "\n");
        }
        async Task<Change[]> Changed() => Repository.ParseStatus((await Runner.Run(repo.Root, "git", ["status", "--porcelain=v1", "-z", "-uall"])).Require());
        async Task<bool> Refused(Func<Task> op)
        {
            try
            {
                await op();
                return false;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return true;
            }
        }
        const string a = "src/控件 [1].cs",
            b = "src/控件 1.cs",
            c = "readme.md";
        Write(a, "one\ntwo");
        Write(b, "third");
        Write(c, "document");
        await repo.StageFiles((await Changed()).Where(x => x.Path != c).ToArray(), false);
        test((await Changed()).Count(x => x.Staged) == 2, "stage specific files on unborn branch");
        await repo.StageFiles((await Changed()).Where(x => x.Staged).ToArray(), true);
        test((await Changed()).All(x => !x.Staged), "unstage specific files on unborn branch");
        await repo.Stage(null);
        await repo.Commit("initial");
        var head = await Git("rev-parse", "HEAD");
        Write(a, "a-index\ntwo");
        Write(b, "b-secret");
        Write(c, "c-local");
        await repo.StageFiles((await Changed()).Where(x => x.Path != c).ToArray(), false);
        Write(a, "a-working\ntwo");
        var changes = await Changed();
        var picked = changes.Single(x => x.Path == a);
        var ai = await repo.SelectedPatch([picked]);
        test(ai.Contains("a-index") && !ai.Contains("a-working") && !ai.Contains("b-secret"), "AI receives only selected index diff");
        test(await Refused(() => repo.SelectedPatch([changes.Single(x => x.Path == c)])), "AI declines unstaged files");
        var patchDir = dir.CreateSubdirectory("文件菜单补丁").FullName;
        string staged = Path.Combine(patchDir, "index.patch"),
            work = Path.Combine(patchDir, "work.patch");
        await repo.ExportWorkPatch([picked], true, staged);
        test(File.ReadAllText(staged).Contains("a-index") && !File.ReadAllText(staged).Contains("b-secret"), "selected staged patch isolates literal filename");
        await Git("apply", "--check", "--reverse", "--cached", staged);
        test(await Refused(() => repo.ExportWorkPatch([picked], true, staged)), "patch export never overwrites");
        File.WriteAllBytes(repo.WorkPath("new [2].bin"), [0, 255, 0, 1, 0, 3]);
        var mixed = (await Changed()).Where(x => x.Unstaged && x.Path != c).ToArray();
        await repo.ExportWorkPatch(mixed, false, work);
        test(
            File.ReadAllText(work).Contains("a-working") && File.ReadAllText(work).Contains("GIT binary patch") && !File.ReadAllText(work).Contains("c-local"),
            "unstaged patch includes selected untracked binary"
        );
        await Git("apply", "--check", "--reverse", work);
        var group = (await Changed()).Where(x => x.Unstaged).ToArray();
        var dropAll = await repo.ReviewWork(group, WorkAction.Discard);
        test(
            dropAll.Removed.SequenceEqual(["new [2].bin"]) && dropAll.Files.Length == 3 && dropAll.Files.All(x => x.Path != b),
            "discard group lists untracked paths and omits staged-only changes"
        );
        var old = await repo.ReviewWork([picked], WorkAction.Discard);
        Write(a, "newer edit");
        test(await Refused(() => repo.ApplyWork(old)) && File.ReadAllText(repo.WorkPath(a)).Contains("newer edit"), "discard rejects modified file after review");
        var retry = await repo.ReviewWork([picked], WorkAction.Discard);
        await repo.ApplyWork(retry);
        test(
            File.ReadAllText(repo.WorkPath(a)) == "a-index\ntwo\n" && File.ReadAllText(repo.WorkPath(b)) == "b-secret\n" && File.ReadAllText(repo.WorkPath(c)) == "c-local\n",
            "single restore uses literal path and keeps staged and unrelated files"
        );
        Write(a, "third edit");
        var beforeStage = await repo.ReviewWork([picked], WorkAction.Discard);
        await Git("add", "--", a);
        bool invalidated = false;
        try
        {
            await repo.ApplyWork(beforeStage);
        }
        catch (WorkReviewChangedException)
        {
            invalidated = true;
        }
        test(invalidated && File.ReadAllText(repo.WorkPath(a)) == "third edit\n", "re-staging invalidates the old discard action");
        Write(a, "a-index\ntwo");
        await Git("add", "--", a);
        Write(a, "working");
        await repo.ApplyWork(await repo.ReviewWork(group.Where(x => x.Index != '?').ToArray(), WorkAction.Discard));
        test(File.ReadAllText(repo.WorkPath(c)) == "document\n" && File.Exists(repo.WorkPath("new [2].bin")), "discard multiple tracked paths leaves other files untouched");
        test(File.ReadAllText(repo.WorkPath(a)) == "a-index\ntwo\n" && await Git("show", ":" + b) == "b-secret", "discard restores from index without affecting another path");
        await repo.StageFiles((await Changed()).Where(x => x.Staged).ToArray(), true);
        test((await Changed()).All(x => !x.Staged), "unstage batch keeps unstaged changes");
        await repo.SetAssumed([a], true);
        test((await repo.AssumedFiles()).Contains(a) && (await Changed()).All(x => x.Path != a), "assume unchanged hides only selected path");
        await repo.SetAssumed([a], false);
        test((await Changed()).Any(x => x.Path == a), "restore change detection");
        var blame = await repo.BlameAt(head, a);
        test(blame.Length == 2 && blame.All(x => x.Id == head && x.Author == "张三") && blame[0].Content == "one" && blame[1].Number == 2, "HEAD blame never reads local edits");
        test((await repo.History(path: a)).Single().Id == head, "file history matches bracketed name");
        test((await repo.LocateCommit(head, [], 0)).Items[0].Id == head, "locate file history target outside loaded page");
        Write("cache x/item[1].log", "ignore");
        Write("cache x/item1.log", "keep");
        Write("other/test.log", "keep");
        File.WriteAllText(repo.WorkPath(".gitignore"), "*.tmp\r\n*.out");
        var untracked = (await Changed()).Single(x => x.Path == "cache x/item[1].log");
        await repo.AddIgnored([untracked], IgnoreScope.Files);
        var paths = (await Changed()).Select(x => x.Path).ToArray();
        test(
            !paths.Contains(untracked.Path) && paths.Contains("cache x/item1.log") && File.ReadAllText(repo.WorkPath(".gitignore")).StartsWith("*.tmp\r\n*.out\r\n"),
            "ignore escapes wildcard and preserves existing CRLF"
        );
        var same = (await Changed()).Single(x => x.Path == "cache x/item1.log");
        await repo.AddIgnored([same], IgnoreScope.ExtensionInFolder);
        test((await Changed()).Any(x => x.Path == "other/test.log") && (await Changed()).All(x => x.Path != same.Path), "ignore scoped extension only");
        test(
            await Refused(() => repo.AddIgnored([picked], IgnoreScope.Files)) && await Refused(() => repo.StageFiles([new("../other", '?', '?')], false)),
            "reject tracked ignore and invalid relative paths"
        );
        if ((await repo.ReadFileTools()).Lfs && (await Runner.Run(repo.Root, "git", ["lfs", "version"])).Code == 0)
        {
            var bin = (await Changed()).Single(x => x.Path == "new [2].bin");
            await repo.TrackLfs(bin, false);
            test((await Git("check-attr", "filter", "--", bin.Path)).EndsWith("lfs"), "Git LFS literal file tracking");
            await repo.TrackLfs(same with { Path = "other/test.log" }, true);
            test((await Git("check-attr", "filter", "--", "extra.log")).EndsWith("lfs"), "Git LFS track extension");
        }
        await Git("mv", c, "docs.md");
        var rename = (await Changed()).Single(x => x.Path == "docs.md");
        test((await repo.SelectedPatch([rename])).Contains("rename from readme.md"), "rename patch has both paths");
        await repo.StageFiles([rename], true);
        test((await Changed()).Any(x => x.Path == "docs.md" && x.Index == '?'), "unstage rename releases both paths");
        await repo.Stage(null);
        await repo.Commit("checkpoint");
        await Git("switch", "-qc", "topic");
        Write(a, "incoming");
        Write(b, "other");
        Write("manual.cs", "branch");
        await Git("rm", "docs.md");
        await repo.Stage(null);
        await repo.Commit("incoming");
        await Git("switch", "-q", "main");
        Write(a, "current");
        Write(b, "local");
        Write("manual.cs", "mine");
        Write("docs.md", "newer");
        await repo.Stage(null);
        await repo.Commit("current");
        await Runner.Run(repo.Root, "git", ["merge", "--no-edit", "topic"]);
        var conflict = (await Changed()).Where(c => c.Conflict).ToArray();
        test(conflict.Length == 4 && await Refused(() => repo.StageFiles(conflict, false)), "ordinary stage refuses unresolved files");
        var mine = await repo.ReviewWork([conflict.Single(x => x.Path == b)], WorkAction.Ours);
        await repo.ApplyWork(mine);
        test(await Git("show", ":" + b) == "local", "ours resolution and stage");
        var theirs = await repo.ReviewWork(conflict.Where(x => x.Path == a || x.Path == "docs.md").ToArray(), WorkAction.Theirs);
        test(theirs.Removed.SequenceEqual(["docs.md"]), "theirs preview identifies deleted side");
        await repo.ApplyWork(theirs);
        test(await Git("show", ":" + a) == "incoming" && !File.Exists(repo.WorkPath("docs.md")), "batch resolution accepts incoming content and deletion");
        Write("manual.cs", "manual resolution");
        await repo.ApplyWork(await repo.ReviewWork([conflict.Single(x => x.Path == "manual.cs")], WorkAction.MarkResolved));
        test((await Changed()).All(x => !x.Conflict) && await Git("show", ":manual.cs") == "manual resolution", "mark manual resolution without replacing edit");
    }
}
