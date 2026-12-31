using System.Text;
using BeautyGit.Core;

static class WorkingDocumentChecks
{
    public static async Task Run(DirectoryInfo dir, Action<bool, string> check)
    {
        var profile = Path.Combine(dir.FullName, "editor.json");
        var prefs = Preferences.Load(profile);
        check(prefs.EditorSave == FileSaveMode.Delayed, "editor defaults to delayed save");
        var settings = prefs.SettingsDraft();
        settings.EditorSave = FileSaveMode.OnBlur;
        settings.Save(profile);
        check(Preferences.Load(profile).SettingsDraft().EditorSave == FileSaveMode.OnBlur, "editor save preference round trip");
        var repo = await Repository.Init(Path.Combine(dir.FullName, "local-editor"));
        File.WriteAllText(repo.WorkPath(".gitignore"), "ignored.txt\n");
        File.WriteAllText(repo.WorkPath("ignored.txt"), "a");
        const string name = "中文 文档.cs";
        var path = repo.WorkPath(name);
        File.WriteAllText(path, "a\r\nb", new UTF8Encoding(true));
        var paths = await repo.WorkingFiles(false);
        check(paths.Contains(name) && !paths.Contains("ignored.txt") && (await repo.WorkingFiles(true)).Contains("ignored.txt"), "tree handles untracked files and ignored paths");
        await repo.Stage(null);
        var doc = repo.OpenDocument(name);
        check(doc.Text == "a\nb", "editor exposes normalized text");
        doc.Save("一\n二\n");
        doc.Save("三\n四");
        check(
            File.ReadAllBytes(path)
                .AsSpan()
                .SequenceEqual(
                    new byte[] { 239, 187, 191 }
                        .Concat(Encoding.UTF8.GetBytes("三\r\n四"))
                        .ToArray()
                ),
            "repeated saves retain BOM, CRLF and no final newline"
        );
        check((await Runner.Run(repo.Root, GitInstallation.Executable, ["show", ":" + name])).Require().Contains('a'), "saving never stages");
        File.WriteAllText(path, "新\r\n版", new UTF8Encoding(true));
        try
        {
            doc.Save("old");
            throw new Exception("overwrote external edit");
        }
        catch (FileChangedException)
        {
            check(File.ReadAllText(path) == "新\r\n版", "protect same-size external edits");
        }
        File.Delete(path);
        try
        {
            doc.Save("old");
            throw new Exception("restored deletion");
        }
        catch (FileChangedException)
        {
            check(!File.Exists(path), "protect external deletions");
        }
        File.WriteAllText(path, "中文\n", Encoding.Unicode);
        repo.OpenDocument(name).Save("修改\n");
        check(File.ReadAllText(path) == "修改\n" && File.ReadAllBytes(path)[0] == 255, "UTF-16 and LF retained");
        foreach (var bytes in new byte[][] { [1, 0, 2], [0xff, 0xf0, 0xff], new byte[1024 * 1024 + 1] })
        {
            File.WriteAllBytes(path, bytes);
            try
            {
                repo.OpenDocument(name);
                throw new Exception("opened non-editable text");
            }
            catch (InvalidOperationException)
            {
                check(File.ReadAllBytes(path).SequenceEqual(bytes), "refuse lossy or truncated edits");
            }
        }
    }
}
