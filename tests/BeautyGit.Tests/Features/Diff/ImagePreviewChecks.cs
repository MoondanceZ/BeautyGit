using BeautyGit.Core;

static class ImagePreviewChecks
{
    // Valid minimal 1x1 PNG & WebP fixtures with distinct pixel payloads.
    static readonly byte[] PngA = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
    static readonly byte[] PngB = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    static readonly byte[] PngC = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    static readonly byte[] WebpLossless = Convert.FromBase64String("UklGRh4AAABXRUJQVlA4TBEAAAAvAAAAAAfQ//73v/+BiOh/AAA=");
    static readonly byte[] WebpLossy = Convert.FromBase64String("UklGRiQAAABXRUJQVlA4IBgAAAAwAQCdASoBAAEAAwA0JaQAA3AA/vuUAAA=");

    public static async Task Run(DirectoryInfo dir, Action<bool, string> test)
    {
        test(
            ImageFiles.IsRasterImage("18-分支管理.png")
                && ImageFiles.IsRasterImage("a/B.JPG")
                && ImageFiles.IsRasterImage("x.webp")
                && ImageFiles.IsRasterImage("x.gif")
                && ImageFiles.IsRasterImage("x.bmp")
                && ImageFiles.IsRasterImage("app.ico")
                && !ImageFiles.IsRasterImage("code.ts")
                && !ImageFiles.IsRasterImage("icon.svg")
                && !ImageFiles.IsRasterImage(""),
            "ImageFiles detects supported raster image extensions"
        );
        test(
            ImageFiles.FormatBytes(512) == "512 B"
                && ImageFiles.FormatBytes(2048) == "2.0 KB"
                && ImageFiles.FormatDelta(1000, 1512) == "+512 B"
                && ImageFiles.FormatDelta(1500, 1000) == "−500 B"
                && ImageFiles.FormatDelta(100, 100) == "大小不变",
            "ImageFiles formats byte sizes and deltas"
        );

        var repo = await Repository.Init(dir.CreateSubdirectory("图片预览").FullName);
        async Task<string> Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require().Trim();
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        foreach (var key in new[] { "commit.gpgsign", "core.autocrlf", "rerere.enabled" })
            await Git("config", key, "false");
        await repo.SetIdentity("测试", "test@example.invalid");

        void WriteBytes(string rel, byte[] bytes)
        {
            var full = repo.WorkPath(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }

        // 1. Untracked and staged added image on unborn branch (with spaces, brackets, Chinese chars)
        const string pic = "设计图/18-分支 [1].png";
        WriteBytes(pic, PngA);
        var untracked = (await repo.ReadChanges()).Single(c => c.Path == pic);
        var untrackedVer = FileVersion.At(untracked, staged: false, head: null);
        var untrackedImg = await repo.ReadImageDiff(untrackedVer);
        test(
            untrackedVer.Added && untrackedVer.Before == null && untrackedImg.Before == null && untrackedImg.After?.Bytes?.SequenceEqual(PngA) == true,
            "untracked image reads exact binary bytes from working tree"
        );

        await repo.Stage(null);
        var stagedAdd = (await repo.ReadChanges()).Single(c => c.Path == pic);
        var stagedAddVer = FileVersion.At(stagedAdd, staged: true, head: null);
        var stagedAddImg = await repo.ReadImageDiff(stagedAddVer);
        test(
            stagedAddVer.Added && stagedAddImg.Before == null && stagedAddImg.After?.Bytes?.SequenceEqual(PngA) == true,
            "staged new image reads exact binary bytes from Git index"
        );

        await repo.Commit("add image");
        var firstCommit = (await repo.Load()).Head!;

        // 2. Modified image: HEAD=PngA, index=PngB, worktree=PngC
        WriteBytes(pic, PngB);
        await repo.Stage(null);
        WriteBytes(pic, PngC);
        var modified = (await repo.ReadChanges()).Single(c => c.Path == pic);
        var stagedMod = await repo.ReadImageDiff(FileVersion.At(modified, staged: true, head: firstCommit));
        var unstagedMod = await repo.ReadImageDiff(FileVersion.At(modified, staged: false, head: firstCommit));
        test(
            stagedMod.Before?.Bytes?.SequenceEqual(PngA) == true && stagedMod.After?.Bytes?.SequenceEqual(PngB) == true,
            "staged modified image reads HEAD as before and index as after"
        );
        test(
            unstagedMod.Before?.Bytes?.SequenceEqual(PngB) == true && unstagedMod.After?.Bytes?.SequenceEqual(PngC) == true,
            "unstaged modified image reads index as before and worktree as after"
        );

        // 3. Commit modified image and verify History FileVersion.At(revision, delta)
        await repo.Stage(null);
        await repo.Commit("update image");
        var snap2 = await repo.Load();
        var secondCommit = snap2.History[0];
        var detail2 = await repo.Detail(secondCommit.Id);
        var delta2 = detail2.Files.Single(f => f.Path == pic);
        var histImg = await repo.ReadImageDiff(FileVersion.At(secondCommit, delta2));
        test(histImg.Before?.Bytes?.SequenceEqual(PngA) == true && histImg.After?.Bytes?.SequenceEqual(PngC) == true, "history commit image diff reads parent and commit blobs");

        // 4. Branch comparison image diff
        var pair = await repo.CompareBranches(firstCommit, "first", secondCommit.Id, "second");
        var pairImg = await repo.ReadImageDiff(FileVersion.At(pair, pair.Changes.Files.Single(f => f.Path == pic)));
        test(pairImg.Before?.Bytes?.SequenceEqual(PngA) == true && pairImg.After?.Bytes?.SequenceEqual(PngC) == true, "branch comparison reads left and right image blobs");

        // 5. Deleted image (staged)
        File.Delete(repo.WorkPath(pic));
        await repo.Stage(null);
        var deleted = (await repo.ReadChanges()).Single(c => c.Path == pic);
        var delVer = FileVersion.At(deleted, staged: true, head: secondCommit.Id);
        var delImg = await repo.ReadImageDiff(delVer);
        test(delVer.Deleted && delImg.Before?.Bytes?.SequenceEqual(PngC) == true && delImg.After == null, "deleted image reads previous blob for preview");

        // 6. Working-tree File Tree single-file WebP preview reads exact binary bytes
        const string webpPath = "public/template-library/sample.webp";
        WriteBytes(webpPath, WebpLossless);
        var treeWebp = await repo.ReadImageDiff(new FileVersion(webpPath, null));
        test(treeWebp.Before == null && treeWebp.After?.Bytes?.SequenceEqual(WebpLossless) == true, "working-tree lossless WebP reads exact binary bytes for file tree preview");
        WriteBytes(webpPath, WebpLossy);
        var treeWebpLossy = await repo.ReadImageDiff(new FileVersion(webpPath, null));
        test(
            treeWebpLossy.Before == null && treeWebpLossy.After?.Bytes?.SequenceEqual(WebpLossy) == true,
            "working-tree lossy WebP reads exact binary bytes for file tree preview"
        );

        // 7. ImageActualSize zoom preference persists across reloads
        var zoomSettingsPath = Path.Combine(dir.FullName, "image-zoom-settings.json");
        var zoomPrefs = new Preferences();
        test(!zoomPrefs.ImageActualSize, "ImageActualSize defaults to Fit mode");
        zoomPrefs.ImageActualSize = true;
        zoomPrefs.Save(zoomSettingsPath);
        test(Preferences.Load(zoomSettingsPath).ImageActualSize, "ImageActualSize=true persists across reloads");
        zoomPrefs.ImageActualSize = false;
        zoomPrefs.Save(zoomSettingsPath);
        test(!Preferences.Load(zoomSettingsPath).ImageActualSize, "ImageActualSize=false persists across reloads");

        // 8. Safety checks: size cap, empty file, missing blob
        var tooBig = await repo.ReadBinary(pic, secondCommit.Id, maxBytes: 16);
        test(tooBig.Bytes == null && tooBig.Message != null && tooBig.Message.Contains("超过"), "oversized image is skipped safely with message");
        WriteBytes("empty.png", []);
        var emptyBin = await repo.ReadBinary("empty.png", null);
        test(emptyBin.Bytes == null && emptyBin.Message == "空文件", "empty image file reports empty message");
        var missing = await repo.ReadBinary("does-not-exist.png", secondCommit.Id);
        test(missing.Bytes == null && missing.Message != null, "missing image object fails gracefully");
    }
}
