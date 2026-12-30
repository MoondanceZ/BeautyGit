namespace BeautyGit;

public sealed partial class MainPage
{
    static Node CommitCard(HistoryTarget target)
    {
        var r = target.Commit;
        return Box(
            "column commitCard",
            Box(
                "line",
                Icon(PickCommitIcon, 16, "accent"),
                T(r.Short, "small mono accent"),
                T(r.Author, "small muted grow wrap"),
                T(r.When.ToString("yyyy-MM-dd HH:mm"), "tiny muted")
            ),
            T(r.Subject, "strong wrap small")
        );
    }

    async Task UpdateHistory(Func<Task> task, string? reveal = null, bool review = false)
    {
        try
        {
            await task();
        }
        finally
        {
            await Refresh();
        }
        var snapshot = data!;
        if (snapshot.Pending != null || snapshot.Changes.Any(c => c.Conflict) || review && snapshot.Changes.Any(c => c.Staged))
        {
            focusDiff = false;
            page = "work";
            closedGroups.Remove("已暂存");
            closedGroups.Remove(ConflictGroup(snapshot));
            await PreviewChange();
            return;
        }
        if (reveal != null)
            RevealBranch(reveal);
        if (page != "history" || snapshot.Head == null)
            return;
        var index = Array.FindIndex(snapshot.History, r => r.Id == snapshot.Head);
        if (index >= 0)
        {
            if (selected != index)
                await Inspect(index);
            centerCommit = snapshot.Head;
        }
        else if (snapshot.LocalRefs.ContainsKey(snapshot.Branch))
            await LocateBranch(snapshot.Branch, lifetime.Token);
    }

    void NewAt(HistoryTarget target, bool tag)
    {
        if (tag)
        {
            CreateTagDialog(target.Id, target.Caption, PickCommitIcon, target);
            return;
        }
        var name = "";
        var checkout = false;
        var canCheckout = target.Head != null && data is { Merging: false, Pending: null, Rebase: null } && !data.Changes.Any(c => c.Conflict);
        Node Form() =>
            Box(
                "form opForm",
                CommitCard(target),
                Field("分支名", Txt("例如 feature/search", name, v => Update(() => name = v), "createName", submit: true)),
                canCheckout ? SwitchAfterOption(checkout, value => checkout = value) : null
            );
        Show(
            "新建分支",
            Form,
            "创建",
            async () =>
            {
                var local = name.Trim();
                Task Create() => repo!.CreateAt(target, local, false, checkout, null, lifetime.Token);
                if (checkout)
                    await ApplyCheckout(Create, prefs.Sync.AutoStashBranches);
                else
                    await WithRefresh(Create);
                RevealBranch(local);
                if (checkout)
                    await LocateBranch(local, lifetime.Token);
                else
                {
                    var index = Array.FindIndex(data!.History, r => r.Id == target.Id);
                    if (index >= 0)
                    {
                        await Inspect(index);
                        centerCommit = target.Id;
                    }
                }
            },
            () => !string.IsNullOrWhiteSpace(name)
        );
    }

    void ResetDialog(HistoryTarget target)
    {
        var mode = ResetMode.Mixed;
        var typed = "";
        var hash = target.Commit.Short;
        bool Matches() => string.Equals(typed.Trim(), hash, StringComparison.OrdinalIgnoreCase);
        Node Choice(ResetMode value, string label) =>
            Strategy("reset" + value, label, value == mode, () =>
                Update(() =>
                {
                    mode = value;
                    typed = "";
                    accept = mode == ResetMode.Hard ? "硬重置" : "重置";
                })
            );
        Show(
            "重置分支",
            () =>
                Box(
                    "form opForm",
                    Box("column planRefs", FlowRef("当前分支", target.Branch, target.Head)),
                    Field("重置到", CommitCard(target)),
                    Field(
                        "重置方式",
                        Box("line opMethods", Choice(ResetMode.Soft, "Soft · 软重置"), Choice(ResetMode.Mixed, "Mixed · 混合"), Choice(ResetMode.Hard, "Hard · 硬重置"))
                    ),
                    mode == ResetMode.Hard
                        ? Box(
                            "column conflictForecast",
                            T("未提交的已跟踪修改将丢失，阻碍检出的未跟踪文件也可能被删除。", "small wrap error"),
                            data!.Changes.Length > 0 ? T($"工作区有 {data.Changes.Length} 个文件变更。", "small wrap") : null
                        )
                        : T(
                            mode == ResetMode.Soft ? "只移动分支指针，保留暂存区和工作区中的内容。" : "移动分支指针并重置暂存区。保留工作区文件，差异将显示为未暂存或未跟踪。",
                            "small muted wrap"
                        ),
                    mode == ResetMode.Hard
                        ? Box(
                            "field",
                            Box(
                                "line resetCheck",
                                T("输入短哈希确认", "small medium"),
                                T(hash, "small mono selectable"),
                                Gap(),
                                Matches() ? Box("line resetMatched", Icon(L.Check, 15, "accent"), T("已匹配", "tiny accent"))
                                    : typed.Trim().Length >= hash.Length ? T("哈希不匹配", "tiny error")
                                    : null
                            ),
                            new Input
                            {
                                Key = "confirmReset",
                                Class = "edit mono",
                                AriaLabel = "输入短哈希确认",
                                Value = typed,
                                OnInput = e => Update(() => typed = e.Value),
                            }
                        )
                        : null
                ),
            "重置",
            () => UpdateHistory(() => repo!.ResetAt(target, mode, lifetime.Token), target.Branch),
            () => mode != ResetMode.Hard || Matches()
        );
    }

