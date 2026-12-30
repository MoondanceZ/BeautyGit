using BeautyGit.Core;

static class FastReadChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        static Revision Row(string id, params string[] parents) => new(id, parents, "", "", DateTimeOffset.UnixEpoch, "", "");
        var graph = HistoryGraph.Trace([Row("a", "b", "c", "d"), Row("b", "d"), Row("c", "d"), Row("d")]);
        test(
            graph[1].LaneCount == 3
                && graph[1].Edges.SequenceEqual([new GraphEdge(1, 1, 1), new(2, 0, 2), new(0, 0, 0)])
                && graph[3] is { Lane: 0, Color: 0, Incoming: true, Edges.Length: 0 },
            "converging lanes preserve prior colors and edge order"
        );
        test(
            LineEdit.Between("abc123def", "abc12def") is [{ OldStart: 5, OldEnd: 6, NewStart: 5, NewEnd: 5 }]
                && LineEdit.Between("a\u0301", "a\u0300") is [{ OldStart: 0, OldEnd: 2, NewStart: 0, NewEnd: 2 }]
                && LineEdit.Between("x\r\n", "x\n") is [{ OldStart: 1, OldEnd: 3, NewStart: 1, NewEnd: 2 }],
            "line edits keep ASCII offsets, combining marks and CRLF boundaries"
        );

        static bool SameSyntax(string path, params string[] lines)
        {
            var full = new SourceHighlighter(path);
            var jump = new SourceHighlighter(path);
            foreach (var line in lines)
            {
                if (!full.Highlight(line).SequenceEqual(jump.Copy().Highlight(line)))
                    return false;
                jump.Advance(line);
            }
            return true;
        }
        test(
            SameSyntax("a.cs", "// /*", "class A { /*", "文档", "*/ string s = \"\"\"", "class", "\"\"\";", "}")
                && SameSyntax("a.py", "x = '''", "if True:", "'''", "return False")
                && SameSyntax("a.ps1", "<#", "function F", "#>", "$true")
                && SameSyntax("a.sql", "SELECT /*", "SELECT 1", "*/ NULL")
                && SameSyntax("a.vue", "<template>", "<!--", "<p/>", "-->", "<script lang='ts'>", "/*", "let i = 2", "*/", "</script>", "<style>", "a { color: red }")
                && SameSyntax("a.md", "```typescript", "/*", "const a = 1", "*/", "```", "# title"),
            "skipping offscreen lines retains comment, literal, markup and fenced code state"
        );

        var repo = await Repository.Init(root.CreateSubdirectory("read previews").FullName);
        async Task Git(params string[] args) => (await Runner.Run(repo.Root, "git", args)).Require();
        await Git("config", "core.autocrlf", "false");
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.hooksPath", Path.Combine(repo.Root, "disabled-hooks"));
        await repo.SetIdentity("Preview", "preview@example.invalid");
        const string name = "测试 𠮷.txt";
        const int limit = 1_048_576;
        File.WriteAllText(repo.WorkPath(name), "\uFEFF正文\r\n");
        File.WriteAllText(repo.WorkPath("empty"), "");
        File.WriteAllBytes(repo.WorkPath("binary"), [65, 0, 66]);
        File.WriteAllText(repo.WorkPath("limit"), new string('a', limit));
        File.WriteAllText(repo.WorkPath("over"), new string('b', limit + 1));
        await repo.Stage(null);
        await repo.Commit("preview");
        File.WriteAllText(repo.WorkPath(name), "暂存\n尾行");
        await repo.Stage(null);
        File.WriteAllText(repo.WorkPath(name), "未暂存");
        var head = (await repo.History()).Single().Id;
        test(
            (await repo.ReadFile(new(name, head))).Text == "正文\r\n"
                && (await repo.ReadFile(new(name, FileVersion.Index))).Text == "暂存\n尾行"
                && (await repo.ReadFile(new(name, null))).Text == "未暂存",
            "preview distinguishes commit, index and working file"
        );
        test(
            (await repo.ReadFile(new("empty", head))).Message == "空文件"
                && (await repo.ReadFile(new("binary", head))).Message == "二进制文件"
                && (await repo.ReadFile(new("limit", head))).Text.Length == limit
                && (await repo.ReadFile(new("over", head))).Message?.Contains("1 MiB") == true,
            "object preview applies byte limit inclusively and handles empty and binary files"
        );
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        int logged = 0;
        repo.CommandLogged += _ => logged++;
        bool cancelled = false;
        try
        {
            await repo.History(ct: cancel.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        test(cancelled && logged == 0, "cancelled queued reads do not launch Git");
    }
}
