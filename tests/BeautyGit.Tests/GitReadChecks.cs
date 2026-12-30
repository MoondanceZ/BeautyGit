using BeautyGit.Core;

static class GitReadChecks
{
    public static async Task Run(DirectoryInfo root, Action<bool, string> test)
    {
        var source = await Repository.Init(root.CreateSubdirectory("pooled reads").FullName);
        string first = new('a', 8191);
        string longLine = new string('测', 100_000) + "𠮷";
        string payload = first + "\r\n\n" + longLine + "\n末行";
        string hash = (await Runner.Run(source.Root, "git", ["hash-object", "-w", "--stdin"], payload)).Require().Trim();
        Task<CommandResult> Read(int limit, Action<string>? callback = null) =>
            Runner.Run(source.Root, "git", ["cat-file", "blob", hash], maxChars: limit, stdoutLine: callback, timeoutSeconds: 20);
        var lines = new List<string>();
        var results = await Task.WhenAll(Read(payload.Length), Read(longLine.Length, lines.Add), Read(payload.Length));
        test(results[0].Require() == payload && results[2].Require() == payload, "concurrent reads preserve large output exactly at the limit");
        test(
            results[1].Require() == "" && lines.SequenceEqual([first, "", longLine, "末行"]),
            "streaming handles split CRLF, empty and long lines, surrogate pairs and no final LF"
        );
        static async Task<bool> Refused(Task<CommandResult> read, string reason)
        {
            try
            {
                await read;
                return false;
            }
            catch (InvalidOperationException e)
            {
                return e.Message.Contains(reason);
            }
        }
        test(
            await Refused(Read(payload.Length - 1), "输出超过") && await Refused(Read(longLine.Length - 1, _ => { }), "单条记录超过"),
            "pooled capacity never changes output or record limits"
        );
        int calls = 0;
        test(await Refused(Read(payload.Length, _ =>
                {
                    calls++;
                    throw new InvalidOperationException("stop reading");
                }), "stop reading") && calls == 1 && (await Read(payload.Length)).Require() == payload, "drain the pipe on callback failure and reuse buffers safely");

        const string name = "变更 𠮷.txt";
        var path = source.WorkPath(name);
        File.WriteAllText(path, "\uFEFF" + longLine);
        var large = await source.ReadFile(new(name, null));
        File.WriteAllBytes(path, [0, 65, 66]);
        var binary = await source.ReadFile(new(name, null));
        File.WriteAllText(path, "\uFEFF短");
        var small = await source.ReadFile(new(name, null));
        test(large.Text == longLine && binary.Message == "二进制文件" && small.Text == "短", "file preview uses actual bytes only and strips one UTF-8 BOM");
        await source.SetIdentity("批量读取", "reads@example.invalid");
        (await Runner.Run(source.Root, "git", ["config", "commit.gpgsign", "false"])).Require();
        await source.Stage(null);
        var title = "perf: " + new string('读', 9000) + " target 𠮷";
        await source.Commit(title);
        (await Runner.Run(source.Root, "git", ["tag", "decoration-only"])).Require();
        var row = (await source.History()).Single();
        var matches = await source.SearchHistory("TARGET");
        test(
            row.Parents.Length == 0
                && row.Subject == title
                && matches is [var match]
                && match.Id == row.Id
                && match.Subject == title
                && (await source.SearchHistory("decoration-only")).Length == 0,
            "history search spans reads and skips decoration-only hits"
        );

        var status = Repository.ParseStatus("R  新名字\0 旧\t名字\0 C  副本\0原件\0?? next\nfile\0");
        test(
            status is [{ Path: "新名字", From: " 旧\t名字" }, { Path: " 副本", From: "原件" }, { Path: "next\nfile", From: null }],
            "NUL-delimited status preserves renamed and copied paths without trimming"
        );
        const string file = " 目录\t新\n文件";
        string raw =
            $"说明\r\n\0\0\n:100644 100644 123abcd 987abcd R099\0旧名\0{file}\0"
            + ":100644 100644 1a00000 1b00000 M\0Case\0:100644 100644 1c00000 1d00000 M\0case\0"
            + $"1\t2\t\0旧名\0{file}\0-\t-\tcase\0"
            + "3\t0\tCase\0";
        var detail = CommitDetail.Parse(raw);
        test(
            detail.Body == "说明"
                && detail.Files is [{ Path: file, Previous: "旧名", Status: 'R' }, { Path: "case", Binary: true }, { Path: "Case", Added: 3 }]
                && detail.Added == 4
                && detail.Deleted == 2,
            "commit status and stats join by exact path, preserving tabs, newlines and case"
        );
        var line = PatchView.Parse("@@ -1 +1 @@\n-old\n+新 𠮷\r\n").Hunks[0].Lines[1];
        var same = new DiffLine('+', "新 𠮷", null, 1) { ChangeIndex = 0, Number = 1 };
        var set = new HashSet<DiffLine> { line };
        test(
            line == same && line.Text == "新 𠮷" && set.Contains(same) && (line with { Text = "after" }).Text == "after" && line.Text == "新 𠮷",
            "lazy line materialization preserves record equality, hash and independent copies"
        );
    }
}
