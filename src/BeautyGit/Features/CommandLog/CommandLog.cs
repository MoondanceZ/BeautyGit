namespace BeautyGit;

public sealed partial class MainPage
{
    const string CommandLogTitle = "Git 命令日志";
    const int CommandLimit = 200;
    readonly List<GitCommandEntry> commands = [];

    void RecordCommand(GitCommandEntry entry)
    {
        lock (commands)
        {
            commands.Add(entry);
            if (commands.Count > CommandLimit)
                commands.RemoveAt(0);
        }
    }

    sealed record LogRow(GitCommandEntry Entry, string RepositoryName)
    {
        public string Duration => Entry.Duration.TotalSeconds >= 1 ? $"{Entry.Duration.TotalSeconds:0.00} s" : $"{Entry.Duration.TotalMilliseconds:0} ms";
        public string Command => Entry.Options.Length == 0 ? $"git {Entry.Name}" : $"git {Entry.Name} {Entry.Options}";
        public string Text => $"{Entry.CompletedAt:yyyy-MM-dd HH:mm:ss}  {RepositoryName}  {Duration}  退出码 {Entry.ExitCode}  {Command}";
    }

    void ShowCommandLog() => ShowCommandLog(false);

    void ShowCommandLog(bool showPerformance)
    {
        GitCommandEntry[] snapshot;
        lock (commands)
            snapshot = [.. commands];
        var rows = snapshot.Select(e => new LogRow(e, projects.DisplayName(e.Root))).OrderByDescending(r => r.Entry.CompletedAt).ToArray();
        var matches = rows;
        var nonzero = rows.Count(r => r.Entry.ExitCode != 0);
        bool onlyNonzero = false,
            newestFirst = true;
        var search = "";
        var limit = 50;

        void Filter(Action change) =>
            Update(() =>
            {
                change();
                limit = 50;
                matches = rows.Where(r => (!onlyNonzero || r.Entry.ExitCode != 0) && (Match(r.Command, search) || Match(r.RepositoryName, search))).ToArray();
                if (!newestFirst)
                    Array.Reverse(matches);
            });
        void Copy(string text, int count) => RunReadOnly("复制日志", () => CopyToClipboard(text, $"已复制 {count} 条日志"));
        Node FilterButton(bool nonzeroOnly, string label, int count) =>
            Hit(
                "line logFilter " + (nonzeroOnly ? "logNonzero" : "logAll") + (onlyNonzero == nonzeroOnly ? " logFilterActive" : ""),
                () => Filter(() => onlyNonzero = nonzeroOnly),
                T(label, "small"),
                T(count.ToString(), "tiny")
            );

        Node Entry(LogRow row)
        {
            var e = row.Entry;
            var status = e.ExitCode switch
            {
                0 => "logOk",
                1 => "logNotice",
                _ => "logError",
            };
            var icon = e.ExitCode switch
            {
                0 => L.CircleCheck,
                1 => L.CircleAlert,
                _ => L.CircleX,
            };
            var tech = summaries.GetValueOrDefault(e.Root)?.Technology ?? Technology.Empty;
            return Box(
                "column logEntry",
                Box(
                    "line logLine",
                    Hint(e.CompletedAt.ToString("yyyy-MM-dd HH:mm:ss"), T(e.CompletedAt.ToString("HH:mm:ss"), "logTime mono muted")),
                    Box("line grow logCommand", T("git", "mono accent"), T(e.Name, "mono strong grow")),
                    Box("line logRepo", Logo(tech.Icon, 14), Hint(e.Root, T(row.RepositoryName, "small muted grow"))),
                    T(row.Duration, "logDuration mono"),
                    Box("line logStatus " + status, Icon(icon, 14), T(e.ExitCode.ToString(), "mono")),
                    Tool(L.Copy, "复制这条日志", () => Copy(row.Text, 1), "copyLogEntry")
                ),
                e.Options.Length == 0 ? null : T(e.Options, "logOptions mono wrap")
            );
        }
        Node Content()
        {
            var list = ListBox("column scroll logList", matches.Take(limit).Select(Entry));
            list.Key = $"{onlyNonzero}-{newestFirst}-{search}";
            if (matches.Length > limit)
                GrowAtEnd(list, () => limit += 50);
            if (matches.Length == 0)
                list.Children.Add(
                    Box(
                        "empty grow",
                        Icon(L.Terminal, 27),
                        T(
                            rows.Length == 0 ? "本次会话还没有命令日志"
                                : onlyNonzero && nonzero == 0 ? "没有非零退出记录"
                                : "没有找到匹配的日志",
                            "small"
                        )
                    )
                );
            return Box(
                "column listGroup logContent",
                Box(
                    "line logToolbar",
                    Box("line logFilters", FilterButton(false, "全部", rows.Length), FilterButton(true, "非零退出码", nonzero)),
                    Gap(),
                    Search("搜索命令、选项或仓库", search, v => Filter(() => search = v), "commandSearch"),
                    matches.Length == 0
                        ? Box("btn blockedAction", Icon(L.Copy, 15), T("复制日志"))
                        : Btn(
                            matches.Length == rows.Length ? "复制日志" : "复制结果",
                            () => Copy(string.Join(Environment.NewLine, matches.Select(r => r.Text)), matches.Length),
                            L.Copy,
                            "outline copyLogs"
                        )
                ),
                Box(
                    "column listGroup logTable",
                    Box(
                        "line logLine logHeading",
                        Hit("line logTime logSort", () => Filter(() => newestFirst = !newestFirst), T("完成时间"), Icon(newestFirst ? L.ArrowDown : L.ArrowUp, 13)),
                        T("命令与选项", "grow"),
                        T("仓库", "logRepo"),
                        T("耗时", "logDuration"),
                        T("退出码", "logStatus"),
                        Box("logAction")
                    ),
                    list
                )
            );
        }
        Show(
            CommandLogTitle,
            () => showPerformance ? PerformancePanel() : Content(),
            footer: () =>
                Box(
                    "line muted",
                    Icon(L.Info, 14),
                    T(
                        showPerformance ? "本次会话每项保留最近 100 次耗时，P95 表示 95% 的操作在该时间内完成。"
                            : matches.Length != rows.Length ? $"找到 {matches.Length} 条记录，共 {rows.Length} 条。"
                            : $"仅显示本次会话最近 {CommandLimit} 条记录，已省略部分命令参数。",
                        "small"
                    ),
                    !showPerformance && transfers.Count > 0 ? Btn("仓库任务", ShowTransfers, null, "flat accent transferHistory") : null,
                    Btn(showPerformance ? "返回日志" : "性能统计", () => Update(() => showPerformance = !showPerformance), null, "flat accent perfToggle")
                )
        );
    }
}
