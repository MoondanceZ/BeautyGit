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
        var rejection = sync.RejectedPush == PushRejectionMode.FollowPull ? Strings.RebaseOrMergeUsingTheRepositoryS : RejectionHint(sync.RejectedPush);

        return Box(
            "column scroll grow syncSettings",
            Box(
                "column syncGroup",
                Box(
                    "line",
                    Icon(L.Download, 16, "accent"),
                    T(Strings.PullMethod, "strong"),
                    Gap(),
                    T((root == null ? Strings.GlobalDefault : Strings.CurrentRepository) + " · " + PullLabel(effective), "small accent")
                ),
                Box("line syncPull", T(Strings.GlobalDefault, "small medium syncScope"), UpdateMethods(sync.DefaultPull, v => edit(sync with { DefaultPull = v }))),
                root == null
                    ? null
                    : Box(
                        "line syncPull",
                        Box("line syncScope", Hint(root, T(Strings.ThisRepo, "small medium")), T(projects.DisplayName(root), "small muted grow")),
                        Box(
                            "line opMethods",
                            ForRepository(null, Strings.UseGlobal),
                            ForRepository(PullMode.Rebase, Strings.RebaseRebase),
                            ForRepository(PullMode.Merge, Strings.Merge),
                            ForRepository(PullMode.FastForward, Strings.FastForwardOnly)
                        )
                    ),
                T(UpdateHint(effective), "small muted wrap"),
                Option("syncStash", Strings.AutoStashTrackedChangesDuringPullRebase, sync.AutoStash, () => edit(sync with { AutoStash = !sync.AutoStash })),
                Option("syncBranchStash", Strings.AutoStashTrackedChangesWhenSwitchingOr, sync.AutoStashBranches, () =>
                    edit(sync with { AutoStashBranches = !sync.AutoStashBranches })
                )
            ),
            Box(
                "column syncGroup",
                Box("line", Icon(L.Upload, 16, "accent"), T(Strings.RemoteAheadOnPush, "strong"), Gap(), T(Strings.GitConfigurationAllRepos, "tiny muted")),
                Box(
                    "line opMethods",
                    WhenRejected(PushRejectionMode.Ask, Strings.Ask),
                    WhenRejected(PushRejectionMode.FollowPull, Strings.UsePull),
                    WhenRejected(PushRejectionMode.Rebase, Strings.SyncSettingsRebase),
                    WhenRejected(PushRejectionMode.Merge, Strings.SyncSettingsMerge),
                    WhenRejected(PushRejectionMode.Stop, Strings.Stop)
                ),
                T(rejection, "small wrap"),
                T(Strings.OnlyWhenPushingToTheCurrentUpstream, "small muted wrap"),
                Option("syncSubmodules", Strings.CheckThatSubmoduleCommitsHaveBeenPushed, sync.CheckSubmodules, () => edit(sync with { CheckSubmodules = !sync.CheckSubmodules }))
            ),
            Box(
                "column syncGroup fetchGroup",
                Box("line", Icon(L.Cloud, 16, "accent"), T(Strings.FetchUpdates, "strong")),
                Option("syncPrune", Strings.PruneStaleRemoteTrackingBranchesOnFetch, sync.Prune, () => edit(sync with { Prune = !sync.Prune })),
                Box(
                    "line syncTimer",
                    Option("syncTimerCheck", Strings.FetchPeriodicallyInTheActiveRepository, sync.AutoFetch, () => edit(sync with { AutoFetch = !sync.AutoFetch })),
                    sync.AutoFetch
                        ? Box("line syncInterval", T(Strings.Every, "small muted"), Txt("10", interval, changeInterval, "fetchMinutes"), T(Strings.Min, "small muted"))
                        : null
                ),
                T(Strings.AutomaticFetchUpdatesTrackingRefsOnlyIt, "small muted wrap")
            )
        );
    }
}
