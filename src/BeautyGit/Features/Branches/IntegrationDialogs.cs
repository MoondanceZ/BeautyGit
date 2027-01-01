namespace BeautyGit;

public sealed partial class MainPage
{
    void PreviewMerge(string branch, bool remote = false, HistoryTarget? revision = null, bool isTag = false) =>
        QueryRepository(async token =>
        {
            var s = data!;
            if (s.Head == null)
                throw new InvalidOperationException("请先检出本地分支。");
            var plan =
                revision != null ? await repo!.PrepareMerge(revision, token)
                : isTag ? await repo!.PrepareMergeTag(s.Branch, s.Head, branch, token)
                : await repo!.PrepareMerge(s.Branch, s.Head, branch, remote, token);
            token.ThrowIfCancellationRequested();
            var mode = MergeMode.Default;
            var stash = prefs.Sync.AutoStashBranches;
            var message = isTag ? $"Merge tag '{branch}' into {s.Branch}" : $"Merge branch '{branch}' into {s.Branch}";
            var original = message;
            string[]? conflicts = null;
            var custom = false;
            Node Choice(MergeMode value, string name) => Strategy("merge" + value, name, mode == value, () => Update(() => mode = value));
            Node Content()
            {
                var canEdit = mode == MergeMode.NoFastForward || mode == MergeMode.Default && plan.LocalCount > 0;
                var hint = mode switch
                {
                    MergeMode.FastForward => plan.LocalCount == 0 ? "只移动当前分支指针，不生成合并提交。" : "两个分支已分叉，无法快进。请选择其他方式。",
                    MergeMode.NoFastForward => "即使可以快进，也会创建一个合并提交。",
                    MergeMode.Squash => "将所有变更合成一份放到暂存区，由你在工作区提交。不会记录合并关系。",
                    MergeMode.NoCommit => "保留合并关系并停在提交前。可以在工作区检查、提交或中止合并。",
                    _ => "按仓库配置执行合并。通常在可快进时直接快进，分叉时创建合并提交。",
                };
                var showPaths = conflicts is { Length: > 0 };
                return Box(
                    "form opForm mergeForm",
                    Box("column planRefs", FlowRef("合并来源", branch, plan.Tip, remote, singleLine: showPaths), FlowRef("当前分支", s.Branch, plan.Head, singleLine: showPaths)),
                    Box(
                        "line",
                        T($"传入 {plan.Incoming} 个提交", "strong small"),
                        T($"当前独有 {plan.LocalCount} 个", "small muted"),
                        Gap(),
                        plan.Incoming == 0
                            ? null
                            : Btn(
                                "检测冲突",
                                () =>
                                    QueryRepository(async ct =>
                                    {
                                        var result = await repo.CheckMerge(plan, ct);
                                        ct.ThrowIfCancellationRequested();
                                        if (dialog == Content)
                                            Update(() => conflicts = result);
                                    }),
                                L.Search,
                                "flat accent testMerge"
                            )
                    ),
                    conflicts == null ? null
                        : conflicts.Length == 0 ? T("未发现提交间的文件冲突。", "small accent")
                        : Box(
                            "column listGroup conflictForecast",
                            T($"预计有 {conflicts.Length} 个冲突文件", "small error"),
                            ListBox("column scroll conflictPaths", conflicts.Select(n => T(n, "small wrap")))
                        ),
                    plan.Incoming == 0
                        ? T("当前分支已包含全部来源提交。", "small muted")
                        : Field(
                            "合并方式",
                            Box(
                                "line opMethods",
                                Choice(MergeMode.Default, "默认"),
                                Choice(MergeMode.FastForward, "仅快进"),
                                Choice(MergeMode.NoFastForward, "禁止快进"),
                                Choice(MergeMode.Squash, "压缩合并"),
                                Choice(MergeMode.NoCommit, "暂不提交")
                            )
                        ),
                    plan.Incoming == 0 ? null : T(hint, "small wrap" + (mode == MergeMode.FastForward && plan.LocalCount > 0 ? " error" : " muted")),
                    plan.Incoming != 0 ? Option("mergeStash", "自动储藏并恢复已跟踪文件的修改", stash, () => Update(() => stash = !stash)) : null,
                    plan.Incoming != 0 && canEdit ? Option("mergeEdit", "自定义合并提交说明", custom, () => Update(() => custom = !custom)) : null,
                    custom && canEdit ? Txt("合并提交说明", message, v => message = v, "mergeMessage", true) : null
                );
            }
            var heading = isTag ? "合并标签" : "合并分支";
            if (plan.Incoming == 0)
                Show(heading, Content);
            else
                Show(
                    heading,
                    Content,
                    "合并",
                    () =>
                    {
                        var edit = custom && (mode == MergeMode.NoFastForward || mode == MergeMode.Default && plan.LocalCount > 0);
                        if (edit && string.IsNullOrWhiteSpace(message))
                            throw new InvalidOperationException("合并提交说明不能为空。");
                        return ApplyIntegration(() => repo.Merge(plan, mode, edit ? message : null, lifetime.Token, stash), mode is MergeMode.Squash or MergeMode.NoCommit);
                    },
                    () => mode != MergeMode.FastForward || plan.LocalCount == 0,
                    hasEdits: () => message != original
                );
        });

