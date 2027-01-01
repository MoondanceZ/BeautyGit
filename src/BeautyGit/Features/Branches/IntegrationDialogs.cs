namespace BeautyGit;

public sealed partial class MainPage
{
    void PreviewMerge(string branch, bool remote = false, HistoryTarget? revision = null, bool isTag = false) =>
        QueryRepository(async token =>
        {
            var s = data!;
            if (s.Head == null)
                throw new InvalidOperationException(Strings.CheckOutALocalBranchFirst);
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
                    MergeMode.FastForward => plan.LocalCount == 0 ? Strings.AdvanceTheBranchPointerWithoutCreatingA : Strings.BranchesDivergedChooseAnotherMergeMethod,
                    MergeMode.NoFastForward => Strings.CreateAMergeCommitEvenIfA,
                    MergeMode.Squash => Strings.StageAllChangesAsOneCommitThem,
                    MergeMode.NoCommit => Strings.PauseBeforeCreatingTheMergeCommitReview,
                    _ => Strings.UseRepositorySettingsUsuallyFastForwardWhen,
                };
                var showPaths = conflicts is { Length: > 0 };
                return Box(
                    "form opForm mergeForm",
                    Box(
                        "column planRefs",
                        FlowRef(Strings.MergeFrom, branch, plan.Tip, remote, singleLine: showPaths),
                        FlowRef(Strings.CurrentBranch, s.Branch, plan.Head, singleLine: showPaths)
                    ),
                    Box(
                        "line",
                        T(Strings.Incoming(plan.Incoming), "strong small"),
                        T(Strings.LocalOnly(plan.LocalCount), "small muted"),
                        Gap(),
                        plan.Incoming == 0
                            ? null
                            : Btn(
                                Strings.CheckConflicts,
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
                        : conflicts.Length == 0 ? T(Strings.NoFileConflictsDetectedBetweenCommits, "small accent")
                        : Box(
                            "column listGroup conflictForecast",
                            T(Strings.ExpectedConflicts(conflicts.Length), "small error"),
                            ListBox("column scroll conflictPaths", conflicts.Select(n => T(n, "small wrap")))
                        ),
                    plan.Incoming == 0
                        ? T(Strings.CurrentBranchAlreadyIncludesAllIncomingCommits, "small muted")
                        : Field(
                            Strings.MergeStrategy,
                            Box(
                                "line opMethods",
                                Choice(MergeMode.Default, Strings.Default),
                                Choice(MergeMode.FastForward, Strings.FastForwardOnly),
                                Choice(MergeMode.NoFastForward, Strings.NoFastForward),
                                Choice(MergeMode.Squash, Strings.Squash),
                                Choice(MergeMode.NoCommit, Strings.NoCommit)
                            )
                        ),
                    plan.Incoming == 0 ? null : T(hint, "small wrap" + (mode == MergeMode.FastForward && plan.LocalCount > 0 ? " error" : " muted")),
                    plan.Incoming != 0 ? Option("mergeStash", Strings.AutoStashAndRestoreTrackedChanges, stash, () => Update(() => stash = !stash)) : null,
                    plan.Incoming != 0 && canEdit ? Option("mergeEdit", Strings.CustomMergeCommitMessage, custom, () => Update(() => custom = !custom)) : null,
                    custom && canEdit ? Txt(Strings.MergeMessage, message, v => message = v, "mergeMessage", true) : null
                );
            }
            var heading = isTag ? Strings.MergeTag : Strings.MergeBranch;
            if (plan.Incoming == 0)
                Show(heading, Content, kind: DialogKind.Operation);
            else
                Show(
                    heading,
                    Content,
                    Strings.Merge,
                    () =>
                    {
                        var edit = custom && (mode == MergeMode.NoFastForward || mode == MergeMode.Default && plan.LocalCount > 0);
                        if (edit && string.IsNullOrWhiteSpace(message))
                            throw new InvalidOperationException(Strings.EnterAMergeCommitMessage);
                        return ApplyIntegration(() => repo.Merge(plan, mode, edit ? message : null, lifetime.Token, stash), mode is MergeMode.Squash or MergeMode.NoCommit);
                    },
                    () => mode != MergeMode.FastForward || plan.LocalCount == 0,
                    hasEdits: () => message != original,
                    kind: DialogKind.Operation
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
                        removeRemote ? Strings.DeleteLocalAndRemoteBranches
                        : force ? Strings.ForceDelete
                        : Strings.DeleteLocalBranch;
                });
            Show(
                Strings.DeleteLocalBranch,
                () =>
                    Box(
                        "form opForm",
                        Box("column planRefs", FlowRef(Strings.IntegrationDialogsLocalBranch, name, plan.Tip)),
                        T(
                            plan.Unique == 0 ? Strings.AllCommitsAreIncludedInTheCurrent : Strings.CommitsMissingFromTheCurrentBranchCheck(plan.Unique),
                            plan.Unique == 0 ? "small muted wrap" : "small error wrap"
                        ),
                        Box(
                            "column opChecks",
                            Option("forceDelete", Strings.ForceDeleteUnmergedLocalBranch, force, () => Change(() => force = !force), true),
                            upstream == null
                                ? null
                                : Option(
                                    "alsoRemote",
                                    Strings.AlsoDeleteRemoteBranch + upstream.FullName,
                                    removeRemote,
                                    () => Change(() => removeRemote = !removeRemote),
                                    danger: true,
                                    note: Strings.AffectsOthersStopsOnRemoteUpdates
                                )
                        )
                    ),
                Strings.DeleteLocalBranch,
                () =>
                {
                    var source = repo;
                    return ChangeRepository(Strings.DeleteBranch, async () =>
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
                            throw new InvalidOperationException(Strings.LocalBranchDeletedRemoteDeletionIncomplete + ex.Message, ex);
                        }
                    });
                },
                () => plan.Unique == 0 || force,
                destructive: true
            );
        });
}
