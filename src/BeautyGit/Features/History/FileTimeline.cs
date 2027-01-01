namespace BeautyGit;

public sealed partial class MainPage
{
    bool dialogExpanded;

    void OpenFileCommit(string id) => QueryRepository(token => GoToCommit(id, token));

    static Node FileContext(string path, string label, bool directory = false) =>
        Box("line fileLogContext", directory ? Icon(L.Folder, 14, "muted") : FileIcon(path), T(path, "small strong grow wrap"), T(label, "tiny muted"));

    void EditorLineHistory(LocalEditor file, string path, int line) =>
        QueryRepository(async token =>
        {
            var head = data!.Head!;
            var original = await repo!.CommittedLine(head, path, line, file.Document!.BlameInput(file.Text), token);
            token.ThrowIfCancellationRequested();
            await ShowFileHistory(path, token, line: (head, line, original));
        });

    void FileHistory(string path, bool directory = false) => QueryRepository(token => ShowFileHistory(path, token, directory));

    async Task ShowFileHistory(string path, CancellationToken token, bool directory = false, (string Head, int Number, int? Original)? line = null)
    {
        var repository = repo!;
        const int limit = Repository.HistoryPageSize;
        Task<Revision[]> Read(int skip, int count, CancellationToken ct) =>
            line is { } target
                ? target.Original is int original
                    ? repository.LineHistory(target.Head, path, original, skip, count, ct)
                    : Task.FromResult(Array.Empty<Revision>())
                : repository.History(skip, path, count: count, ct: ct, follow: !directory);
        var first = await Read(0, limit + 1, token);
        token.ThrowIfCancellationRequested();
        var entries = first.Take(limit).ToList();
        bool more = first.Length > limit,
            reading = false;
        async void Next()
        {
            if (reading || !more || dialog != Content)
                return;
            reading = true;
            try
            {
                var rows = await Read(entries.Count - 1, limit + 2, lifetime.Token);
                if (dialog != Content)
                    return;
                if (rows.Length == 0 || rows[0].Id != entries[^1].Id)
                    throw new InvalidOperationException(Strings.FileHistoryChangedReopenIt);
                entries.AddRange(rows.Skip(1).Take(limit));
                more = rows.Length > limit + 1;
            }
            catch (Exception ex)
            {
                if (dialog == Content)
                {
                    more = false;
                    error = ex.Message;
                }
            }
            finally
            {
                reading = false;
                if (IsMounted && dialog == Content)
                    Invalidate();
            }
        }
        Node Row(Revision r)
        {
            var row = Hit(
                "line logChoice historyChoice",
                () => OpenFileCommit(r.Id),
                T(r.Short, "mono accent"),
                T(r.Subject, "grow small wrap"),
                Box("line fileLogAuthor", prefs.Avatars ? Avatar(r, 20) : null, T(r.Author, "small muted grow")),
                T(r.When.ToString("yyyy-MM-dd HH:mm"), "tiny muted")
            );
            row.AriaLabel = r.Id;
            row.Key = r.Id;
            return row;
        }
        Node Content()
        {
            var list = ListBox("column scroll fileLogList", entries.Select(Row));
            if (more && !reading)
                GrowAtEnd(list, Next);
            return Box(
                "column listGroup",
                FileContext(path, line is { } target ? Strings.FileTimelineLine(target.Number) : Strings.ClickToLocateCommit, directory),
                entries.Count == 0
                    ? T(
                        line != null ? Strings.NoHistoryForThisUncommittedLine
                            : directory ? Strings.NoFolderHistory
                            : Strings.NoFileHistory,
                        "muted small"
                    )
                    : list
            );
        }
        Show(
            line != null ? Strings.LineHistory
                : directory ? Strings.FolderHistory
                : Strings.FileHistory,
            Content,
            kind: DialogKind.FileLog
        );
    }

    static int BlameAgeBucket(BlameLine line, long minTime, long maxTime)
    {
        if (line.When is not { } when)
            return 1;
        var span = maxTime - minTime;
        if (span <= 0)
            return 4;
        var ratio = (double)(when.ToUnixTimeSeconds() - minTime) / span;
        return Math.Clamp((int)Math.Floor(ratio * 5), 0, 4);
    }

    static string BlameStamp(BlameLine line) => line.When is { } when ? when.ToString("yyyy/M/d HH:mm") : line.Date;

    static string BlameTooltip(BlameLine line)
    {
        var head = $"{line.Id[..Math.Min(8, line.Id.Length)]} · {line.Author} · {BlameStamp(line)}";
        return string.IsNullOrWhiteSpace(line.Summary) ? head : $"{head}\n{line.Summary}";
    }

