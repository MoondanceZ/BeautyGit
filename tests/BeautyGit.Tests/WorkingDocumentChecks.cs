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
        check(doc.ReplaceAll("cat Cat CAT", new("cat"), "dog", true) == "dog Dog DOG", "preserve case for replace all");
        check(pattern.Replacement("V18", 0, "item$1", true) == "ITEM18", "preserve case after expanding replacement groups");
        var scope = new WorkspacePathFilter("**/*.cs, README", "obj/, *.g.cs");
        check(
            scope.Matches("App.cs") && scope.Matches("src/readme.md") && !scope.Matches("obj/App.cs") && !scope.Matches("src/App.g.cs") && !scope.Matches("src/App.js"),
            "search include and exclude paths"
        );
        check(pattern.Find("v1 v222", 0, true) == (3, 4) && pattern.Find("v1 v222", 7) == (0, 2), "regex navigation wraps using actual match lengths");
        var matches = new EditorMatchIndex(pattern, "v1 v222 v3");
        check(
            matches.Count == 3 && matches.At(2) == new EditorHit(3, 4, 2) && matches.FirstAtOrAfter(6) == 3 && matches.FirstAtOrAfter(11) == 1,
            "find shows current and total for variable-length regex"
        );
        check(matches.Between(5, 9, 30).Select(h => h.Number).SequenceEqual([2, 3]), "visible matches include partially visible ranges");
        var dense = new EditorMatchIndex(new("a"), new string('a', 4 * 1024 * 1024));
        check(
            dense.Count == 4194304 && dense.At(dense.Count).Index == 4194303 && dense.FirstAtOrAfter(256) == 257 && dense.Between(100000, 4000000, 8).Count == 8,
            "bounded editor marks and exact count at 4 MiB"
        );
        var zeroWidth = new EditorMatchIndex(new("(?=a)", regex: true), new string('a', 600));
        check(zeroWidth.Count == 600 && zeroWidth.At(513).Index == 512 && zeroWidth.Between(0, 600, 32).Count == 0, "zero-width results advance and have no painted width");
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
        var first = (await repo.BlameEditorLines(name, 1, 10))[1];
        check(first is { Author: "测试作者", Summary: "记录初始文本", When: not null }, "inline blame returns author, timestamp and summary");
        var draft = doc.BlameInput("a\n插入\nb");
        var lines = await repo.BlameEditorLines(name, 1, 3, draft);
        var moved = lines[3];
        var local = lines[2];
        check(lines[1].Author == moved.Author && moved.Summary == first!.Summary && moved.Number == 3, "nearby blame shares commit metadata across split runs");
        check(moved?.Id == first!.Id && local != null && local.Id.All(c => c == '0'), "inline blame tracks unsaved insertion without misattributing original lines");
        check(File.ReadAllText(path) == "a\r\nb", "draft blame never writes the worktree");
        check(await repo.CommittedLine(first.Id, name, 3, draft) == 2, "map a shifted draft line to HEAD with BOM and CRLF");
        check(await repo.CommittedLine(first.Id, name, 2, draft) == null, "an inserted line has no unrelated history");
        check(await repo.CommittedLine(first.Id, name, 4, draft + "\r\n") == null, "trailing editor row has no history");
        await CheckLineLog(dir, check);
        var search = new EditorSearch(@"^(a|b)$", wholeWord: true, regex: true);
        var results = await repo.SearchWorkspace(search, false, null, null, default);
        var only = results.Files.Single();
        check((await repo.SearchWorkspace(search, false, null, null, default, new("", name))).Count == 0, "excluded files never enter workspace replacements");
        check(only.Path == name && only.Hits.Select(h => h.Line).SequenceEqual([1, 2]), "workspace search respects ignore rules and normalized line numbers");
        check((await repo.SearchWorkspace(search, true, null, null, default)).Count == 3, "workspace search can include ignored files");
        check((await repo.SearchWorkspace(search, false, name, "draft", default)).Count == 0, "workspace search sees unsaved edits");
        check(repo.ReplaceWorkspaceFile(only, search, "x$1", only.Hits[1]) && File.ReadAllText(path) == "a\r\nxb", "replace one workspace hit");
        try
        {
            repo.ReplaceWorkspaceFile(only, search, "wrong");
            throw new Exception("stale workspace search");
        }
        catch (FileChangedException)
        {
            check(File.ReadAllText(path) == "a\r\nxb", "workspace replacement rejects stale results");
        }
        var restore = new EditorSearch("x(b)", regex: true);
        var updated = await repo.SearchWorkspace(restore, false, null, null, default);
        check(
            repo.ReplaceWorkspaceFile(updated.Files.Single(), restore, "$1") && File.ReadAllBytes(path).SequenceEqual(new byte[] { 239, 187, 191, 97, 13, 10, 98 }),
            "workspace replace all preserves BOM and CRLF"
        );
        var many = await repo.SearchWorkspace(new("a"), false, name, new string('a', 100000), default);
        check(many.Files[0].Hits[20] is { PreviewStart: 8, Offset: 20, Length: 1 }, "workspace snippet highlights the selected occurrence on long lines");
        check(many.Truncated && many.Count == 2000, "bound workspace results for repetitive text");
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

    static async Task CheckLineLog(DirectoryInfo dir, Action<bool, string> check)
    {
        var repo = await Repository.Init(Path.Combine(dir.FullName, "line-history"));
        await repo.SetIdentity("测试作者", "test@example.invalid");
        const string path = "中文 [1].txt";
        async Task Save(string text, string subject)
        {
            File.WriteAllText(repo.WorkPath(path), text);
            await repo.Stage(null);
            await repo.Commit(subject);
        }
        await Save("first\nsecond\nthird\n", "initial");
        await Save("first\nupdated\nthird\n", "update");
        await Save("new\nfirst\nupdated\nthird\n", "insert");
        var head = (await repo.History())[0].Id;
        var log = await repo.LineHistory(head, path, 3);
        check(log.Select(r => r.Subject).SequenceEqual(["update", "initial"]), "line history follows line moves and omits other changes");
        check((await repo.LineHistory(head, path, 3, skip: 1, count: 1)).Single().Id == log[1].Id, "line history paging");
        check(await repo.CommittedLine(head, path, 2, "first\nupdated\nthird\n") == 3, "deleting a preceding row preserves the right commit");
    }
}
