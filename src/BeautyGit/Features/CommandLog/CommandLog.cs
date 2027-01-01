namespace BeautyGit;

public sealed partial class MainPage
{
    static string CommandLogTitle => Strings.GitCommandLog;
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
        public string Text => Strings.CommandLogExit(Entry.CompletedAt, RepositoryName, Duration, Entry.ExitCode, Command);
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
        void Copy(string text, int count) => RunReadOnly(Strings.CopyLog, () => CopyToClipboard(text, Strings.LogEntriesCopied(count)));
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
                    Tool(L.Copy, Strings.CopyEntry, () => Copy(row.Text, 1), "copyLogEntry")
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
                            rows.Length == 0 ? Strings.NoCommandsInThisSession
                                : onlyNonzero && nonzero == 0 ? Strings.NoNonzeroExits
                                : Strings.NoMatchingCommands,
                            "small"
                        )
                    )
                );
            return Box(
                "column listGroup logContent",
                Box(
                    "line logToolbar",
                    Box("line logFilters", FilterButton(false, Strings.All, rows.Length), FilterButton(true, Strings.NonzeroExits, nonzero)),
                    Gap(),
                    Search(Strings.SearchCommandsFlagsOrRepositories, search, v => Filter(() => search = v), "commandSearch"),
                    matches.Length == 0
                        ? Box("btn blockedAction", Icon(L.Copy, 15), T(Strings.CopyLog))
                        : Btn(
                            matches.Length == rows.Length ? Strings.CopyLog : Strings.CopyResults,
                            () => Copy(string.Join(Environment.NewLine, matches.Select(r => r.Text)), matches.Length),
                            L.Copy,
                            "outline copyLogs"
                        )
                ),
                Box(
                    "column listGroup logTable",
                    Box(
                        "line logLine logHeading",
                        Hit("line logTime logSort", () => Filter(() => newestFirst = !newestFirst), T(Strings.Finished), Icon(newestFirst ? L.ArrowDown : L.ArrowUp, 13)),
                        T(Strings.CommandAndOptions, "grow"),
                        T(Strings.Repository, "logRepo"),
                        T(Strings.Duration, "logDuration"),
                        T(Strings.CommandLogExitCode, "logStatus"),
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
                        showPerformance ? Strings.ShowsTheLatest100TimingsPerOperation
                            : matches.Length != rows.Length ? Strings.ShowingOfEntries(matches.Length, rows.Length)
                            : Strings.ShowingTheLatestEntriesThisSessionSome(CommandLimit),
                        "small"
                    ),
                    !showPerformance && transfers.Count > 0 ? Btn(Strings.RepositoryTasks, ShowTransfers, null, "flat accent transferHistory") : null,
                    Btn(showPerformance ? Strings.BackToLog : Strings.Performance, () => Update(() => showPerformance = !showPerformance), null, "flat accent perfToggle")
                ),
            kind: DialogKind.CommandLog
        );
    }
}