    Node BlameCanvas(
        BlameLine[] allLines,
        BlameLine[] visible,
        string path,
        int limit,
        Action loadMore,
        string? activeCommit,
        Action<string?> setHoveredCommit,
        Action<string?> setPinnedCommit,
        Action<string> jumpToCommit,
        string listKey,
        bool embedded = false,
        Action? openInTree = null
    )
    {
        long minTime = long.MaxValue,
            maxTime = long.MinValue;
        foreach (var item in allLines)
        {
            if (item.When is not { } when)
                continue;
            var s = when.ToUnixTimeSeconds();
            if (s < minTime)
                minTime = s;
            if (s > maxTime)
                maxTime = s;
        }
        var shown = visible.Take(limit).ToArray();
        var syntax = new SourceHighlighter(path);
        var rendered = new List<Node>(shown.Length);
        var previousId = "";
        foreach (var line in shown)
        {
            var groupStart = line.Id != previousId;
            previousId = line.Id;
            var same = activeCommit == line.Id;
            var age = BlameAgeBucket(line, minTime, maxTime);
            var commitId = line.Id;
            var gutter = Hit(
                "line blameChoice blameGutter" + (groupStart ? " blameGroupStart" : "") + (same ? " blameSameGutter" : ""),
                () =>
                {
                    if (embedded)
                        setPinnedCommit(commitId);
                    else
                        jumpToCommit(commitId);
                },
                Box("blameAge blameAge" + age),
                groupStart
                    ? Box(
                        "line grow blameMeta",
                        prefs.Avatars ? AuthorBadge(line.Author, line.Mail, 18, prefs.AvatarStyle, Photo(line.Author, line.Mail)) : null,
                        T($"{BlameStamp(line)} - {line.Author}", "tiny blameAuthorText grow")
                    )
                    : Box("grow")
            );
            gutter.AriaLabel = commitId;
            gutter.OnClick = e =>
            {
                e.StopPropagation();
                if (embedded)
                {
                    if (e.ClickCount >= 2)
                        jumpToCommit(commitId);
                    else
                        setPinnedCommit(commitId);
                }
                else
                    jumpToCommit(commitId);
            };
            var code = SourceLine(line.Content, syntax, "blameCode grow");
            var codeWrap = Box("line grow blameCodeArea", T(line.Number.ToString(), "blameNumber mono" + (same ? " strong" : " muted")), code);
            codeWrap.OnPointerDown = _ => setPinnedCommit(commitId);
            var row = Box("line blameRow" + (groupStart && rendered.Count > 0 ? " blameBlockTop" : "") + (same ? " blameSame" : ""), Hint(BlameTooltip(line), gutter), codeWrap);
            row.Key = line.Number.ToString();
            row.AriaLabel = commitId;
            row.OnPointerEnter = _ =>
            {
                if (!embedded)
                    setHoveredCommit(commitId);
            };
            rendered.Add(row);
        }

        var list = ListBox("column scroll fileLogList blameList" + (embedded ? " grow embeddedBlameList" : ""), rendered);
        list.Key = listKey;
        if (visible.Length > limit)
            GrowAtEnd(list, loadMore);

        var focused = activeCommit == null ? null : allLines.FirstOrDefault(l => l.Id == activeCommit);
        Node? banner =
            focused == null
                ? null
                : Box(
                    "line blameBanner",
                    prefs.Avatars ? AuthorBadge(focused.Author, focused.Mail, 20, prefs.AvatarStyle, Photo(focused.Author, focused.Mail)) : null,
                    T(focused.Id[..Math.Min(8, focused.Id.Length)], "mono small accent"),
                    T(string.IsNullOrWhiteSpace(focused.Summary) ? Strings.NoCommitMessage : focused.Summary, "small strong grow"),
                    T($"{focused.Author} · {BlameStamp(focused)}", "tiny muted"),
                    openInTree != null ? Btn(Strings.OpenInFileTree, openInTree, L.FolderOpen, "flat accent openBlameTreeBtn") : null,
                    Btn(Strings.LocateCommit, () => jumpToCommit(focused.Id), LocateIcon, "flat accent blameJumpBtn")
                );

        return Box("column grow blameCanvas", banner, visible.Length == 0 ? T(allLines.Length == 0 ? Strings.EmptyFile : Strings.NoMatchingLines, "small muted") : list);
    }

    void BlameView(string head, string path, string? label = null) =>
        QueryRepository(async token =>
        {
            var tag = string.IsNullOrWhiteSpace(label) ? "HEAD" : label;
            var lines = await repo!.BlameAt(head, path, token);
            token.ThrowIfCancellationRequested();
            var filter = "";
            var limit = 160;
            string? hoveredCommit = lines.FirstOrDefault()?.Id;
            string? pinnedCommit = null;
            Node Content()
            {
                var activeCommit = pinnedCommit ?? hoveredCommit;
                var visible = string.IsNullOrWhiteSpace(filter)
                    ? lines
                    : lines.Where(l => Match(l.Content, filter) || Match(l.Author, filter) || Match(l.Id, filter) || Match(l.Summary, filter)).ToArray();
                return Box(
                    "column listGroup grow",
                    FileContext(path, tag == "HEAD" ? "HEAD · " + head[..8] : tag),
                    Box(
                        "line blameFilter",
                        Search(
                            Strings.SearchCodeAuthorMessageOrHash,
                            filter,
                            s =>
                                Update(() =>
                                {
                                    filter = s;
                                    limit = 160;
                                }),
                            "blameQuery"
                        ),
                        Gap(),
                        T(Strings.ClickCodeToSelectAndCopyClick, "tiny muted")
                    ),
                    BlameCanvas(
                        lines,
                        visible,
                        path,
                        limit,
                        () => Update(() => limit += 160),
                        activeCommit,
                        id =>
                        {
                            if (pinnedCommit == null && hoveredCommit != id)
                                Update(() => hoveredCommit = id);
                        },
                        id =>
                        {
                            if (pinnedCommit != id)
                                Update(() => pinnedCommit = id);
                        },
                        OpenFileCommit,
                        filter,
                        openInTree: () => OpenBlameInFileTree(head, path, lines, activeCommit)
                    )
                );
            }
            Show(Strings.FileTimelineBlame(tag), Content, kind: DialogKind.FileLog);
        });
}
