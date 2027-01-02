using BeautyGit.Core;

static class ChangeChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        var repo = await Repository.Init(root.CreateSubdirectory("差异视图").FullName);
        async Task Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "nohooks"));
        await repo.SetIdentity("测试作者", "stage@example.invalid");
        const string file = "中文 搜索.cs";
        var path = Path.Combine(repo.Root, file);
        var original = string.Join("\n", Enumerable.Range(1, 32).Select(i => $"item {i}"));
        File.WriteAllText(path, original);
        await repo.Stage(null);
        await repo.Commit("初始提交\n\n详情");
        await Git("branch", "feature/search");
        var updated = original.Replace("item 2\n", "two\nthree\n").Replace("item 32", "end");
        File.WriteAllText(path, updated);
        var change = (await repo.Load()).Changes.Single();
        var source = await repo.Diff(change, false);
        var patch = PatchView.Parse(source);
        test(patch.SupportsPartial && patch.Hunks.Length == 2 && patch.Deleted == 2 && patch.Added == 3, "multi-hunk patch statistics");
        var pairs = patch.Hunks[0].SideBySide().ToArray();
        test(pairs[1].Left?.Text == "item 2" && pairs[1].Right?.Text == "two" && pairs[2].Left == null && pairs[2].Right?.Text == "three", "asymmetric replacement aligns sides");
        test(pairs[3].Left?.Before == 3 && pairs[3].Right?.After == 4 && pairs[3].Left?.Text == pairs[3].Right?.Text, "context resumes at independent old/new line numbers");
        test(patch.Hunks[1].Lines.Last().Kind == '\\', "missing final newline tracked");
        var full = patch.FullLines(updated.Split('\n'), false).ToArray();
        test(
            full.Where(l => l.Before != null).Select(l => l.Text).SequenceEqual(original.Split('\n'))
                && full.Where(l => l.After != null).Select(l => l.Text).SequenceEqual(updated.Split('\n'))
                && full[16] is { Kind: ' ', Before: 15, After: 16 }
                && full[^2] is { Kind: '-', Before: 32, ChangeIndex: 1 }
                && full[^1] is { Kind: '+', After: 33, ChangeIndex: 1 },
            "full diff reconstructs both versions across distant hunks without newline markers"
        );
        test(PatchView.Parse("@@ -1 +0,0 @@\n-gone\n").FullLines(["gone"], true).Single() is { Kind: '-', Before: 1, After: null }, "deleted file appears only once");
        test(PatchView.Parse("@@ -0,0 +1 @@\n+new\n").FullLines(["new"], false).Single() is { Kind: '+', Before: null, After: 1 }, "new file appears only once");
        var end = patch.Hunks[1].SideBySide().ToArray();
        test(
            end[^2].Left?.Text == "item 32" && end[^2].Right?.Text == "end" && end[^1].Left?.Kind == '\\' && end[^1].Right?.Kind == '\\',
            "no-newline markers stay below aligned replacements"
        );
        test(
            patch.Changes is [{ Hunk: 0, Before: 2, After: 2, Deleted: 1, Added: 2 }, { Hunk: 1, Before: 32, After: 33, Deleted: 1, Added: 1 }],
            "navigation groups each replacement across missing-newline markers"
        );
        test(
            pairs[1].Left?.ChangeIndex == 0 && pairs[2].Right?.ChangeIndex == 0 && pairs[3].Left?.ChangeIndex == -1 && end[^2].Right?.ChangeIndex == 1,
            "parallel rows use the same change indices as inline rows"
        );
        var nearby = PatchView.Parse("@@ -3,6 +3,6 @@\n a\n-b\n-c\n+d\n e\n+f\n g\n-h\n+i\n");
        test(
            nearby.Changes.SequenceEqual(new DiffChange[] { new(0, 1, 4, 4, 2, 1), new(0, 5, 7, 6, 0, 1), new(0, 7, 8, 8, 1, 1) }),
            "context separates multiple changes in one hunk with independent line offsets"
        );
        var removed = PatchView.Parse("@@ -1 +0,0 @@\n-first\n@@ -6 +4,0 @@\n-last\n");
        test(
            removed.FullLines(["a", "b", "c", "d"], false).ToArray() is [{ Kind: '-' }, { Before: 2, After: 1 }, .., { Before: 5, After: 4 }, { Kind: '-', Before: 6 }],
            "full diff includes deletions at both edges"
        );
        test(
            removed.Changes is [{ Before: 1, After: 1, Added: 0 }, { Before: 6, After: 5, Added: 0 }],
            "zero-context deletions target the next surviving line or the end of the file"
        );
        test(PatchView.Parse("Binary files a/icon and b/icon differ").Changes.Length == 0, "binary patches have no navigation targets");
        const string mixed = "diff --git a/a b/a\n--- a/a\n+++ b/a\n@@ -1 +1 @@ 第一处\r\n-old\r\n+new\r\n@@ -6 +6,2 @@\n six\n+";
        var raw = PatchView.Parse(mixed);
        test(
            raw.Header + string.Concat(raw.Hunks.Select(h => h.Raw)) == mixed
                && raw.Hunks[0].Label == "@@ -1 +1 @@ 第一处"
                && raw.Hunks[0].Lines[1].Text == "new"
                && raw.Hunks[1].Lines[^1].Text == "",
            "hunk offsets preserve mixed endings and empty added lines"
        );
        var large = "@@ -0,0 +1,12000 @@\n" + string.Concat(Enumerable.Repeat("+一行\r\n", 12000));
        var whole = PatchView.Parse(large);
        test(
            whole.Header == "" && whole.Hunks.Single().Raw == large && whole.Hunks[0].Lines[^1].After == 12000 && whole.Changes is [{ Added: 12000, Deleted: 0 }],
            "large added file parses as one contiguous change without a synthetic header"
        );
        var around = await HunkContext.Read(repo, FileVersion.At(change, false, (await repo.Load()).Head), patch);
        around.Expand(patch.Hunks[1]);
        test(around.Bounds(patch.Hunks[1]).Above == 10 && around.Bounds(patch.Hunks[1]).Below == 0, "working hunk context stops at EOF before staging");
        await repo.StageHunk(change, false, source, 1);
        var staged = await repo.StagedPatch();
        test(staged.Contains("+end") && !staged.Contains("+two") && File.ReadAllText(path) == updated, "stage only second hunk without modifying file");
        var rejected = false;
        try
        {
            await repo.StageHunk(change, false, source, 0);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        test(rejected && await repo.StagedPatch() == staged, "stale patch rejected");
        var current = await repo.Load();
        var hit = await repo.LocateBranch("feature/search", [], 0);
        var local = await repo.LocateBranch("main", current.History, 0);
        test(hit.Items[hit.Index].Id == current.Head && ReferenceEquals(local.Items, current.History), "branch navigation uses commit IDs, including shared tips");
        test(
            (await repo.Load()).Branch == "main" && await repo.StagedPatch() == staged && File.ReadAllText(path) == updated,
            "branch location preserves head, index and working tree"
        );
        var dual = current.Changes.Single();
        var indexSource = await repo.Diff(dual, true);
        var indexPatch = PatchView.Parse(indexSource);
        var stagedContext = await HunkContext.Read(repo, FileVersion.At(dual, true, current.Head), indexPatch);
        for (var i = 0; i < 3; i++)
            stagedContext.Expand(indexPatch.Hunks[0]);
        test(
            stagedContext.Lines(indexPatch.Hunks[0], true).ElementAt(1).Text == "item 2" && await repo.StagedPatch() == staged,
            "expanded staged view reads the index, excluding unrelated working edits"
        );
        await repo.StageHunk(dual, true, indexSource, 0);
        test(string.IsNullOrEmpty(await repo.StagedPatch()) && File.ReadAllText(path) == updated, "reverse just the staged hunk");
        test(await repo.HeadMessage() == "初始提交\n\n详情", "amend message read");
        var multi = HistoryGraph.Trace([new("a", ["b", "c"], "", "", default, "", ""), new("b", ["c"], "", "", default, "", ""), new("c", [], "", "", default, "", "")]);
        test(multi.Select(r => r.LaneCount).SequenceEqual([2, 2, 1]), "graph width follows occupied lanes on each row");
        test(multi[2].Color == multi[0].Color && multi[1].Edges.Any(e => e.From == 0 && e.To == 0), "first-parent line stays straight at a join");

        // Histogram diff avoids splitting unrelated CSS blocks across bare closing braces and still supports hunk staging.
        const string cssName = "styles.css";
        var cssPath = Path.Combine(repo.Root, cssName);
        var cssOld =
            ".panel {\n  gap: 10rpx;\n}\n\n.status-dot {\n  width: 16rpx;\n  height: 16rpx;\n  background: #20b486;\n}\n\n.status-dot.pending {\n  background: #e89f3c;\n}\n";
        var cssNew =
            ".panel {\n  gap: 16rpx;\n}\n\n.connection-banner {\n  background: #fff4f4;\n  color: #c81e1e;\n}\n\n.connection-banner-left {\n  display: flex;\n}\n\n.status-dot {\n  width: 14rpx;\n  height: 14rpx;\n  background: #f59e0b;\n}\n\n.status-dot.pending {\n  background: #e89f3c;\n}\n";
        File.WriteAllText(cssPath, cssOld);
        await repo.Stage(null);
        await repo.Commit("add css");
        File.WriteAllText(cssPath, cssNew);
        var cssChange = (await repo.Load()).Changes.Single(c => c.Path == cssName);
        var cssDiff = await repo.Diff(cssChange, false);
        var cssView = PatchView.Parse(cssDiff);
        var cssPairs = cssView.Hunks.SelectMany(h => h.SideBySide()).ToArray();
        test(
            cssPairs.Any(p => p.Left?.Text == "  width: 16rpx;" && p.Right?.Text == "  width: 14rpx;")
                && !cssPairs.Any(p => p.Left?.Text == "  width: 16rpx;" && p.Right?.Text == "  background: #fff4f4;"),
            "histogram diff keeps CSS rules aligned instead of matching unrelated closing braces"
        );
        await repo.StageHunk(cssChange, false, cssDiff, 0);
        test((await repo.StagedPatch()).Contains("+  gap: 16rpx;"), "histogram diff supports partial hunk staging");
    }
}
