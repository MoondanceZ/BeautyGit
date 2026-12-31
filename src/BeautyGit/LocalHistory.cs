namespace BeautyGit;

public sealed partial class MainPage
{
    readonly Dictionary<string, Repository.DiscardUndo> discardBackups = new(Projects.Paths);

    void OfferUndo()
    {
        var path = repo!.Root;
        if (!discardBackups.TryGetValue(path, out var backup))
            return;
        Show(
            "撤销上次丢弃",
            () => Box("form", T("恢复以下文件丢弃前的内容和删除状态，保留暂存区。", "small wrap"), WorkNames([.. backup.Files])),
            "恢复更改",
            async () =>
            {
                if (!IsActiveTab(path))
                    throw new InvalidOperationException("请返回原仓库恢复。");
                await backup.Restore(lifetime.Token);
                discardBackups.Remove(path);
                Dismiss();
                await RefreshFiles();
                Notify(ToastKind.Success, "已恢复上次丢弃的更改");
            }
        );
    }

    void PriorDrafts() => Run("读取最近提交说明", async () =>
        {
            var messages = await repo!.PriorMessages(lifetime.Token);
            var filter = "";
            string? chosen = null;
            void Pick(string message) => Update(() => chosen = message);
            Node List()
            {
                var matches = messages.Where(x => Match(x, filter)).ToArray();
                return Box(
                    "form",
                    Search(
                        "筛选最近的提交说明",
                        filter,
                        x =>
                            Update(() =>
                            {
                                filter = x;
                                chosen = null;
                            }),
                        "priorSearch"
                    ),
                    ListBox(
                        "column scroll priorList",
                        matches.Select(m =>
                            Hit("line priorItem" + (m == chosen ? " on" : ""), () => Pick(m), Icon(m == chosen ? L.CircleCheck : L.Clock, 15), T(m.Split('\n')[0], "small grow"))
                        )
                    ),
                    matches.Length == 0 ? T("没有匹配的提交说明", "muted small") : null,
                    chosen == null ? null : Box("scroll priorText", T(chosen, "small wrap"))
                );
            }
            Show(
                "最近提交说明",
                List,
                string.IsNullOrWhiteSpace(commit) ? "填入草稿" : "替换草稿",
                () =>
                {
                    commit = chosen!;
                    return Task.CompletedTask;
                },
                () => chosen != null
            );
        });

    void ShowReflog() => Run("读取引用日志", async () =>
        {
            var source = repo!;
            List<RefLogEntry> records = [];
            var more = true;
            var reading = false;
            var filter = "";
            async Task Load()
            {
                var page = await source.Reflog(records.Count, lifetime.Token);
                records.AddRange(page);
                more = page.Length == 150;
                Invalidate();
            }
            await Load();
            void Recover(RefLogEntry item)
            {
                var branch = "recover/" + item.Id[..8];
                Show(
                    "从引用日志恢复分支",
                    () =>
                        Box(
                            "form",
                            T(item.Action, "strong wrap selectable"),
                            T(item.Id, "small mono wrap muted selectable"),
                            Field("新分支名称", Txt("分支名称", branch, x => branch = x, "recoverBranch", submit: true)),
                            T("仅创建分支，保留当前分支和工作区。", "muted small")
                        ),
                    "创建分支",
                    async () =>
                    {
                        await source.RecoverBranch(item.Id, branch, lifetime.Token);
                        Dismiss();
                        await Refresh();
                        Notify(ToastKind.Success, "已创建 " + branch.Trim());
                    },
                    () => !string.IsNullOrWhiteSpace(branch),
                    returnTo: List
                );
            }
            async void LoadMore()
            {
                if (reading || !more || dialog != Content)
                    return;
                reading = true;
                Invalidate();
                try
                {
                    var page = await source.Reflog(records.Count, lifetime.Token);
                    if (dialog != Content)
                        return;
                    records.AddRange(page);
                    more = page.Length == 150;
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
            Node Content()
            {
                var rows = records.Where(x => Match(x.Action, filter) || Match(x.Author, filter) || Match(x.Ref, filter) || Match(x.Id, filter)).ToArray();
                var body = Box("column scroll refLogRows");
                body.Key = filter;
                foreach (var row in rows)
                {
                    var split = row.Ref.LastIndexOf("@{", StringComparison.Ordinal);
                    var reference = split > 0 ? row.Ref[..split] : row.Ref;
                    var name = new RefLabel(reference, false).Name;
                    var when = split > 0 && DateTimeOffset.TryParse(row.Ref[(split + 2)..].TrimEnd('}'), out var date) ? date.ToString("yyyy-MM-dd HH:mm:ss") : "";
                    var action = row.Action.Length == 0 ? "更新引用" : row.Action;
                    body.Children.Add(
                        Box(
                            "line refLogRow",
                            Box(
                                "column grow",
                                Hint(action, T(action, "small medium")),
                                Box(
                                    "line refLogMeta",
                                    Hint(row.Id, T(row.Id[..10], "accent tiny mono")),
                                    CopyButton(row.Id, "复制提交哈希"),
                                    Icon(reference.StartsWith("refs/remotes/") ? L.Cloud : Graphic("branch"), 13, "muted"),
                                    Hint(row.Ref, T(when.Length == 0 ? row.Ref : name, "tiny refLogName")),
                                    Hint(row.Author, T(row.Author, "tiny refLogAuthor")),
                                    when.Length == 0 ? null : T(when, "tiny")
                                )
                            ),
                            Btn("恢复分支", () => Recover(row), Graphic("branch"), "flat accent recoverRef")
                        )
                    );
                }
                if (rows.Length == 0)
                    body.Children.Add(Box("empty grow", Icon(L.Search, 22, "muted"), T(filter.Length == 0 ? "暂无引用记录" : "没有匹配的引用记录", "small muted")));
                else if (reading)
                    body.Children.Add(Box("line refLogMore", Icon(L.LoaderCircle, 14, "muted"), T("正在加载较早记录…", "tiny muted")));
                if (more && !reading)
                    GrowAtEnd(body, LoadMore);
                return Box(
                    "form",
                    Box(
                        "line",
                        Search("搜索操作、分支、作者或哈希", filter, v => Update(() => filter = v), "reflogSearch"),
                        T(more && filter.Length == 0 ? $"{rows.Length}+ 条记录" : $"{rows.Length} 条记录", "tiny")
                    ),
                    body
                );
            }
            void List() => Show("引用日志 · Reflog", Content);
            List();
        });
}
