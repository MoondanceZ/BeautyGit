using BeautyGit.Core;

static class RefreshChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> check)
    {
        var repo = await Repository.Init(dir.CreateSubdirectory("incremental refresh").FullName);
        async Task Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        await repo.SetIdentity("Performance", "local@example.invalid");
        const string name = "src/预览.cs";
        Directory.CreateDirectory(Path.Combine(repo.Root, "src"));
        File.WriteAllText(repo.WorkPath(name), "a\n");
        await repo.Stage(null);
        await repo.Commit("original");
        var first = await repo.Load();
        using var watch = repo.WatchWorkspace();
        if (watch.CoversRepository)
        {
            async Task Until(Func<bool> seen)
            {
                for (int i = 0; i < 150 && !seen(); i++)
                    await Task.Delay(20);
                check(seen(), "watch signal received");
            }
            long stamp = watch.TrackPreview(name);
            File.WriteAllText(repo.WorkPath("other.cs"), "unrelated");
            await Until(() => watch.Version > 0);
            check(watch.IsPreviewCurrent(name, stamp), "unrelated save retains selected diff");
            File.WriteAllText(repo.WorkPath(name), "b\n");
            await Until(() => !watch.IsPreviewCurrent(name, stamp));
            stamp = watch.TrackPreview(name);
            File.WriteAllText(repo.WorkPath(name), "c\n");
            await Until(() => !watch.IsPreviewCurrent(name, stamp));
            check((await repo.ReadChanges()).Single(c => c.Path == name).Tree == 'M', "same path and M status still invalidate preview");
            await Task.Delay(120);
            var before = watch.MetadataVersion;
            await Git("branch", "new-topic", "HEAD");
            await Until(() => watch.MetadataVersion != before);
            check(!watch.RequiresFullRead(before), "branch creation refreshes references only");
            var reads = new List<string>();
            repo.CommandLogged += cmd =>
            {
                lock (reads)
                    reads.Add(cmd.Name);
            };
            var refreshed = await repo.ReloadReferences(first);
            check(reads.Order().SequenceEqual(new[] { "for-each-ref", "log", "status" }), "incremental refresh uses only three Git commands");
            check(
                refreshed.LocalRefs.ContainsKey("new-topic")
                    && refreshed.History[0].Labels.Any(l => l.Name == "new-topic")
                    && refreshed.Changes.Length == 2
                    && ReferenceEquals(first.Stashes, refreshed.Stashes)
                    && ReferenceEquals(first.EffectiveConfig, refreshed.EffectiveConfig),
                "new label, status and cached configuration agree"
            );
            var next = watch.MetadataVersion;
            await Git("config", "user.name", "Updated");
            await Until(() => watch.RequiresFullRead(next));
            check(watch.RequiresFullRead(before), "later config invalidation dominates ref update");
            await Git("switch", "-q", "new-topic");
            var switched = await repo.ReloadReferences(refreshed);
            check(switched.Branch == "new-topic" && switched.UserName == "Updated", "checkout during reference read rechecks effective settings");
            await Task.Delay(150);
            long current = watch.MetadataVersion;
            await Git("commit", "--allow-empty", "-m", "external");
            await Until(() => watch.MetadataVersion != current);
            await Task.Delay(100);
            check(!watch.RequiresFullRead(current), "commit lock directory timestamps do not invalidate the entire tab");
            var updated = await repo.ReloadReferences(switched);
            var full = await repo.Load();
            check(
                updated.Head == full.Head && updated.History.Select(r => (r.Id, r.Decorations)).SequenceEqual(full.History.Select(r => (r.Id, r.Decorations))),
                "incremental external commit matches full reload"
            );
            stamp = watch.TrackPreview(name);
            File.WriteAllText(Path.Combine(repo.Root, ".git", "info", "attributes"), "*.cs -diff\n");
            await Until(() => !watch.IsPreviewCurrent(name, stamp));
            check((await repo.Diff(new(name, ' ', 'M'), false)).Contains("Binary files"), "local Git attributes invalidate text previews");
        }

        Revision R(string id, params string[] parents) => new(id, parents, "", "", DateTimeOffset.UnixEpoch, "", "");
        Revision[] old = [R("a", "b", "x"), R("x", "z"), R("b", "z"), R("z")];
        var trace = HistoryGraph.Trace(old);
        Revision[] moved = [R("d", "c"), R("c", "a"), .. old];
        var reused = HistoryGraph.Reuse(old, trace, moved)!;
        check(ReferenceEquals(HistoryGraph.Reuse(old, trace, old), trace) && ReferenceEquals(reused[3], trace[1]), "unchanged lanes and merge tail preserve graph objects");
        check(
            HistoryGraph
                .Trace(moved)
                .Zip(reused)
                .All(p => p.First.Lane == p.Second.Lane && p.First.Color == p.Second.Color && p.First.Incoming == p.Second.Incoming && p.First.Edges.SequenceEqual(p.Second.Edges)),
            "incremental graph matches fresh trace"
        );
        check(
            HistoryGraph.Reuse(old, trace, [R("m", "a", "x"), .. old]) == null
                && HistoryGraph.Reuse(old, trace, [R("a"), .. old[1..]]) == null
                && HistoryGraph.Reuse(old, trace, [old[0], old[2], old[1]]) == null,
            "merges, reordered lanes and shallow boundary changes force retrace"
        );
        bool cancelled = false;
        try
        {
            PatchView.Parse("ignored", new CancellationToken(true));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        check(cancelled, "diff parsing responds to abandoned selection");
    }
}
