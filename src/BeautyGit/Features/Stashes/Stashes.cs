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

    Task RestoreStash(Func<Task> action) => ChangeRepository(title, action, async ct =>
        {
            stashBrowser?.Cancel();
            stashBrowser = null;
            page = "work";
            focusDiff = false;
            closedGroups.Clear();
            await PreviewChange(token: ct);
        });

    void ApplyStored(StashEntry entry, bool pop)
    {
        var s = data!;
        var restore = false;
        var label = pop ? Strings.Pop : Strings.Apply;
        Show(
            Strings.StashAction(label),
            () =>
                Box(
                    "form",
                    StashSummary(entry),
                    FlowRef(Strings.TargetBranch, s.Branch, s.Head),
                    T(pop ? Strings.RestoreChangesAndRemoveTheStashOn : Strings.RestoreChangesAndKeepThisStash, "small wrap"),
                    Option("restoreIndex", Strings.RestoreIndex, restore, () => Update(() => restore = !restore))
                ),
            label,
            () => RestoreStash(() => repo!.ApplyStash(s, entry, pop, restore, lifetime.Token))
        );
    }

    void RemoveStored(StashEntry entry) =>
        Show(
            Strings.DropStash,
            () => Box("form", StashSummary(entry), T(Strings.TheWorkingTreeStaysIntactYouCannot, "small wrap")),
            Strings.DropStash,
            () => WithRefresh(() => repo!.DropStash(entry, lifetime.Token)),
            destructive: true
        );

    void BranchStored(StashEntry entry)
    {
        var s = data!;
        var name = "";
        Show(
            Strings.CreateBranchFromStash,
            () =>
                Box(
                    "form",
                    StashSummary(entry),
                    Field(Strings.NewBranch, Txt(Strings.LocalHistoryBranchName, name, v => Update(() => name = v), "stashBranchName", submit: true)),
                    T(Strings.BranchFromTheStashBaseAndRestore, "small wrap muted")
                ),
            Strings.CreateAndSwitch,
            () => RestoreStash(() => repo!.BranchFromStash(s, entry, name, lifetime.Token)),
            () => !string.IsNullOrWhiteSpace(name)
        );
    }

    void ExportStored(StashEntry entry) => Run(Strings.ExportStash, async () =>
        {
            var file = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = Strings.ExportStashPatch,
                    SuggestedFileName = "stash-" + entry.Id[..8] + ".patch",
                    DefaultExtension = "patch",
                }
            );
            if (file?.Path is { Length: > 0 } path)
                ExportRepository(path, () => repo!.ExportStash(entry, path, lifetime.Token));
        });

    void StashMenu(MenuItems menu, StashEntry entry)
    {
        if (selectedStash != entry)
            SelectStash(entry);
        menu.Add("applyStored", L.Check, Strings.ApplyAndKeepStash, () => ApplyStored(entry, false));
        menu.Add("popStored", L.ArrowUp, Strings.PopStash, () => ApplyStored(entry, true));
        menu.Add("branchStored", NewBranchIcon, Strings.CreateBranchFromStash, () => BranchStored(entry));
        menu.Divider();
        menu.Add("exportStored", L.Download, Strings.ExportPatch, () => ExportStored(entry));
        menu.Add("copyStored", L.Copy, Strings.CopyStashHash, () => RunReadOnly(Strings.CopyHash, () => CopyToClipboard(entry.Id)));
        menu.Divider();
        menu.Add("drop", L.Trash2, Strings.DropStash, () => RemoveStored(entry));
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
                T(Strings.Stash, "headline"),
                CountBadge(s.Stashes.Length),
                Gap(),
                s.Stashes.Length == 0
                    ? null
                    : Search(
                        Strings.SearchMessageBranchOrHash,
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
                s.Changes.Length == 0 ? null : Btn(Strings.NewStash, () => StashDialog(), L.Plus, "outline newStash")
            ),
            entries.Length == 0
                ? Box(
                    "empty",
                    Icon(StashIcon, 28),
                    T(s.Stashes.Length == 0 ? Strings.NoStashes : Strings.NoMatchingStashes, "medium"),
                    s.Stashes.Length == 0 ? Btn(Strings.ViewWorkingTree, OpenWorkView, L.FileCode) : null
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
                            Strategy("showSnapshot", Strings.StashesAllChanges, !stashIndex, () => SelectStash(entry, false)),
                            Strategy("showIndex", Strings.IndexSnapshot, stashIndex, () => SelectStash(entry, true))
                        ),
                        Gap(),
                        LabeledTool(NewBranchIcon, Strings.BranchActionsNewBranch, () => BranchStored(entry), "branchStored", Strings.CreateBranchFromStash),
                        LabeledTool(L.Download, Strings.ExportPatch, () => ExportStored(entry), "exportStored"),
                        Tool(L.Trash2, Strings.DropStash, () => RemoveStored(entry), "dropStored"),
                        Box("vline"),
                        Btn(Strings.Pop, () => ApplyStored(entry, true), L.ArrowUp, "outline popStored"),
                        Btn(Strings.Apply, () => ApplyStored(entry, false), L.Check, "primary applyStored")
                    ),
                    BrowseFiles(stashBrowser, entry.Id + stashIndex, stashIndex ? Strings.NoStagedChangesWhenStashed : Strings.SameContentAsBaseCommit, false)
                )
        );
    }
}
