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
        Directory.CreateDirectory(repo.WorkPath("src[1]"));
        File.WriteAllText(repo.WorkPath("src[1]/中文.cs"), "code");
        List<string> scoped = [];
        await repo.ReadWorkingFiles("src[1]", false, entry => scoped.Add(entry.ToString()));
        check(scoped.SequenceEqual(["src[1]/中文.cs"]), "folder reads use literal paths and exclude sibling directories");
        await repo.Stage(null);
        var doc = repo.OpenDocument(name);
        check(doc.Text == "a\nb", "editor exposes normalized text");
        check(doc.ReplaceAll("aA.aA.", new("aA."), "B") == "BB", "replace-all uses the same literal case-insensitive search");
        check(doc.ReplaceAll("abcabcd", new("abc"), "") == "d", "replace-all can delete adjacent matches");
        check(doc.ReplaceAll("CAT cat catalog cat_1", new("cat", matchCase: true, wholeWord: true), "A") == "CAT A catalog cat_1", "whole-word and match-case apply together");
        var pattern = new EditorSearch(@"v(\d+)", regex: true);
        check(pattern.Find("v1 v222", 0, true) == (3, 4) && pattern.Find("v1 v222", 7) == (0, 2), "regex navigation wraps using actual match lengths");
        check(doc.ReplaceAll("v1 v222", pattern, "r$1$$") == "r1$ r222$", "regex capture replacements and literal dollar");
        check(doc.ReplaceAll("a\nb", new("^", regex: true), ">") == ">a\n>b", "zero width regex replacement terminates");
        try
        {
            doc.ReplaceAll(new string('a', 100000), new("a"), new string('x', 100000));
            throw new Exception("unbounded expansion");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("4 MiB"))
        {
            check(doc.Text == "a\nb", "reject oversized replacement before allocating");
        }
        await repo.SetIdentity("测试作者", "test@example.invalid");
        await repo.Commit("记录初始文本");
        var first = await repo.BlameEditorLine(name, 1);
        check(first is { Author: "测试作者", Summary: "记录初始文本", When: not null }, "inline blame returns author, timestamp and summary");
        var draft = doc.BlameInput("a\n插入\nb");
        var moved = await repo.BlameEditorLine(name, 3, draft);
        var local = await repo.BlameEditorLine(name, 2, draft);
        check(moved?.Id == first!.Id && local != null && local.Id.All(c => c == '0'), "inline blame tracks unsaved insertion without misattributing original lines");
        check(File.ReadAllText(path) == "a\r\nb", "draft blame never writes the worktree");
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
        foreach (var encoding in new Encoding[] { new UTF8Encoding(false), Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32, new UTF32Encoding(true, true) })
        {
            foreach (var separator in new[] { "\r", "\r\n" })
            {
                File.WriteAllText(path, "源" + separator, encoding);
                var windows = repo.OpenDocument(name);
                const string edited = "\n中🦋\n\nend\n";
                windows.Save(edited);
                var expected = encoding.GetPreamble().Concat(encoding.GetBytes(edited.Replace("\n", separator)));
                check(windows.Text == edited && File.ReadAllBytes(path).SequenceEqual(expected), $"preserve {encoding.WebName} and {windows.LineEnding} including empty lines");
            }
        }
        const int limit = 4 * 1024 * 1024;
        var body = new string('a', limit - 8);
        File.WriteAllText(path, body + "\r\n中", new UTF8Encoding(true));
        var large = repo.OpenDocument(name);
        check(large.Text == body + "\n中" && new FileInfo(path).Length == limit, "open exactly 4 MiB including BOM and CRLF");
        var replacement = body + "\n文";
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        large.Save(replacement);
        check(GC.GetAllocatedBytesForCurrentThread() - allocated < 2 * limit, "saving CRLF avoids a second full-sized text copy");
        check(File.ReadAllText(path) == body + "\r\n文" && new FileInfo(path).Length == limit, "save exactly 4 MiB preserving encoding");
        try
        {
            large.Save(body + "\n文!");
            throw new Exception("saved oversized content");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("4 MiB"))
        {
            check(large.Text == body + "\n文" && File.ReadAllText(path) == body + "\r\n文", "oversized edit leaves disk and saved snapshot intact");
        }
        File.WriteAllText(path, body + "\r\n外", new UTF8Encoding(true));
        try
        {
            large.Save("short");
            throw new Exception("overwrote modified tail");
        }
        catch (FileChangedException)
        {
            check(File.ReadAllText(path).EndsWith("外"), "detect external changes in last block");
        }
        foreach (var bytes in new byte[][] { [1, 0, 2], [0xff, 0xf0, 0xff], "a\r\nb\n"u8.ToArray(), "a\rb\n"u8.ToArray(), Encoding.UTF8.GetBytes(new string('x', limit + 1)) })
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
