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
                T(r.Id[..10], "small mono accent"),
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
        int index = Array.FindIndex(snapshot.History, r => r.Id == snapshot.Head);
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
        string name = "",
            note = "";
        bool checkout = false,
            annotated = false;
        bool canCheckout = target.Head != null && data is { Merging: false, Pending: null, Rebase: null } && !data.Changes.Any(c => c.Conflict);
        Node Form() =>
            Box(
                "form opForm",
                CommitCard(target),
                Field(tag ? "标签名" : "分支名", Txt(tag ? "例如 v1.0.0" : "例如 feature/search", name, v => Update(() => name = v), "createName")),
                tag ? Option("annotate", "创建附注标签", annotated, () => Update(() => annotated = !annotated))
                    : canCheckout
                        ? Option("switchAfter", "创建后切换到新分支", checkout, () =>
                            Update(() =>
                            {
                                checkout = !checkout;
                                accept = checkout ? "创建并切换" : "创建";
                            })
                        )
                    : null,
                annotated ? Field("标签说明", Txt("", note, v => Update(() => note = v), "annotation", true)) : null,
                checkout && data!.Changes.Length > 0
                    ? T(prefs.Sync.AutoStashBranches ? CheckoutStashHint : "Git 会保留能带到目标分支的修改，遇到覆盖风险时会停止切换。", "muted small wrap")
                    : null
            );
        Show(
            tag ? "新建标签" : "新建分支",
            Form,
            "创建",
            async () =>
            {
                string local = name.Trim();
                Task Create() => repo!.CreateAt(target, local, tag, checkout, annotated ? note : null, lifetime.Token);
                if (checkout)
                    await ApplyCheckout(Create, prefs.Sync.AutoStashBranches);
                else
                    await WithRefresh(Create);
                if (tag)
                    showTags = true;
                else
                    RevealBranch(local);
                if (checkout)
                    await LocateBranch(local, lifetime.Token);
                else
                {
                    int index = Array.FindIndex(data!.History, r => r.Id == target.Id);
                    if (index >= 0)
                    {
                        await Inspect(index);
                        centerCommit = target.Id;
                    }
                }
            },
            () => !string.IsNullOrWhiteSpace(name) && (!annotated || !string.IsNullOrWhiteSpace(note))
        );
    }

    void ResetDialog(HistoryTarget target)
    {
        var mode = ResetMode.Mixed;
        string typed = "";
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
                            T("将覆盖暂存区和工作区，未提交的已跟踪修改会丢失。阻碍检出的未跟踪文件也可能被删除。", "small wrap error"),
                            T($"当前工作区有 {data!.Changes.Length} 个文件变更。", "small wrap")
                        )
                        : T(
                            mode == ResetMode.Soft ? "只移动分支指针，保留暂存区和工作区中的内容。" : "移动分支指针并重置暂存区。保留工作区文件，差异将显示为未暂存或未跟踪。",
                            "small muted wrap"
                        ),
                    mode == ResetMode.Hard ? Field("输入目标提交的短哈希 " + target.Commit.Short + " 确认", Txt("", typed, v => Update(() => typed = v), "confirmReset")) : null
                ),
            "重置",
            () => UpdateHistory(() => repo!.ResetAt(target, mode, lifetime.Token), target.Branch),
            () => mode != ResetMode.Hard || string.Equals(typed.Trim(), target.Commit.Short, StringComparison.OrdinalIgnoreCase)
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
        string label = pick ? "挑选" : "回滚";
        var parents = target.Commit.Parents;
        int mainline = parents.Length > 1 ? 1 : 0;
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
                        Option("autoCommit", "自动创建提交", auto, () =>
                            Update(() =>
                            {
                                auto = !auto;
                                accept = auto ? label : "应用到暂存区";
                            })
                        ),
                        pick && auto ? Option("appendSHA", "在提交说明中附加来源哈希", append, () => Update(() => append = !append)) : null
                    ),
                    !auto ? T("修改将保留在暂存区，可以在工作区检查并手动提交。", "small muted wrap") : null
                ),
            label,
            () => UpdateHistory(() => repo!.ApplyCommit(target, action, auto, append && auto, mainline, lifetime.Token), review: !auto)
        );
    }

    Node PendingBanner(PendingCommit operation)
    {
        string label = operation.Action == CommitAction.CherryPick ? "挑选" : "回滚";
        bool conflict = data!.Changes.Any(c => c.Conflict);
        Task Resume(RebaseAction action) => UpdateHistory(() => repo!.ResumeCommit(operation, action, lifetime.Token));
        void Confirm(RebaseAction action)
        {
            string verb = action == RebaseAction.Abort ? "中止" : "跳过";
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
            string extension = archive ? "zip" : "patch";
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

    void TagActions(HistoryTarget target, string name, MenuItem add, Action divider)
    {
        var s = data!;
        void Push(string remote) => BranchOperation("推送标签", $"将标签 {name} 推送到 {remote}。", () => repo!.UpdateTagAt(name, target.Id, remote, lifetime.Token));
        if (s.Remotes.Length > 0)
            add("pushTag", L.Upload, "推送标签 " + name, () =>
            {
                if (s.Remotes.Length == 1)
                    Push(s.Remotes[0]);
                else
                    Show("选择远程仓库", () => ListBox("picker", s.Remotes.Select(n => Btn(n, () => Push(n), L.Cloud, "flat"))));
            });
        add("deleteTag", L.Trash2, "删除本地标签 " + name, () =>
            BranchOperation("删除标签", "将删除本地标签 " + name + "，远程标签会保留。", () => repo!.UpdateTagAt(name, target.Id, null, lifetime.Token))
        );
        divider();
        if (s.Head != null && s.Head != target.Id)
            add("compareTag", SwitchIcon, "与当前 HEAD 比较", () => CompareRevision(target));
        add("copyTag", L.Copy, "复制标签名", () => CopyBranch(name));
    }
}
