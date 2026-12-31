namespace BeautyGit;

public sealed partial class MainPage
{
    HashSet<string> workSelection = [];
    string? workAnchor;
    bool selectionIndex;

    void ClearFileSelection()
    {
        workSelection.Clear();
        workAnchor = null;
        selectionConflict = false;
    }

    static readonly SvgDocument StashIcon = L.Layers;
    static readonly SvgDocument StashTray = BranchIcon("M12 3v9m-4-4 4 4 4-4M2 14l3-2 4 4.5h6l4-4.5 3 2v5a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2z");

    static Node GroupAction(SvgDocument icon, string label, string key, Action action)
    {
        var button = Hit("tool groupButton " + key, action, Icon(icon, 15));
        button.AriaLabel = label;
        return Hint(label, button);
    }

    Node StashGroup(Change[] group, bool index)
    {
        var selectedFiles = selectionIndex == index && workSelection.Count > 1 ? group.Where(c => workSelection.Contains(c.Path)).ToArray() : [];
        var label =
            selectedFiles.Length > 1 ? $"储藏所选 {selectedFiles.Length} 个文件"
            : index ? "仅储藏已暂存的更改"
            : "储藏未暂存组的文件";
        return GroupAction(StashTray, label, "groupStash", () =>
        {
            if (selectedFiles.Length > 1)
                StashDialog(selectedFiles);
            else if (index)
                StashDialog(staged: true);
            else
                StashDialog(group);
        });
    }

    void StashDialog(Change[]? files = null, bool staged = false)
    {
        var s = data!;
        if (s.Head == null || s.Changes.Length == 0 || s.Rebase != null || s.Merging || s.Pending != null || s.Changes.Any(c => c.Conflict))
        {
            var reason =
                s.Head == null ? "请先创建首次提交。"
                : s.Changes.Length == 0 ? "工作区干净，没有可储藏的修改。"
                : "请先完成当前 Git 操作或解决冲突。";
            if (s.Changes.Length == 0 && s.Stashes.Length > 0)
            {
                Update(() =>
                {
                    page = "stash";
                    OpenStashPage();
                });
                return;
            }
            Show("储藏更改", () => T(reason, "wrap"));
            return;
        }
        if (files == null && !staged && InWork && workSelection.Count > 1)
            files = s.Changes.Where(c => workSelection.Contains(c.Path)).ToArray();
        var custom = files != null;
        var mode = staged ? StashMode.Staged : StashMode.All;
        var message = "";
        var untracked = true;
        var chosen = (files ?? s.Changes).Select(c => c.Path).ToHashSet();
        var limit = 100;
        bool HasUntracked() => s.Changes.Any(c => c.Index == '?');
        bool Included(Change c) =>
            custom ? chosen.Contains(c.Path)
            : mode == StashMode.Staged ? c.Staged
            : untracked || c.Index != '?';
        Change[] Scope() => s.Changes.Where(Included).ToArray();
        void Set(StashMode value) =>
            Update(() =>
            {
                custom = false;
                mode = value;
            });
        Node FileList()
        {
            var list = ListBox(
                "scroll stashChoices",
                s.Changes.Take(limit)
                    .Select(c =>
                        Hit(
                            "line stashChoice",
                            () =>
                                Update(() =>
                                {
                                    if (!chosen.Add(c.Path))
                                        chosen.Remove(c.Path);
                                }),
                            Icon(chosen.Contains(c.Path) ? OptionChecked : L.Square, 15, chosen.Contains(c.Path) ? "accent" : "muted"),
                            FileIcon(c.Path),
                            T(c.Path, "small grow wrap"),
                            T(
                                c.Index == '?' ? "未跟踪"
                                    : c.Staged && c.Unstaged ? "部分暂存"
                                    : c.Staged ? "已暂存"
                                    : "未暂存",
                                "tiny muted"
                            )
                        )
                    )
            );
            if (s.Changes.Length > limit)
                GrowAtEnd(list, () => limit += 100);
            return list;
        }
        Node Content()
        {
            var methods = Box(
                "line opMethods",
                Strategy("storeAll", "全部更改", !custom && mode == StashMode.All, () => Set(StashMode.All)),
                s.Changes.Any(c => c.Staged) ? Strategy("storeStaged", "仅已暂存", !custom && mode == StashMode.Staged, () => Set(StashMode.Staged)) : null,
                s.Changes.Any(c => c.Staged) ? Strategy("storeKeep", "保留暂存", !custom && mode == StashMode.KeepIndex, () => Set(StashMode.KeepIndex)) : null,
                Strategy("storeCustom", "选择文件", custom, () => Update(() => custom = true))
            );
            var note =
                custom ? "储藏所选文件的全部改动，包括已暂存和未暂存的部分。"
                : mode == StashMode.Staged ? "只移走已暂存的修改，其他修改留在工作区。"
                : mode == StashMode.KeepIndex ? "储藏中包含已暂存的内容，同时在本地保留暂存状态。"
                : "保存后，从工作区和暂存区移走这些修改。";
            return Box(
                "form opForm",
                Box("line", Logo("branch", 16), T(s.Branch, "grow strong wrap"), T($"{Scope().Length} 个文件", "count")),
                Txt("储藏说明（可选）", message, v => message = v, "stashMessage", submit: true),
                methods,
                custom
                        ? Box(
                            "column listGroup",
                            Box(
                                "line",
                                T("文件", "small strong grow"),
                                Btn(
                                    chosen.Count == s.Changes.Length ? "取消全选" : "全选",
                                    () => Update(() => chosen = chosen.Count == s.Changes.Length ? [] : s.Changes.Select(c => c.Path).ToHashSet()),
                                    null,
                                    "flat stashCheckAll"
                                )
                            ),
                            FileList()
                        )
                    : mode != StashMode.Staged && HasUntracked() ? Option("storeUntracked", "包含未跟踪的文件", untracked, () => Update(() => untracked = !untracked))
                    : null,
                T(note, "small muted wrap")
            );
        }
        Show(
            "储藏更改",
            Content,
            "储藏",
            async () =>
            {
                try
                {
                    await repo!.PushStash(s, message, custom ? StashMode.All : mode, custom || untracked, custom ? Scope() : null, lifetime.Token);
                    selectedStash = null;
                    stashFilter = "";
                    stashIndex = false;
                }
                finally
                {
                    await Refresh();
                }
                Notify(ToastKind.Success, "已储藏更改");
            },
            () => s.Changes.Any(Included),
            hasEdits: () => !string.IsNullOrWhiteSpace(message)
        );
    }
}
