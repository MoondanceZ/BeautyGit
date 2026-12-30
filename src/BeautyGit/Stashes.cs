namespace BeautyGit;

public sealed partial class MainPage
{
    StashEntry? selectedStash;
    PreviewBrowser? stashBrowser;
    string stashFilter = "";
    bool stashIndex;
    int stashLimit = 100;

    void ResetStorage(bool refresh = false, bool open = true)
    {
        ClearFileSelection();
        stashBrowser?.Cancel();
        stashBrowser = null;
        if (!refresh)
        {
            stashFilter = "";
            stashIndex = false;
            selectedStash = null;
            stashLimit = 100;
        }
        if (open && page == "stash")
            OpenStashPage();
    }

    bool MatchStash(StashEntry entry) => Match(entry.Reference + " " + entry.Subject + " " + entry.Id, stashFilter);

    void OpenStashPage()
    {
        focusDiff = false;
        var items = data!.Stashes.Where(MatchStash);
        var target = items.FirstOrDefault(x => x.Id == selectedStash?.Id) ?? items.FirstOrDefault();
        if (target != selectedStash || stashBrowser == null)
            SelectStash(target);
    }

    void SelectStash(StashEntry? entry, bool? index = null, string? prefer = null)
    {
        stashBrowser?.Cancel();
        stashBrowser = null;
        selectedStash = entry;
        if (entry == null)
        {
            Invalidate();
            return;
        }
        stashIndex = index ?? false;
        var repository = repo!;
        var staged = stashIndex;
        stashBrowser = new(this);
        stashBrowser.Load(
            async ct =>
            {
                var preview = await repository.PreviewStash(entry, staged, ct);
                return new(preview.Changes, (file, token) => repository.StashFile(preview, file, token), Stash: preview);
            },
            prefer
        );
    }

    static Node StashSummary(StashEntry entry) =>
        Box(
            "column commitCard",
            Box(
                "line",
                Icon(StashIcon, 16, "accent"),
                T(entry.Reference, "mono medium"),
                T(entry.Branch, "small grow wrap"),
                T(entry.When.ToString("yyyy-MM-dd HH:mm"), "tiny muted")
            ),
            T(entry.Message, "wrap strong")
        );

    async Task RestoreStash(Func<Task> action)
    {
        var success = false;
        try
        {
            await action();
            success = true;
        }
        finally
        {
            await Refresh();
            var conflicts = data!.Changes.Any(c => c.Conflict);
            if (success || conflicts)
            {
                stashBrowser?.Cancel();
                stashBrowser = null;
                page = "work";
                focusDiff = false;
                closedGroups.Clear();
                if (conflicts)
                    Dismiss();
                await PreviewChange();
            }
        }
    }

    void ApplyStored(StashEntry entry, bool pop)
    {
        var s = data!;
        var restore = false;
        var label = pop ? "弹出" : "应用";
        Show(
            label + "储藏",
            () =>
                Box(
                    "form",
                    StashSummary(entry),
                    FlowRef("目标分支", s.Branch, s.Head),
                    T(pop ? "将修改恢复到工作区。成功后删除这条储藏，冲突时保留。" : "将修改恢复到工作区，并保留这条储藏。", "small wrap"),
                    Option("restoreIndex", "恢复暂存状态", restore, () => Update(() => restore = !restore))
                ),
            label,
            () => RestoreStash(() => repo!.ApplyStash(s, entry, pop, restore, lifetime.Token))
        );
    }

    void RemoveStored(StashEntry entry) =>
        Show(
            "删除储藏",
            () => Box("form", StashSummary(entry), T("此操作不会修改工作区。删除后将无法从储藏列表恢复这条记录。", "small wrap")),
            "删除储藏",
            () => WithRefresh(() => repo!.DropStash(entry, lifetime.Token))
        );

    void BranchStored(StashEntry entry)
    {
        var s = data!;
        var name = "";
        Show(
            "从储藏创建分支",
            () =>
                Box(
                    "form",
                    StashSummary(entry),
                    Field("新分支名", Txt("分支名称", name, v => Update(() => name = v), "stashBranchName", submit: true)),
                    T("从储藏时的基础提交切出分支并恢复暂存状态，成功后删除这条储藏。", "small wrap muted")
                ),
            "创建并切换",
            () => RestoreStash(() => repo!.BranchFromStash(s, entry, name, lifetime.Token)),
            () => !string.IsNullOrWhiteSpace(name)
        );
    }

