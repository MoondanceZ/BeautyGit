using BeautyGit.Core;

static class HistoryChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        var repo = await Repository.Init(root.CreateSubdirectory("详情").FullName);
        string FileName(string path) => Path.Combine(repo.Root, path);
        async Task Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await Git("config", "core.hooksPath", FileName("nohooks"));
        await repo.SetIdentity("测试作者", "history@example.invalid");
        File.WriteAllText(FileName("初始 文件.md"), "first\nsecond\n");
        File.WriteAllText(FileName("code.ts"), "removed\n");
        await repo.Stage(null);
        await repo.Commit("开始");
        var first = await repo.Detail("HEAD");
        test(first.Files.Length == 2 && first.Files.All(f => f.Status == 'A') && first.Added == 3 && first.Body == "", "root commit detail");
        File.Move(FileName("初始 文件.md"), FileName("新 文件.md"));
        File.WriteAllBytes(FileName("data.bin"), [12, 0, 64, 85]);
        File.WriteAllText(FileName("code.ts"), "new\nsecond\n");
        await repo.Stage(null);
        var body = string.Join("\n", Enumerable.Range(1, 80).Select(i => $"第 {i} 条说明，测试中文显示。"));
        await repo.Commit("chore: 整理文件\n\n" + body);
        var d = await repo.Detail("HEAD");
        var renamed = d.Files.Single(f => f.Path == "新 文件.md");
        test(d.Body == body && d.Files.Length == 3 && d.Added == 2 && d.Deleted == 1, "long body and numstat totals");
        test(renamed.Previous == "初始 文件.md" && renamed.Status == 'R' && renamed.Added == 0, "rename paths remain paired");
        test(d.Files.Single(f => f.Binary).Path == "data.bin" && await repo.PreviewFile("HEAD", "data.bin") == "二进制文件", "binary change and preview");
        var patch = await repo.Patch("HEAD", renamed);
        test(patch.Contains("rename from") && !patch.Contains("code.ts"), "file-specific diff with rename");
        test(await repo.PreviewFile("HEAD", "新 文件.md") == "first\nsecond\n", "read file at revision");
        await Git("tag", "v1.1.1");
        test((await repo.TagInfo("v1.1.1")).Contains("整理文件"), "tag details");
        await Git("commit", "--allow-empty", "-m", "no changes");
        test((await repo.Detail("HEAD")).Files.Length == 0, "empty commit");
        await Git("switch", "-c", "feature");
        File.Delete(FileName("data.bin"));
        await repo.Stage(null);
        await repo.Commit("remove");
        await Git("switch", "main");
        await Git("merge", "--no-ff", "feature", "-m", "merge feature");
        test((await repo.Detail("HEAD")).Files.Single().Status == 'D', "merge against first parent");
        var ids = (await repo.History()).Select(r => r.Id).Reverse().ToArray();
        var neighbors = await repo.NeighborDetails([.. ids, ids[0]]);
        test(neighbors.Count == ids.Length, "batch maps deduplicated commit IDs");
        foreach (var id in ids)
        {
            var single = await repo.Detail(id);
            test(
                single.Body == neighbors[id].Body && single.Files.SequenceEqual(neighbors[id].Files),
                "batch preserves messages, renames, binary files and empty or merge commits"
            );
        }
        var cancelled = false;
        try
        {
            await repo.NeighborDetails(ids, new CancellationToken(true));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        test(cancelled, "cancel idle reads before launching Git");
        var beforeDelete = (await repo.History())[0];
        var full = string.Join("\n", Enumerable.Range(1, 805).Select(i => $"第 {i} 行"));
        File.WriteAllText(FileName("code.ts"), full);
        await repo.Stage(null);
        await repo.Commit("long file");
        File.Delete(FileName("新 文件.md"));
        await repo.Stage(null);
        await repo.Commit("delete text");
        var latest = (await repo.History())[0];
        var removed = FileVersion.At(latest, (await repo.Detail(latest.Id)).Files.Single());
        test(removed.Deleted && (await repo.ReadFile(removed)).Text == "first\nsecond\n", "deleted file uses parent content");
        File.WriteAllText(FileName("code.ts"), "local");
        test((await repo.ReadFile(new("code.ts", latest.Id))).Text == full, "full file keeps lines beyond 600 and final line without newline");
        test((await repo.ReadFile(FileVersion.At(beforeDelete, renamed))).Text == "first\nsecond\n", "renamed file uses destination at selected commit");
        File.WriteAllText(FileName("empty"), "");
        File.WriteAllText(FileName("large"), new string('x', 1_048_577));
        test(
            (await repo.ReadFile(new("empty", null))).Message == "空文件" && (await repo.ReadFile(new("large", null))).Message?.Contains("1 MiB") == true,
            "empty and oversized work files have explicit notices"
        );
        var config = new Preferences();
        var draft = new TemplateDraft(config);
        draft.Add(true);
        draft.SetDefault();
        draft.Add(false);
        test(config.Templates.Count == 3 && draft.Default == 3 && draft.Items.Count == 5, "template edits stay local until saved");
        draft.ResetOrRemove();
        draft.SaveTo(config);
        test(config.Template == 3 && config.Templates.Count == 4 && draft.Current.Prompt == config.Templates[0].DisplayPrompt, "duplicate and default template");
        draft.ResetOrRemove();
        draft.Current = new("改名", "modified");
        draft.ResetOrRemove();
        test(draft.Current == CommitTemplate.Defaults()[0] && draft.Default == 0, "remove active custom template and restore preset");
        draft.Current = draft.Items[1];
        try
        {
            draft.SaveTo(config);
            test(false, "duplicate name accepted");
        }
        catch (ArgumentException)
        {
            test(config.Template == 3, "invalid template does not change saved settings");
        }
    }
}
