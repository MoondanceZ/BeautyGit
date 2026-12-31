namespace BeautyGit;

public sealed partial class MainPage
{
    void OpenFileCommit(string id) => Run("定位到提交", () => GoToCommit(id));

    static Node FileContext(string path, string label, bool directory = false) =>
        Box("line fileLogContext", directory ? Icon(L.Folder, 14, "muted") : FileIcon(path), T(path, "small strong grow wrap"), T(label, "tiny muted"));

    void FileHistory(string path, bool directory = false) => Run(directory ? "读取目录历史" : "读取文件历史", async () =>
        {
            var repository = repo!;
            const int limit = Repository.HistoryPageSize;
            var first = await repository.History(path: path, count: limit + 1, ct: lifetime.Token, follow: !directory);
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
                    var rows = await repository.History(entries.Count - 1, path, count: limit + 2, ct: lifetime.Token, follow: !directory);
                    if (dialog != Content)
                        return;
                    if (rows.Length == 0 || rows[0].Id != entries[^1].Id)
                        throw new InvalidOperationException("文件历史已变化，请重新打开。");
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
                    FileContext(path, "单击定位到提交", directory),
                    entries.Count == 0 ? T(directory ? "暂无目录变更历史" : "暂无文件历史", "muted small") : list
                );
            }
            Show(directory ? "目录内容变更历史" : "文件历史", Content);
        });

    void BlameView(string head, string path, string? label = null) => Run("读取逐行追溯", async () =>
        {
            var tag = string.IsNullOrWhiteSpace(label) ? "HEAD" : label;
            var lines = await repo!.BlameAt(head, path, lifetime.Token);
            var filter = "";
            var limit = 120;
            Node Row(BlameLine line)
            {
                var row = Hit(
                    "line logChoice blameChoice",
                    () => OpenFileCommit(line.Id),
                    T(line.Id[..8], "mono accent"),
                    T(line.Author, "small muted fileLogAuthor"),
                    T(line.Date, "tiny muted"),
                    T(line.Number.ToString(), "blameNumber mono muted"),
                    T(line.Content.Replace("\t", "    "), "mono grow wrap")
                );
                row.Key = line.Number.ToString();
                row.AriaLabel = line.Id;
                return row;
            }
            Node Content()
            {
                var visible = lines.Where(l => Match(l.Content, filter) || Match(l.Author, filter) || Match(l.Id, filter)).Take(limit + 1).ToArray();
                var list = ListBox("column scroll fileLogList", visible.Take(limit).Select(Row));
                list.Key = filter;
                if (visible.Length > limit)
                    GrowAtEnd(list, () => limit += 120);
                return Box(
                    "column listGroup",
                    FileContext(path, tag == "HEAD" ? "HEAD · " + head[..8] : tag),
                    Box(
                        "line blameFilter",
                        Search(
                            "搜索代码、作者或哈希",
                            filter,
                            s =>
                                Update(() =>
                                {
                                    filter = s;
                                    limit = 120;
                                }),
                            "blameQuery"
                        ),
                        Gap(),
                        T("单击定位到提交", "tiny muted")
                    ),
                    visible.Length == 0 ? T(lines.Length == 0 ? "空文件" : "没有匹配的行", "small muted") : list
                );
            }
            Show($"逐行追溯 ({tag})", Content);
        });
}
