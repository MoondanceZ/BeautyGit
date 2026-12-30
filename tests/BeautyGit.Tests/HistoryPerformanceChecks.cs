using System.Text;
using BeautyGit.Core;

static class HistoryPerformanceChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        var repo = await Repository.Init(root.CreateSubdirectory("history windows").FullName);
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        var input = new StringBuilder();
        for (int i = 1; i <= 320; i++)
        {
            string message = "Commit " + i;
            input.Append($"commit refs/heads/main\nmark :{i}\ncommitter Test <test@example.invalid> {1700000000 + i} +0000\ndata {message.Length}\n{message}\n\n");
        }
        input.Append("commit refs/heads/feature/other\ncommitter Test <test@example.invalid> 1700000231 +0000\ndata 5\nother\nfrom :100\n\n");
        input.Append("reset refs/tags/old\nfrom :100\n\ndone\n");
        (await Runner.Run(repo.Root, "git", ["fast-import", "--quiet"], input.ToString())).Require();
        var rows = await repo.History(count: 500);
        test(rows.Length == 321, "synthetic history includes a second branch");
        bool Same(Revision[] items, int start) =>
            items
                .Select(r => (r.Id, r.Decorations, r.Subject, string.Join(' ', r.Parents)))
                .SequenceEqual(rows.Skip(start).Take(items.Length).Select(r => (r.Id, r.Decorations, r.Subject, string.Join(' ', r.Parents))));
        var before = await repo.AdjacentHistory(166, rows[166..202], true, pages: 2);
        var after = await repo.AdjacentHistory(166, rows[166..202], false, pages: 8);
        test(before.Length == 150 && Same(before, 16) && after.Length == 119 && Same(after, 202), "multi-page read preserves date order in both directions and stops at the root");
        foreach (int i in new[] { 0, 37, 38, 74, 75, 148, 251, 319, 320 })
        {
            var (page, offset, index) = await repo.LocateCommit(rows[i].Id, [], 0);
            test(
                offset == Math.Max(0, i - 37) && offset + index == i && page.Length == Math.Min(75, rows.Length - offset) && Same(page, offset),
                "bounded lookup preserves order, decorations and parents at " + i
            );
        }
        var feature = await repo.LocateBranch("feature/other", rows[..75], 0);
        test(feature.Items[feature.Index].Subject == "other" && Same(feature.Items, feature.Offset), "off-screen branch resolves to the exact history window");
        File.WriteAllText(repo.WorkPath("example.txt"), "staged");
        await repo.Stage(null);
        File.WriteAllText(repo.WorkPath("example.txt"), "worktree");
        string status = await Git("status", "--porcelain=v2");
        await repo.WriteCommitGraph();
        await repo.WriteCommitGraph();
        await Git("commit-graph", "verify", "--no-progress");
        test(
            await Git("status", "--porcelain=v2") == status && File.ReadAllText(repo.WorkPath("example.txt")) == "worktree" && Same(await repo.History(count: 500), 0),
            "rebuilding commit graph keeps history, index and local files"
        );
        await Git("config", "core.commitGraph", "false");
        bool disabled = false;
        try
        {
            await repo.WriteCommitGraph();
        }
        catch (InvalidOperationException)
        {
            disabled = true;
        }
        test(disabled && await Git("config", "core.commitGraph") == "false", "respect disabled commit graph configuration");
        using var watch = repo.WatchWorkspace();
        for (int i = 0; i < 100; i++)
            watch.Wake();
        test(await watch.WaitForChange(100, default) && !await watch.WaitForChange(5, default), "workspace wake-ups are coalesced");
        using var stop = new CancellationTokenSource();
        var pending = watch.WaitForChange(1000, stop.Token);
        stop.Cancel();
        try
        {
            await pending;
            test(false, "workspace wait cancelled");
        }
        catch (OperationCanceledException)
        {
            test(true, "switch cancels workspace wait");
        }
    }
}
