namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument RebaseIcon = BranchIcon("M6 8v8m0 3h5c5 0 7-3 7-8V5m-4 4 4-4 4 4M9 5a3 3 0 1 1-6 0 3 3 0 1 1 6 0M9 19a3 3 0 1 1-6 0 3 3 0 1 1 6 0");

    void ChooseRebaseTarget() => PickBranch(Strings.SelectRebaseTarget, b => PreviewRebase(b.Name, false, b.Remote != null));

    void PreviewRebase(string target, bool interactive, bool remote = false) =>
        QueryRepository(async token =>
        {
            var plan = await repo!.PrepareRebase(target, token, remote);
            token.ThrowIfCancellationRequested();
            await RebasePreview(plan, interactive, token);
        });

    void RebaseRevision(HistoryTarget target, bool interactive, ReplayAction? action = null) =>
        QueryRepository(async token =>
        {
            var plan = await repo!.PrepareRebase(target, action, token);
            token.ThrowIfCancellationRequested();
            await RebasePreview(plan, interactive, token, action, target.Id);
        });

    async Task RebasePreview(RebasePlan plan, bool interactive, CancellationToken token, ReplayAction? action = null, string? id = null)
    {
        if (data!.Branch != plan.Branch || plan.Head != data.Head)
            throw new InvalidOperationException(Strings.CurrentBranchChangedRefreshAndSelectAgain);
        var commits = interactive ? (await repo!.ReplayList(plan, token)).ToList() : null;
        token.ThrowIfCancellationRequested();
        if (action is { } preset)
        {
            var index = commits!.FindIndex(c => c.Id == id);
            if (index < 0)
                throw new InvalidOperationException(Strings.SelectedCommitMissingFromTheReplayList);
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
                T(Strings.UniqueCommits(count), "tiny muted")
            );
        Node Plan()
        {
            var form = Box(
                "form",
                Box(
                    "column planRefs",
                    Ref(Strings.CurrentBranch, plan.Branch, plan.Head, plan.LocalCount),
                    Ref(Strings.RebaseRebaseOnto, plan.Target, plan.Onto, plan.TargetCount, plan.Remote)
                )
            );
            if (commits != null)
            {
                if (commits.Count == 0)
                    form.Children.Add(T(Strings.NoUniqueCommitsToReplay, "muted small"));
                else
                {
                    form.Children.Add(T(Strings.ReplayFromTopToBottomSquashCombines, "small wrap muted"));
                    form.Children.Add(ListBox("column scroll replayList", commits.Select((c, i) => ReplayRow(commits, c, i))));
                }
            }
            var hint =
                plan.Root ? Strings.ReplayingFromTheRootRewritesBranchHistory
                : commits == null && plan.TargetCount == 0 ? Strings.CurrentBranchIncludesAllTargetCommits
                : plan.LocalCount == 0 ? Strings.CurrentBranchWillFastForwardToThe
                : plan.RevisionTarget ? Strings.ReplayCommitsInThisOrderRebasingRewrites
                : Strings.ReplayUniqueCommitsOntoTheTargetThis;
            if (commits != null && commits.Count < plan.LocalCount)
                hint += Strings.ReplayIsLinearMergeCommitsOrEquivalent;
            form.Children.Add(T(hint, "wrap small"));
            if (data.Changes.Length > 0)
                form.Children.Add(Option("rebaseStash", Strings.AutoStashAndRestoreTrackedChanges, autoStash, () => Update(() => autoStash = !autoStash)));
            return form;
        }
        var title = interactive ? Strings.InteractiveRebase : Strings.Rebase;
        if (interactive ? commits!.Count == 0 : plan.TargetCount == 0)
            Show(title, Plan, kind: interactive ? DialogKind.Replay : DialogKind.Standard);
        else
            Show(
                title,
                Plan,
                Strings.StartRebase,
                () => ChangeRebase(() => repo!.StartRebase(plan, lifetime.Token, commits, autoStash)),
                hasEdits: () => commits != null && !commits.SequenceEqual(originalPlan!),
                kind: interactive ? DialogKind.Replay : DialogKind.Standard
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
                index > 0 ? Tool(L.ArrowUp, Strings.MoveUp, () => Move(index - 1)) : Box("tool"),
                index < items.Count - 1 ? Tool(L.ArrowDown, Strings.MoveDown, () => Move(index + 1)) : Box("tool"),
                Hint(item.Id, T(item.Id[..7], "tiny mono")),
                T(item.Subject, "small grow wrap" + (item.Action == ReplayAction.Drop ? " muted" : "")),
                Mode(Strings.Pick, ReplayAction.Pick),
                Mode(Strings.Reword, ReplayAction.Reword),
                Mode(Strings.Edit, ReplayAction.Edit),
                Mode(Strings.RebaseSquash, ReplayAction.Squash),
                Mode(Strings.Fixup, ReplayAction.Fixup),
                Mode(Strings.Discard, ReplayAction.Drop)
            ),
            item.Action == ReplayAction.Reword
                ? Box("rewordBox", Txt(Strings.CommitSubjectAndBody, item.Message, v => items[index] = items[index] with { Message = v }, "reword-" + item.Id, true))
                : null
        );
        row.Key = item.Id;
        return row;
    }

    Task ChangeRebase(Func<Task> change, bool abort = false) => ChangeRepository(abort ? Strings.AbortRebase : Strings.RebaseRebase, change, async ct =>
        {
            focusDiff = false;
            if (data!.Branches.Contains(data.Branch))
            {
                RevealBranch(data.Branch);
                await LocateBranch(data.Branch, ct);
            }
        });

    void EditStoppedCommit(RebaseState state) =>
        QueryRepository(async token =>
        {
            var message = await repo!.HeadMessage();
            token.ThrowIfCancellationRequested();
            var original = message;
            var head = data!.Head!;
            Show(
                Strings.EditPausedCommit,
                () => Box("form", T(Strings.StagedChangesWillBeIncludedInThis, "small muted wrap"), Txt(Strings.SubjectAndBody, message, v => message = v, "amendStopped", true)),
                Strings.AmendCommit,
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
                abort ? Strings.AbortRebase : Strings.SkipCurrentCommit,
                () =>
                    Box("form", T(data.Branch, "strong wrap"), T(abort ? Strings.ReturnToThePreRebaseCommitConflict : Strings.DiscardThisCommitAndItsConflictResolutions, "wrap")),
                abort ? Strings.AbortRebase : Strings.SkipCommit,
                () => Resume(action),
                destructive: true
            );
        }
        return Box(
            "bar rebaseBar",
            HeadIndicator(),
            Icon(RebaseIcon, 17, "accent"),
            T(Strings.Rebasing, "strong"),
            state.Total > 0 ? T($"{state.Step} / {state.Total}", "count changeCount") : null,
            state.Stopped.Length >= 8 ? T(state.Stopped[..8], "tiny mono") : null,
            Box("vline"),
            T(
                conflicts > 0 ? Strings.ConflictsLeft(conflicts)
                    : state.Editing ? Strings.PausedForEdits
                    : Strings.ReviewStagedChangesBeforeContinuing,
                "small muted grow"
            ),
            state.Editing ? Btn(Strings.AmendCommit, () => EditStoppedCommit(state), L.Pencil, "outline amendStopped") : null,
            InWork ? null : Btn(Strings.ViewWorkingTree, OpenWorkView, L.FileCode, "flat"),
            Btn(Strings.Abort, () => Confirm(RebaseAction.Abort), null, "flat abortRebase"),
            Btn(Strings.SkipThisCommit, () => Confirm(RebaseAction.Skip), null, "outline skipCommit"),
            conflicts > 0
                ? Box("btn inactive", T(Strings.ContinueRebase))
                : Btn(Strings.ContinueRebase, () => Run(Strings.ContinuingRebase, () => Resume(RebaseAction.Continue)), L.Play, "primary continueRebase"),
            RailToggle()
        );
    }
}