    void ExportStored(StashEntry entry) => Run("导出储藏", async () =>
        {
            var file = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = "导出储藏补丁",
                    SuggestedFileName = "stash-" + entry.Id[..8] + ".patch",
                    DefaultExtension = "patch",
                }
            );
            if (file?.Path is { Length: > 0 } path)
                await repo!.ExportStash(entry, path, lifetime.Token);
        });

    void StashMenu(MenuItems menu, StashEntry entry)
    {
        if (selectedStash != entry)
            SelectStash(entry);
        menu.Add("applyStored", L.Check, "应用并保留储藏", () => ApplyStored(entry, false));
        menu.Add("popStored", L.ArrowUp, "弹出储藏", () => ApplyStored(entry, true));
        menu.Add("branchStored", NewBranchIcon, "从储藏创建分支", () => BranchStored(entry));
        menu.Divider();
        menu.Add("exportStored", L.Download, "导出补丁", () => ExportStored(entry));
        menu.Add("copyStored", L.Copy, "复制储藏哈希", () => Run("复制哈希", () => CopyToClipboard(entry.Id)));
        menu.Divider();
        menu.Add("drop", L.Trash2, "删除储藏", () => RemoveStored(entry));
    }

    Node Stashes()
    {
        var s = data!;
        var entries = s.Stashes.Where(MatchStash).ToArray();
        var entry = selectedStash;
        Node Row(StashEntry item)
        {
            var selected = item == entry;
            var row = Hit(
                "line stashRow" + (selected ? " activeStash" : ""),
                () =>
                {
                    if (!MenuVisible && item != entry)
                        SelectStash(item);
                },
                Icon(StashIcon, 15, selected ? "accent" : "muted"),
                T(item.Reference, "mono stashRef"),
                T(item.Message, "small grow wrap" + (selected ? " strong" : " medium")),
                Box("line stashSource", Logo("branch", 14), T(item.Branch == "" ? "—" : item.Branch, "grow small wrap")),
                T(item.When.ToString("yyyy-MM-dd HH:mm"), "tiny muted")
            );
            row.Key = item.Reference + item.Id;
            row.AriaLabel = item.Subject;
            AttachActions(row, m => StashMenu(m, item));
            return row;
        }
        var list = TrackPanel("stash", ListBox("column scroll grow stashList", entries.Take(stashLimit).Select(Row)));
        list.Key = stashFilter;
        if (entries.Length > stashLimit)
            GrowAtEnd(list, () => stashLimit += 100);
        var top = Box("column storageTop", list);
        top.Style = $"height:{Math.Clamp(entries.Length * 39 + 14, 72, 540)}px";
        return Box(
            "column grow stashPage",
            Box(
                "line stashHead",
                T("储藏", "headline"),
                CountBadge(s.Stashes.Length),
                Gap(),
                s.Stashes.Length == 0
                    ? null
                    : Search(
                        "搜索说明、分支或哈希",
                        stashFilter,
                        value =>
                            Update(() =>
                            {
                                stashFilter = value;
                                stashLimit = 100;
                                OpenStashPage();
                            }),
                        "stashSearch"
                    ),
                s.Changes.Length == 0 ? null : Btn("新建储藏", () => StashDialog(), L.Plus, "outline newStash")
            ),
            entries.Length == 0
                ? Box(
                    "empty",
                    Icon(StashIcon, 28),
                    T(s.Stashes.Length == 0 ? "暂无储藏" : "没有匹配的储藏", "medium"),
                    s.Stashes.Length == 0 ? Btn("查看工作区", OpenWorkView, L.FileCode) : null
                )
                : top,
            entry == null || stashBrowser == null
                ? null
                : Box(
                    "column grow stashDetail",
                    Box(
                        "line storageActions",
                        T(entry.Reference, "mono strong"),
                        Box(
                            "line opMethods",
                            Strategy("showSnapshot", "全部变更", !stashIndex, () => SelectStash(entry, false)),
                            Strategy("showIndex", "暂存快照", stashIndex, () => SelectStash(entry, true))
                        ),
                        Gap(),
                        LabeledTool(NewBranchIcon, "新建分支", () => BranchStored(entry), "branchStored", "从储藏创建分支"),
                        LabeledTool(L.Download, "导出补丁", () => ExportStored(entry), "exportStored"),
                        Tool(L.Trash2, "删除储藏", () => RemoveStored(entry), "dropStored"),
                        Box("vline"),
                        Btn("弹出", () => ApplyStored(entry, true), L.ArrowUp, "outline popStored"),
                        Btn("应用", () => ApplyStored(entry, false), L.Check, "primary applyStored")
                    ),
                    BrowseFiles(stashBrowser, entry.Id + stashIndex, stashIndex ? "储藏时没有已暂存的修改" : "与基础提交的文件内容相同", false)
                )
        );
    }
}