    Task ApplyIntegration(Func<Task> action, bool review = false) =>
        ChangeRepository(title, action, ct => review && data!.Changes.Any(c => c.Staged) ? ReviewWorkspace(ct) : Task.CompletedTask);

    void ConfirmDeleteLocal(string name) =>
        QueryRepository(async token =>
        {
            var plan = await repo!.PrepareDelete(name, token);
            token.ThrowIfCancellationRequested();
            var upstream = data!.LocalRefs[name].TracksRemote ? data.RemoteByName(data.LocalRefs[name].TrackingName) : null;
            bool force = false,
                removeRemote = false;
            void Change(Action apply) =>
                Update(() =>
                {
                    apply();
                    accept =
                        removeRemote ? "删除本地和远程分支"
                        : force ? "强制删除"
                        : "删除本地分支";
                });
            Show(
                "删除本地分支",
                () =>
                    Box(
                        "form opForm",
                        Box("column planRefs", FlowRef("本地分支", name, plan.Tip)),
                        T(
                            plan.Unique == 0 ? "该分支的提交已全部包含在当前分支中。" : $"当前分支未包含其中的 {plan.Unique} 个提交。请确认是否仍需保留这些提交。",
                            plan.Unique == 0 ? "small muted wrap" : "small error wrap"
                        ),
                        Box(
                            "column opChecks",
                            Option("forceDelete", "强制删除未合并的本地分支", force, () => Change(() => force = !force), true),
                            upstream == null
                                ? null
                                : Option(
                                    "alsoRemote",
                                    "同时删除远程分支 " + upstream.FullName,
                                    removeRemote,
                                    () => Change(() => removeRemote = !removeRemote),
                                    danger: true,
                                    note: "影响他人，远程有更新则不删"
                                )
                        )
                    ),
                "删除本地分支",
                () =>
                {
                    var source = repo;
                    return ChangeRepository("删除分支", async () =>
                    {
                        await source.DeleteLocal(plan, force, lifetime.Token);
                        if (prefs.PinnedBranches.TryGetValue(source.Root, out var pinned) && pinned.Remove(name))
                            Save();
                        if (!removeRemote || upstream == null)
                            return;
                        try
                        {
                            await source.DeleteRemoteBranch(upstream, lifetime.Token);
                        }
                        catch (Exception ex)
                        {
                            throw new InvalidOperationException("本地分支已删除，远程删除未完成。" + ex.Message, ex);
                        }
                    });
                },
                () => plan.Unique == 0 || force
            );
        });
}
