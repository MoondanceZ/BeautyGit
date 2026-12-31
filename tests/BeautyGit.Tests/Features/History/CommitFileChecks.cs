using BeautyGit.Core;

static class CommitFileChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        var work = Directory.CreateDirectory(Path.Combine(root.FullName, "commit-file-ops"));
        var repo = await Repository.Init(Path.Combine(work.FullName, "repo"));
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await repo.SetIdentity("Commit File Tester", "file@example.invalid");

        string PathOf(string rel) => Path.Combine(repo.Root, rel.Replace('/', Path.DirectorySeparatorChar));

        // Commit 1 (root): add alpha.txt & keep.txt
        File.WriteAllText(PathOf("alpha.txt"), "alpha-v1\n");
        File.WriteAllText(PathOf("keep.txt"), "keep-v1\n");
        await repo.Stage(null);
        await repo.Commit("root commit");

        // Commit 2: modify alpha.txt & add beta.txt
        File.WriteAllText(PathOf("alpha.txt"), "alpha-v2\nline2\n");
        File.WriteAllText(PathOf("beta.txt"), "beta-v1\n");
        await repo.Stage(null);
        await repo.Commit("modify alpha and add beta");

        // Commit 3: rename beta.txt -> gamma.txt & delete keep.txt
        File.Move(PathOf("beta.txt"), PathOf("gamma.txt"));
        File.Delete(PathOf("keep.txt"));
        await repo.Stage(null);
        await repo.Commit("rename beta and delete keep");

        // Commit 4: modify alpha.txt again
        File.WriteAllText(PathOf("alpha.txt"), "alpha-v3\nline2\nline3\n");
        await repo.Stage(null);
        await repo.Commit("modify alpha to v3");

        var history = await repo.History(count: 10);
        var c4 = history[0];
        var c3 = history[1];
        var c2 = history[2];
        var c1 = history[3];

        var d1 = await repo.Detail(c1.Id);
        var d2 = await repo.Detail(c2.Id);
        var d3 = await repo.Detail(c3.Id);

        // 1. Export single-file patch from normal commit isolates only that file
        var alphaInC2 = d2.Files.Single(f => f.Path == "alpha.txt");
        var patch2 = Path.Combine(work.FullName, "alpha-c2.patch");
        await repo.ExportCommitFilePatch(c2, alphaInC2, patch2);
        var patchText2 = File.ReadAllText(patch2);
        test(patchText2.Contains("alpha.txt") && patchText2.Contains("+alpha-v2") && !patchText2.Contains("beta.txt"), "export single commit file patch isolates target file");

        // 2. Export refuses overwrite
        var refusedOverwrite = false;
        try
        {
            await repo.ExportCommitFilePatch(c2, alphaInC2, patch2);
        }
        catch (InvalidOperationException)
        {
            refusedOverwrite = true;
        }
        test(refusedOverwrite, "commit file patch export never overwrites existing file");

        // 3. Export single-file patch from root commit
        var alphaInC1 = d1.Files.Single(f => f.Path == "alpha.txt");
        var patch1 = Path.Combine(work.FullName, "alpha-c1.patch");
        await repo.ExportCommitFilePatch(c1, alphaInC1, patch1);
        test(File.ReadAllText(patch1).Contains("+alpha-v1") && !File.ReadAllText(patch1).Contains("keep.txt"), "export single file patch from root commit");

        // 4. Restore file to older commit version (worktree only, index untouched)
        await repo.RestoreFileFromCommit(c2, alphaInC2, parentVersion: false);
        var afterRestoreC2 = File.ReadAllText(PathOf("alpha.txt"));
        var stagedAfterRestore = (await repo.ReadChanges()).Any(c => c.Staged);
        test(afterRestoreC2.Replace("\r\n", "\n") == "alpha-v2\nline2\n" && !stagedAfterRestore, "restore file to chosen commit updates worktree only");

        // 5. Restore file to parent version
        await repo.RestoreFileFromCommit(c2, alphaInC2, parentVersion: true);
        test(File.ReadAllText(PathOf("alpha.txt")).Replace("\r\n", "\n") == "alpha-v1\n", "restore file to parent commit version");

        // 6. Restore added file to parent version removes it
        var betaInC2 = d2.Files.Single(f => f.Path == "beta.txt");
        File.WriteAllText(PathOf("beta.txt"), "temp\n");
        await repo.RestoreFileFromCommit(c2, betaInC2, parentVersion: true);
        test(!File.Exists(PathOf("beta.txt")), "restore added file to parent version removes it");

        // 7. Restore deleted file to parent version brings it back; to commit version removes it again
        var keepInC3 = d3.Files.Single(f => f.Path == "keep.txt" && f.Status == 'D');
        await repo.RestoreFileFromCommit(c3, keepInC3, parentVersion: true);
        test(File.Exists(PathOf("keep.txt")) && File.ReadAllText(PathOf("keep.txt")).Trim() == "keep-v1", "restore deleted file to parent version recovers file");
        await repo.RestoreFileFromCommit(c3, keepInC3, parentVersion: false);
        test(!File.Exists(PathOf("keep.txt")), "restore deleted file to deleting commit removes it");

        // 8. Restore renamed file to parent version restores previous path and removes new path
        var renameInC3 = d3.Files.Single(f => f.Status == 'R' && f.Path == "gamma.txt");
        await repo.RestoreFileFromCommit(c3, renameInC3, parentVersion: true);
        test(File.Exists(PathOf("beta.txt")) && !File.Exists(PathOf("gamma.txt")), "restore renamed file to parent version restores old path");

        // 9. Blame at historical commit reflects historical line count and metadata (mail, timestamp, summary)
        var blameC2 = await repo.BlameAt(c2.Id, "alpha.txt");
        var blameC4 = await repo.BlameAt(c4.Id, "alpha.txt");
        test(
            blameC2.Length == 2 && blameC4.Length == 3 && blameC4[0].Mail == "file@example.invalid" && blameC4[0].When != null && blameC4[0].Summary == "modify alpha to v3",
            "blame at historical commit reads metadata and commit version"
        );

        // 10. Tree file Save As (binary-safe) & directory history (follow: false)
        Directory.CreateDirectory(PathOf("sub"));
        var rawBytes = new byte[] { 0, 1, 2, 255, 137, 80, 78, 71 };
        File.WriteAllBytes(PathOf("sub/icon.bin"), rawBytes);
        File.WriteAllText(PathOf("sub/readme.txt"), "sub-v1\n");
        await repo.Stage(null);
        await repo.Commit("add sub folder");
        var subCommit = (await repo.History(count: 1))[0];
        var exportedBin = Path.Combine(work.FullName, "icon-exported.bin");
        await repo.ExportCommitFileAs(subCommit, "sub/icon.bin", exportedBin);
        test(File.ReadAllBytes(exportedBin).SequenceEqual(rawBytes), "export commit file as preserves exact binary bytes");
        File.WriteAllText(PathOf("sub/readme.txt"), "local-edit\n");
        await repo.RestoreTreeFileFromCommit(subCommit, "sub/readme.txt");
        test(File.ReadAllText(PathOf("sub/readme.txt")).Replace("\r\n", "\n") == "sub-v1\n", "restore tree file from commit restores worktree content");
        var dirLog = await repo.History(path: "sub", count: 10, follow: false);
        test(dirLog.Length == 1 && dirLog[0].Id == subCommit.Id, "directory history lists commits touching folder");
    }
}
