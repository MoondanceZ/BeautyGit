using BeautyGit.Core;

static class TagChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        var work = Directory.CreateDirectory(Path.Combine(root.FullName, "tag-ops"));
        var originDir = Path.Combine(work.FullName, "origin.git");
        var mirrorDir = Path.Combine(work.FullName, "mirror.git");
        (await Runner.Run(work.FullName, "git", ["init", "--bare", originDir])).Require();
        (await Runner.Run(work.FullName, "git", ["init", "--bare", mirrorDir])).Require();

        var repo = await Repository.Init(Path.Combine(work.FullName, "repo"));
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await repo.SetIdentity("Tag Tester", "tag@example.invalid");
        await Git("remote", "add", "origin", originDir);
        await Git("remote", "add", "mirror", mirrorDir);

        File.WriteAllText(Path.Combine(repo.Root, "app.txt"), "v1\n");
        await repo.Stage(null);
        await repo.Commit("init");
        var first = (await Git("rev-parse", "HEAD")).Trim();

        await Git("switch", "-c", "feature");
        File.WriteAllText(Path.Combine(repo.Root, "feature.txt"), "feat\n");
        await repo.Stage(null);
        await repo.Commit("add feature");
        var featId = (await Git("rev-parse", "HEAD")).Trim();
        await Git("switch", "main");

        // 1. Annotated tag with description
        await repo.CreateTag("HEAD", "v1.0.0", annotated: true, message: "首个正式版本");
        var meta1 = await repo.ReadTag("v1.0.0");
        var overview = await repo.ReadTagOverview("v1.0.0");
        test(overview.Tagger.Contains("Tag Tester") && overview.Message == "首个正式版本" && overview.Commit?.Id == first, "tag overview separates tagger, notes and commit");
        test(meta1.Annotated && meta1.CommitId == first && meta1.Message == "首个正式版本", "create annotated tag with message");

        // 2. Annotated tag with empty description (选填)
        await repo.CreateTag(featId, "v1.1.0", annotated: true, message: "");
        var meta2 = await repo.ReadTag("v1.1.0");
        test(meta2.Annotated && meta2.CommitId == featId && meta2.Message == "", "create annotated tag with empty message");

        // 3. Lightweight tag
        await repo.CreateTag("HEAD", "v1.0.1-light", annotated: false);
        var meta3 = await repo.ReadTag("v1.0.1-light");
        var light = await repo.ReadTagOverview("v1.0.1-light");
        test(light.Tagger == "" && light.Message == "" && light.Commit?.Subject == "init", "lightweight tag overview has no duplicate message");
        test(!meta3.Annotated && meta3.CommitId == first && meta3.ObjectId == first, "create lightweight tag");

        await Git("tag", "v0.20.10");
        await Git("tag", "v0.20.9");
        await Git("tag", "v0.9.12");
        var initial = await repo.Load();
        test(initial.Tags is ["v1.1.0", "v1.0.1-light", "v1.0.0", "v0.20.10", "v0.20.9", "v0.9.12"], "tag versions sort by descending numeric components");
        await repo.CreateTag("HEAD", "v0.20.11", annotated: true, message: "更新版本");
        var refreshed = await repo.ReloadReferences(initial);
        test(refreshed.Tags is ["v1.1.0", "v1.0.1-light", "v1.0.0", "v0.20.11", "v0.20.10", "v0.20.9", "v0.9.12"], "new tags retain version order after refresh");

        // 4. Push tag to all remotes
        var pushed = await repo.PushTagToRemotes("v1.0.0", ["origin", "mirror"]);
        var originRef = (await Runner.Run(originDir, "git", ["rev-parse", "--verify", "refs/tags/v1.0.0"])).Code == 0;
        var mirrorRef = (await Runner.Run(mirrorDir, "git", ["rev-parse", "--verify", "refs/tags/v1.0.0"])).Code == 0;
        test(pushed.Succeeded.Length == 2 && pushed.Failed.Length == 0 && originRef && mirrorRef, "push tag to all remotes");

        // 5. Create branch from tag
        await repo.CreateBranchAt("refs/tags/v1.1.0", "from-tag", checkout: false);
        test((await Git("rev-parse", "refs/heads/from-tag")).Trim() == featId, "create branch from tag");

        // 6. Merge tag into current branch
        var plan = await repo.PrepareMergeTag("main", first, "v1.1.0");
        test(plan.Incoming == 1 && plan.Tip == featId, "prepare merge tag");
        using (var mergeTrace = new ExecutionTrace())
        {
            await repo.Merge(plan, MergeMode.NoFastForward, "Merge tag 'v1.1.0' into main");
            test(
                mergeTrace.LastOperation == "git merge --no-ff refs/tags/v1.1.0" && !mergeTrace.Lines().Any(l => l.Contains("Merge tag '")),
                "merge shows the selected tag but not the message"
            );
        }
        test(File.Exists(Path.Combine(repo.Root, "feature.txt")), "merge tag into current branch");

        // 7. Archive tag to zip
        var zipPath = Path.Combine(work.FullName, "v1.0.0.zip");
        await repo.ArchiveTag("v1.0.0", zipPath);
        test(File.Exists(zipPath) && new FileInfo(zipPath).Length > 0, "archive tag to zip");

        // 8. Delete local tag only keeps remote tag
        using var trace = new ExecutionTrace();
        await repo.PushTagToRemotes("v1.1.0", ["origin"]);
        test(trace.LastOperation == $"git push origin {meta2.ObjectId[..8]}:refs/tags/v1.1.0", "tag push identifies the tag object and target");
        await repo.DeleteLocalTag("v1.1.0", expectedCommit: featId);
        test(trace.LastOperation == "git update-ref -d refs/tags/v1.1.0", "local tag deletion shows the target ref");
        var localGone = (await Runner.Run(repo.Root, "git", ["rev-parse", "--verify", "refs/tags/v1.1.0"])).Code != 0;
        var remoteKept = (await Runner.Run(originDir, "git", ["rev-parse", "--verify", "refs/tags/v1.1.0"])).Code == 0;
        test(localGone && remoteKept, "delete local tag keeps remote tag");

        // 9. Delete local and remote tag across all remotes
        await repo.DeleteLocalTag("v1.0.0", expectedCommit: first);
        var deletedRemote = await repo.DeleteRemoteTag("v1.0.0", ["origin", "mirror"]);
        test(
            trace.LastOperation == "git push mirror :refs/tags/v1.0.0" && trace.Lines().Any(line => line.EndsWith("-- origin :refs/tags/v1.0.0")),
            "remote tag deletions retain the empty source for each remote"
        );
        var originGone = (await Runner.Run(originDir, "git", ["rev-parse", "--verify", "refs/tags/v1.0.0"])).Code != 0;
        var mirrorGone = (await Runner.Run(mirrorDir, "git", ["rev-parse", "--verify", "refs/tags/v1.0.0"])).Code != 0;
        test(deletedRemote.Succeeded.Length == 2 && deletedRemote.Failed.Length == 0 && originGone && mirrorGone, "delete tag from all remotes");

        // 10. Partial remote failure reporting
        await Git("remote", "add", "broken", Path.Combine(work.FullName, "missing.git"));
        var partialPush = await repo.PushTagToRemotes("v1.0.1-light", ["origin", "broken"]);
        test(partialPush.Succeeded is ["origin"] && partialPush.Failed is [{ Remote: "broken" }], "report partial push failure");
        var partialDelete = await repo.DeleteRemoteTag("v1.0.1-light", ["origin", "broken"]);
        test(partialDelete.Succeeded is ["origin"] && partialDelete.Failed is [{ Remote: "broken" }], "report partial remote delete failure");
        await repo.CreateTag("HEAD", "ghp_private", false);
        await repo.DeleteLocalTag("ghp_private");
        test(trace.LastOperation == "git update-ref -d refs/tags/…" && !trace.Lines().Any(line => line.Contains("ghp_private")), "sensitive tag names are masked");
    }
}
