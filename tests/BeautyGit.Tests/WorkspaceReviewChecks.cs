using BeautyGit.Core;

static class WorkspaceReviewChecks
{
    sealed class Batch : IProgress<Revision[]>
    {
        public List<Revision[]> Pages = [];

        public void Report(Revision[] page) => Pages.Add(page);
    }

    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var patch = PatchView.Parse("diff --git a/f b/f\n--- a/f\n+++ b/f\n@@ -1,3 +1,3 @@\n- a\n-old\n+a\n+new\n end\n@@ -7 +7 @@\n-xx\n+x x\n");
        var view = patch.WithoutWhitespace();
        test(
            view.Hunks.Length == 1 && view.Changes.Length == 1 && view.Added == 1 && view.Deleted == 1 && view.Hunks[0].Lines[1].Before == 2 && view.Hunks[0].Lines[2].After == 2,
            "ignore space retains real diff coordinates"
        );
        test(!view.SupportsPartial && patch.SupportsPartial && patch.Hunks.Length == 2, "filtered preview cannot stage its synthetic lines");
        test(
            PromptReview.Suspect("app/.env.local", "")
                && PromptReview.Suspect("app\\server.pfx", "")
                && PromptReview.Suspect("config.cs", "+api_key = \"sample-dummy\"")
                && PromptReview.Suspect("config.cs", "-Authorization: Bearer sample-value")
                && !PromptReview.Suspect("View.vue", "+const title = 'sample'"),
            "local prompt filter checks paths and both sides of changes"
        );
        var settings = Path.Combine(dir.FullName, "keys.json");
        var prefs = new Preferences();
        prefs.Shortcuts["work"] = "Alt+J";
        var draft = prefs.SettingsDraft();
        draft.Shortcuts["work"] = "Ctrl+Alt+J";
        prefs.Save(settings);
        test(Preferences.Load(settings).Shortcuts["work"] == "Alt+J", "shortcut edits isolated until saved");
        var source = await Repository.Init(Path.Combine(dir.FullName, "review"));
        await source.SetIdentity("Local Test", "test@example.invalid");
        async Task<string> Git(params string[] args) => (await Runner.Run(source.Root, "git", args)).Require().Trim();
        var file = Path.Combine(source.Root, "render.cs");
        File.WriteAllText(file, "original\n");
        await source.Stage(null);
        await source.Commit("first\n\nbody");
        string id = await Git("rev-parse", "HEAD");
        var reflog = await source.Reflog();
        test(reflog.Any(e => e.Id == id) && (await source.PriorMessages()).Single() == "first\n\nbody", "reflog and complete recent messages");
        using (var watch = source.WatchWorkspace())
        {
            long before = watch.MetadataVersion;
            Directory.SetLastWriteTimeUtc(Path.Combine(source.Root, ".git", "refs", "heads"), DateTime.UtcNow.AddMinutes(-3));
            await Task.Delay(160);
            test(watch.MetadataVersion == before, "directory timestamp does not invalidate a warm tab");
            await source.RecoverBranch(id, "restored/topic");
            for (int n = 0; n < 100 && watch.MetadataVersion == before; n++)
                await Task.Delay(15);
            test(
                watch.MetadataVersion > before && await Git("rev-parse", "refs/heads/restored/topic") == id && await Git("branch", "--show-current") != "restored/topic",
                "real refs invalidate and recovery leaves current branch unchanged"
            );
        }
        File.WriteAllText(file, "stage\n");
        await source.Stage(null);
        File.WriteAllText(file, "local\n");
        async Task<Repository.DiscardUndo> Discard()
        {
            var review = await source.ReviewWork((await source.ReadWorkspace()).Changes, WorkAction.Discard);
            return await source.DiscardWithUndo(review);
        }
        using (var undo = await Discard())
        {
            test(File.ReadAllText(file).Trim() == "stage", "discard uses index");
            await undo.Restore();
            test(File.ReadAllText(file) == "local\n" && await Git("show", ":render.cs") == "stage", "undo restores original bytes without changing stage");
        }
        using (var undo = await Discard())
        {
            File.WriteAllText(file, "newer\n");
            bool stopped = false;
            try
            {
                await undo.Restore();
            }
            catch (InvalidOperationException)
            {
                stopped = true;
            }
            test(stopped && File.ReadAllText(file) == "newer\n", "undo refuses a newer edit");
        }
        using (var undo = await Discard())
        {
            await Git("restore", "--staged", "--", "render.cs");
            bool stopped = false;
            try
            {
                await undo.Restore();
            }
            catch (InvalidOperationException)
            {
                stopped = true;
            }
            test(stopped && await Git("show", ":render.cs") == "original", "undo refuses index drift");
        }
        File.Delete(file);
        using (var undo = await Discard())
        {
            await undo.Restore();
            test(!File.Exists(file), "undo reinstates a local deletion");
        }
        var input = new System.Text.StringBuilder();
        for (int i = 1; i <= 70; i++)
            input.Append($"commit refs/heads/stream\ncommitter Local <t@example.invalid> {1700000000 + i} +0000\ndata 6\nneedle\n\n");
        (await Runner.Run(source.Root, "git", ["fast-import", "--quiet"], input.ToString())).Require();
        var batch = new Batch();
        var results = await source.SearchHistory("needle", progress: batch);
        test(
            results.Length == 70 && batch.Pages.Select(p => p.Length).SequenceEqual([32, 64]) && batch.Pages.All(p => p.SequenceEqual(results.Take(p.Length))),
            "progressive search preserves commit order"
        );
    }
}
