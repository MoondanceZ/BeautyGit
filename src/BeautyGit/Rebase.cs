namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument RebaseIcon = BranchIcon("M6 8v8m0 3h5c5 0 7-3 7-8V5m-4 4 4-4 4 4M9 5a3 3 0 1 1-6 0 3 3 0 1 1 6 0M9 19a3 3 0 1 1-6 0 3 3 0 1 1 6 0");

    void ChooseRebaseTarget() => PickBranch("选择变基目标", b => PreviewRebase(b.Name, false, b.Remote != null));

    void PreviewRebase(string target, bool interactive, bool remote = false) => Run("读取变基提交", async () =>
        {
            var plan = await repo!.PrepareRebase(target, lifetime.Token, remote);
            await RebasePreview(plan, interactive);
        });

    void RebaseRevision(HistoryTarget target, bool interactive, ReplayAction? action = null) => Run("读取变基提交", async () =>
        {
            var plan = await repo!.PrepareRebase(target, action, lifetime.Token);
            await RebasePreview(plan, interactive, action, target.Id);
        });

    async Task RebasePreview(RebasePlan plan, bool interactive, ReplayAction? action = null, string? id = null)
    {
        if (data!.Branch != plan.Branch || plan.Head != data.Head)
            throw new InvalidOperationException("当前分支已变化，请刷新后重新选择。");
        var commits = interactive ? (await repo!.ReplayList(plan, lifetime.Token)).ToList() : null;
        if (action is { } preset)
        {
            var index = commits!.FindIndex(c => c.Id == id);
            if (index < 0)
                throw new InvalidOperationException("所选提交不在重放列表中，请刷新后重试。");
            commits[index] = commits[index] with { Action = preset };
        }
        var originalPlan = commits?.ToArray();
        var autoStash = prefs.Sync.AutoStash;
        Node Ref(string label, string name, string id, int count, bool remote = false) =>
            Box(
                "line planRef",
                T(label, "tiny muted"),
                Icon(remote ? L.Cloud : Graphic("branch"), 14),
                T(name, "small strong wrap grow"),
                T(id[..8], "tiny mono"),
                T($"独有 {count} 个提交", "tiny muted")
            );
        Node Plan()
        {
            var form = Box(
                "form",
                Box("column planRefs", Ref("当前分支", plan.Branch, plan.Head, plan.LocalCount), Ref("变基目标", plan.Target, plan.Onto, plan.TargetCount, plan.Remote))
            );
            if (commits != null)
            {
                if (commits.Count == 0)
                    form.Children.Add(T("没有可重放的独立提交。", "muted small"));
                else
                {
                    form.Children.Add(T("从上到下重放。压缩会保留两条说明，折叠只保留上一条说明。编辑会暂停变基，供你修改文件。", "small wrap muted"));
                    form.Children.Add(ListBox("column scroll replayList", commits.Select((c, i) => ReplayRow(commits, c, i))));
                }
            }
            var hint =
                plan.Root ? "从根提交开始重放，会改写当前分支历史。"
                : commits == null && plan.TargetCount == 0 ? "当前分支已包含目标分支的全部提交。"
                : plan.LocalCount == 0 ? "当前分支将快进到目标提交。"
                : plan.RevisionTarget ? "按上方顺序重放当前分支的提交。变基会改写提交历史。"
                : "将当前分支的独立提交重放到目标分支上。变基会改写提交历史，目标分支保持不变。";
            if (commits != null && commits.Count < plan.LocalCount)
                hint += " 重放列表已省略合并提交或等效修改，将按线性历史重放。";
            form.Children.Add(T(hint, "wrap small"));
            if (data.Changes.Length > 0)
                form.Children.Add(Option("rebaseStash", "自动储藏并恢复已跟踪文件的修改", autoStash, () => Update(() => autoStash = !autoStash)));
            return form;
        }
        var title = interactive ? "交互式变基" : "变基 (rebase)";
        if (interactive ? commits!.Count == 0 : plan.TargetCount == 0)
            Show(title, Plan);
        else
            Show(
                title,
                Plan,
                "开始变基",
                () => ChangeRebase(() => repo!.StartRebase(plan, lifetime.Token, commits, autoStash)),
                hasEdits: () => commits != null && !commits.SequenceEqual(originalPlan!)
            );
    }

    Node ReplayRow(List<ReplayCommit> items, ReplayCommit item, int index)
    {
        void Move(int to) =>
            Update(() =>
            {
                (items[index], items[to]) = (items[to], items[index]);
            });
        var canCombine = items.Take(index).Any(c => c.Action != ReplayAction.Drop);
        Node Mode(string label, ReplayAction mode)
        {
            var enabled = canCombine || mode is not (ReplayAction.Fixup or ReplayAction.Squash);
            var style =
                "replayMode replay"
                + mode
                + (
                    item.Action == mode
                        ? mode == ReplayAction.Drop
                            ? " dropMode"
                            : " chosen"
                        : ""
                );
            return enabled ? Hit(style, () => Update(() => items[index] = items[index] with { Action = mode }), T(label, "tiny")) : Box(style + " disabledMode", T(label, "tiny"));
        }
        var row = Box(
            "column replayEntry",
            Box(
                "line replayRow",
                index > 0 ? Tool(L.ArrowUp, "上移", () => Move(index - 1)) : Box("tool"),
                index < items.Count - 1 ? Tool(L.ArrowDown, "下移", () => Move(index + 1)) : Box("tool"),
                Hint(item.Id, T(item.Id[..7], "tiny mono")),
                T(item.Subject, "small grow wrap" + (item.Action == ReplayAction.Drop ? " muted" : "")),
                Mode("保留", ReplayAction.Pick),
                Mode("改说明", ReplayAction.Reword),
                Mode("编辑", ReplayAction.Edit),
                Mode("压缩", ReplayAction.Squash),
                Mode("折叠", ReplayAction.Fixup),
                Mode("丢弃", ReplayAction.Drop)
            ),
            item.Action == ReplayAction.Reword
                ? Box("rewordBox", Txt("提交标题和正文", item.Message, v => items[index] = items[index] with { Message = v }, "reword-" + item.Id, true))
                : null
        );
        row.Key = item.Id;
        return row;
    }

    async Task ChangeRebase(Func<Task> change, bool abort = false)
    {
        try
        {
            await change();
        }
        finally
        {
            await Refresh();
        }
        Dismiss();
        focusDiff = false;
        if (data!.Rebase != null || data.Changes.Any(c => c.Conflict))
        {
            if (!InWork)
            {
                page = "work";
                await PreviewChange();
            }
            closedGroups.Remove("变基冲突");
            return;
        }
        if (data.Branches.Contains(data.Branch))
        {
            RevealBranch(data.Branch);
            await LocateBranch(data.Branch, lifetime.Token);
        }
        Notify(abort ? ToastKind.Info : ToastKind.Success, abort ? "已中止变基" : "变基完成");
    }

    void EditStoppedCommit(RebaseState state) => Run("读取提交说明", async () =>
        {
            var message = await repo!.HeadMessage();
            var original = message;
            var head = data!.Head!;
            Show(
                "修改暂停的提交",
                () => Box("form", T("暂存区的修改将一并写入此提交。", "small muted wrap"), Txt("标题和正文", message, v => message = v, "amendStopped", true)),
                "修补提交",
                () => WithRefresh(() => repo.AmendRebase(state, head, message, lifetime.Token)),
                hasEdits: () => message != original
            );
        });

    Node RebaseBar(RebaseState state)
    {
        var conflicts = data!.Changes.Count(c => c.Conflict);
        Task Resume(RebaseAction action) => ChangeRebase(() => repo!.ResumeRebase(state, action, lifetime.Token), action == RebaseAction.Abort);
        void Confirm(RebaseAction action)
        {
            var abort = action == RebaseAction.Abort;
            Show(
                abort ? "中止变基" : "跳过当前提交",
                () =>
                    Box(
                        "form",
                        T(data.Branch, "strong wrap"),
                        T(abort ? "恢复到变基开始前的提交。本次变基期间所做的冲突修改会被丢弃。" : "将丢弃当前提交及其冲突处理结果，继续重放后续提交。", "wrap")
                    ),
                abort ? "中止变基" : "跳过提交",
                () => Resume(action)
            );
        }
        return Box(
            "bar rebaseBar",
            Box("line branchBtn", Logo("branch", 16), CurrentBranchName(data.Branch)),
            Icon(RebaseIcon, 17, "accent"),
            T("正在变基", "strong"),
            state.Total > 0 ? T($"{state.Step} / {state.Total}", "count changeCount") : null,
            state.Stopped.Length >= 8 ? T(state.Stopped[..8], "tiny mono") : null,
            Box("vline"),
            T(
                conflicts > 0 ? $"剩余 {conflicts} 个冲突"
                    : state.Editing ? "暂停编辑"
                    : "确认暂存结果后继续",
                "small muted grow"
            ),
            state.Editing ? Btn("修补提交", () => EditStoppedCommit(state), L.Pencil, "outline amendStopped") : null,
            InWork ? null : Btn("查看工作区", OpenWorkView, L.FileCode, "flat"),
            Btn("中止", () => Confirm(RebaseAction.Abort), null, "flat abortRebase"),
            Btn("跳过此提交", () => Confirm(RebaseAction.Skip), null, "outline skipCommit"),
            conflicts > 0 ? Box("btn inactive", T("继续变基")) : Btn("继续变基", () => Run("正在继续变基", () => Resume(RebaseAction.Continue)), L.Play, "primary continueRebase"),
            InPreferences ? null : RailToggle()
        );
    }
}