    void DetachDialog(HistoryTarget target) =>
        Show(
            "检出此提交",
            () =>
                Box(
                    "form opForm",
                    CommitCard(target),
                    T("将进入分离 HEAD 状态，现有分支保持原位。要保留后续提交，可以从提交历史新建分支。", "small wrap"),
                    data!.Changes.Length > 0
                        ? T(prefs.Sync.AutoStashBranches ? CheckoutStashHint : "工作区有未提交修改。遇到覆盖风险时 Git 会停止检出。", "small muted wrap")
                        : null
                ),
            "检出",
            () => prefs.Sync.AutoStashBranches ? ApplyCheckout(() => repo!.DetachAt(target, lifetime.Token), true) : UpdateHistory(() => repo!.DetachAt(target, lifetime.Token))
        );

    void ApplyDialog(HistoryTarget target, CommitAction action)
    {
        bool pick = action == CommitAction.CherryPick,
            auto = true,
            append = true;
        var label = pick ? "挑选" : "回滚";
        var parents = target.Commit.Parents;
        var mainline = parents.Length > 1 ? 1 : 0;
        Node Parent(string id, int index)
        {
            var title = data!.History.FirstOrDefault(r => r.Id == id)?.Subject;
            return Hit(
                "line parentOption" + (mainline == index + 1 ? " parentActive" : ""),
                () => Update(() => mainline = index + 1),
                Icon(mainline == index + 1 ? L.CircleCheck : L.Circle, 15, mainline == index + 1 ? "accent" : "muted"),
                T("父提交 " + (index + 1), "tiny muted"),
                T(id[..8], "mono small"),
                T(title ?? id, "small wrap grow")
            );
        }
        Show(
            label + "提交",
            () =>
                Box(
                    "form opForm",
                    CommitCard(target),
                    Box("column planRefs", FlowRef("当前分支", target.Branch, target.Head)),
                    T(pick ? "把这次提交的修改应用到当前检出版本。" : "将这次提交的反向修改应用到当前检出版本，保留原提交。", "small muted wrap"),
                    parents.Length > 1 ? Field("选择主线父提交，以它为基准计算差异", ListBox("column", parents.Select(Parent))) : null,
                    Box(
                        "column opChecks",
                        Option(
                            "autoCommit",
                            "自动创建提交",
                            auto,
                            () =>
                                Update(() =>
                                {
                                    auto = !auto;
                                    accept = auto ? label : "应用到暂存区";
                                }),
                            note: "不勾选时，修改会留在暂存区，可检查后手动提交。"
                        ),
                        pick && auto ? Option("appendSHA", "在提交说明中附加来源哈希", append, () => Update(() => append = !append)) : null
                    )
                ),
            label,
            () => UpdateHistory(() => repo!.ApplyCommit(target, action, auto, append && auto, mainline, lifetime.Token), review: !auto)
        );
    }

    Node PendingBanner(PendingCommit operation)
    {
        var label = operation.Action == CommitAction.CherryPick ? "挑选" : "回滚";
        var conflict = data!.Changes.Any(c => c.Conflict);
        Task Resume(RebaseAction action) => UpdateHistory(() => repo!.ResumeCommit(operation, action, lifetime.Token));
        void Confirm(RebaseAction action)
        {
            var verb = action == RebaseAction.Abort ? "中止" : "跳过";
            Show(verb + label, () => Box("form", T(verb + "对 " + operation.Id[..8] + " 的" + label + "，将丢弃这一步的冲突处理结果。", "small wrap")), verb, () => Resume(action));
        }
        return Box(
            "column pendingBanner",
            Box("line", Icon(PickCommitIcon, 16, "accent"), T("正在" + label, "small strong grow"), T(operation.Id[..8], "tiny mono")),
            T(conflict ? "解决并暂存冲突后继续。" : "确认暂存结果后继续。没有变更时可跳过。", "small muted wrap"),
            Box(
                "line",
                Btn("中止", () => Confirm(RebaseAction.Abort), null, "flat abortPending"),
                Btn("跳过", () => Confirm(RebaseAction.Skip), null, "flat skipPending"),
                Gap(),
                conflict
                    ? Box("btn inactive blockedAction", T("继续" + label))
                    : Btn("继续" + label, () => Run("继续" + label, () => Resume(RebaseAction.Continue)), L.Play, "primary")
            )
        );
    }

    void ExportRevision(Revision revision, bool archive) => Run(archive ? "导出存档" : "导出补丁", async () =>
        {
            var extension = archive ? "zip" : "patch";
            var file = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title =
                        archive ? "导出此提交的 ZIP 存档"
                        : revision.Parents.Length > 1 ? "导出相对第一父提交的差异"
                        : "另存为补丁",
                    SuggestedFileName = repo!.Name + "-" + revision.Short + "." + extension,
                    DefaultExtension = extension,
                }
            );
            if (file?.Path is { Length: > 0 } path)
                await repo.SaveCommit(revision, path, archive, lifetime.Token);
        });

    void TagActions(HistoryTarget target, string name, MenuItem add, Action divider) => PopulateTagMenu(name, target, add, divider, false);
}
