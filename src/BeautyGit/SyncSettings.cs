namespace BeautyGit;

public sealed partial class MainPage
{
    Node SyncSettings(
        SyncPreferences sync,
        Action<SyncPreferences> edit,
        string? root,
        PullMode? localPull,
        Action<PullMode?> setLocalPull,
        string interval,
        Action<string> changeInterval
    )
    {
        var effective = localPull ?? sync.DefaultPull;
        Node ForRepository(PullMode? value, string label) => Strategy("repoPull" + (value?.ToString() ?? "Inherit"), label, localPull == value, () => setLocalPull(value));
        Node WhenRejected(PushRejectionMode value, string label) => Strategy("onReject" + value, label, sync.RejectedPush == value, () => edit(sync with { RejectedPush = value }));
        string rejection =
            sync.RejectedPush == PushRejectionMode.FollowPull ? "按各仓库的默认方式自动变基或合并，再重试一次推送。选择「仅快进」时停止推送。" : RejectionHint(sync.RejectedPush);

        return Box(
            "column scroll grow syncSettings",
            Box(
                "column syncGroup",
                Box(
                    "line",
                    Icon(L.Download, 16, "accent"),
                    T("默认拉取方式", "strong"),
                    Gap(),
                    T((root == null ? "全局默认" : "当前仓库") + " · " + PullLabel(effective), "small accent")
                ),
                Box("line syncPull", T("全局默认", "small medium syncScope"), UpdateMethods(sync.DefaultPull, v => edit(sync with { DefaultPull = v }))),
                root == null
                    ? null
                    : Box(
                        "line syncPull",
                        Box("line syncScope", Hint(root, T("本仓库", "small medium")), T(projects.DisplayName(root), "small muted grow")),
                        Box(
                            "line opMethods",
                            ForRepository(null, "跟随全局"),
                            ForRepository(PullMode.Rebase, "变基"),
                            ForRepository(PullMode.Merge, "合并"),
                            ForRepository(PullMode.FastForward, "仅快进")
                        )
                    ),
                T(UpdateHint(effective), "small muted wrap"),
                Option("syncStash", "拉取、变基或推送被拒后更新时，自动储藏并恢复已跟踪的修改", sync.AutoStash, () => edit(sync with { AutoStash = !sync.AutoStash })),
                Option("syncBranchStash", "切换或合并分支时，自动储藏并恢复已跟踪的修改", sync.AutoStashBranches, () =>
                    edit(sync with { AutoStashBranches = !sync.AutoStashBranches })
                )
            ),
            Box(
                "column syncGroup",
                Box("line", Icon(L.Upload, 16, "accent"), T("推送时远程有新提交", "strong"), Gap(), T("所有仓库", "tiny muted")),
                Box(
                    "line opMethods",
                    WhenRejected(PushRejectionMode.Ask, "每次询问"),
                    WhenRejected(PushRejectionMode.FollowPull, "跟随拉取"),
                    WhenRejected(PushRejectionMode.Rebase, "自动变基"),
                    WhenRejected(PushRejectionMode.Merge, "自动合并"),
                    WhenRejected(PushRejectionMode.Stop, "停止推送")
                ),
                T(rejection, "small wrap"),
                T("仅适用于当前分支推送到其上游。遇到冲突会暂停，处理后请手动推送。", "small muted wrap"),
                Option("syncSubmodules", "推送前检查子模块的提交是否已推送", sync.CheckSubmodules, () => edit(sync with { CheckSubmodules = !sync.CheckSubmodules }))
            ),
            Box(
                "column syncGroup fetchGroup",
                Box("line", Icon(L.Cloud, 16, "accent"), T("获取远程更新", "strong")),
                Option("syncPrune", "获取或拉取时清理远程已删除分支的本地跟踪记录", sync.Prune, () => edit(sync with { Prune = !sync.Prune })),
                Box(
                    "line syncTimer",
                    Option("syncTimerCheck", "定时获取当前仓库的更新", sync.AutoFetch, () => edit(sync with { AutoFetch = !sync.AutoFetch })),
                    sync.AutoFetch ? Box("line syncInterval", T("每", "small muted"), Txt("10", interval, changeInterval, "fetchMinutes"), T("分钟", "small muted")) : null
                ),
                T("定时获取只刷新远程跟踪记录，不修改工作区，也不会自动合并、变基或推送。", "small muted wrap")
            )
        );
    }
}
