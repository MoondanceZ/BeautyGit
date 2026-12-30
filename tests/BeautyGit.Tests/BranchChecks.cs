using BeautyGit.Core;

static class BranchChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        var repo = await Repository.Init(root.CreateSubdirectory("分支操作").FullName);
        async Task Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "tag.gpgsign", "false");
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        await repo.SetIdentity("作者", "branch@example.invalid");
        var file = Path.Combine(repo.Root, "sample.md");
        async Task Save(string line)
        {
            File.WriteAllText(file, line + "\n");
            await repo.Stage(null);
            await repo.Commit(line);
        }
        await Save("初始提交");
        string initial = (await repo.Load()).Head!;
        await repo.EditBranch("new", "main", "feature/one");
        await repo.EditBranch("rename", "feature/one", "feature/新功能");
        await Save("第二次提交");
        await repo.EditBranch("tag", "feature/新功能", "v0.1");
        await repo.EditBranch("new", "feature/新功能", "topic");
        var snapshot = await repo.Load();
        test(snapshot.Branch == "main" && snapshot.Branches.Contains("feature/新功能") && !snapshot.Branches.Contains("feature/one"), "rename local branch without checkout");
        test(
            snapshot.History.Single(r => r.Id == initial).Refs.Contains("topic") && snapshot.History.Single(r => r.Id == initial).Refs.Contains("tag: v0.1"),
            "create local branch and tag from selected ref"
        );
        test((await repo.Compare("topic")).Contains("-第二次提交") && !await repo.HasLocalChanges(), "compare without changing worktree");
        await repo.EditBranch("delete", "feature/新功能");
        test(!(await repo.Load()).Branches.Contains("feature/新功能"), "delete merged local branch");
        bool refused = false;
        try
        {
            await repo.EditBranch("delete", "main");
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        test(refused && (await repo.Load()).Branch == "main", "cannot delete current branch");
        await repo.Execute("switch", "topic");
        await Save("只在 topic 上");
        await repo.Execute("switch", "main");
        refused = false;
        try
        {
            await repo.EditBranch("delete", "topic");
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        test(refused && (await repo.Load()).Branches.Contains("topic"), "unmerged branch is kept");
        File.WriteAllText(file, "有未提交修改");
        test(await repo.HasLocalChanges(), "dirty worktree detected before switching");
        refused = false;
        try
        {
            await repo.Execute("switch", "topic");
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        test(refused && File.ReadAllText(file) == "有未提交修改" && (await repo.Load()).Branch == "main", "checkout does not force conflicting changes");
        var full = await repo.History();
        var middle = full[1..2];
        var newer = await repo.AdjacentHistory(1, middle, true);
        var older = await repo.AdjacentHistory(1, middle, false);
        test(newer.Concat(middle).Concat(older).Select(x => x.Id).SequenceEqual(full.Select(x => x.Id)), "both history directions share one boundary without duplicates");
        test((await repo.AdjacentHistory(0, full, true)).Length == 0 && (await repo.AdjacentHistory(0, full, false)).Length == 0, "no extra commits beyond boundaries");
        await Save("仓库另有更新");
        refused = false;
        try
        {
            await repo.AdjacentHistory(1, middle, false);
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        test(refused, "stale boundary rejected after external history change");
    }
}
