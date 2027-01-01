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

    Task UpdateHistory(Func<Task> task, string? reveal = null, bool review = false) => ChangeRepository(dialog == null ? Strings.ContinueOperation : title, task, async ct =>
        {
            var snapshot = data!;
            if (review && snapshot.Changes.Any(c => c.Staged))
            {
                await ReviewWorkspace(ct);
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
                    await Inspect(index, ct);
                ct.ThrowIfCancellationRequested();
                centerCommit = snapshot.Head;
            }
            else if (snapshot.LocalRefs.ContainsKey(snapshot.Branch))
                await LocateBranch(snapshot.Branch, ct);
        });

    async Task CenterRevision(string id, CancellationToken ct)
    {
        var index = Array.FindIndex(data!.History, r => r.Id == id);
        if (index < 0)
            return;
        await Inspect(index, ct);
        ct.ThrowIfCancellationRequested();
        centerCommit = id;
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
                Field(Strings.BranchName, Txt(Strings.EGFeatureSearch, name, v => Update(() => name = v), "createName", submit: true)),
                canCheckout ? SwitchAfterOption(checkout, value => checkout = value) : null
            );
        Show(
            Strings.BranchActionsNewBranch,
            Form,
            Strings.Create,
            async () =>
            {
                var local = name.Trim();
                Task Create(Repository source) => source.CreateAt(target, local, false, checkout, null, lifetime.Token);
                if (checkout)
                    await ApplyCheckout(Create, prefs.Sync.AutoStashBranches, local);
                else
                    await ChangeRepository(
                        Strings.BranchActionsNewBranch,
                        () => Create(repo!),
                        ct =>
                        {
                            RevealBranch(local);
                            return CenterRevision(target.Id, ct);
                        }
                    );
            },
            () => !string.IsNullOrWhiteSpace(name)
        );
    }

    void ResetDialog(HistoryTarget target)
    {
        var mode = ResetMode.Mixed;
        Node Choice(ResetMode value, string label) =>
            Strategy("reset" + value, label, value == mode, () =>
                Update(() =>
                {
                    mode = value;
                    destructiveDialog = mode == ResetMode.Hard;
                    accept = mode == ResetMode.Hard ? Strings.HardReset : Strings.Reset;
                })
            );
        Show(
            Strings.ResetBranch,
            () =>
                Box(
                    "form opForm",
                    Box("column planRefs", FlowRef(Strings.CurrentBranch, target.Branch, target.Head)),
                    Field(Strings.ResetTo, CommitCard(target)),
                    Field(
                        Strings.ResetMode,
                        Box("line opMethods", Choice(ResetMode.Soft, Strings.Soft), Choice(ResetMode.Mixed, Strings.Mixed), Choice(ResetMode.Hard, Strings.Hard))
                    ),
                    mode == ResetMode.Hard
                        ? Box(
                            "column conflictForecast",
                            T(Strings.UncommittedTrackedChangesWillBeLostUntracked, "small wrap error"),
                            data!.Changes.Length > 0 ? T(Strings.WorkingTreeChanges(data.Changes.Length), "small wrap") : null
                        )
                        : T(mode == ResetMode.Soft ? Strings.MoveOnlyTheBranchPointerKeepThe : Strings.MoveTheBranchPointerAndResetThe, "small muted wrap")
                ),
            Strings.Reset,
            () => UpdateHistory(() => repo!.ResetAt(target, mode, lifetime.Token), target.Branch),
            destructive: mode == ResetMode.Hard
        );
    }

    void DetachDialog(HistoryTarget target) =>
        Show(
            Strings.CheckOutThisCommit,
            () =>
                Box(
                    "form opForm",
                    CommitCard(target),
                    T(Strings.HEADWillBeDetachedExistingBranchesStay, "small wrap"),
                    data!.Changes.Length > 0 ? T(prefs.Sync.AutoStashBranches ? CheckoutStashHint : Strings.YouHaveUncommittedChangesGitWillStop, "small muted wrap") : null
                ),
            Strings.HistoryDialogsCheckOut,
            () =>
                prefs.Sync.AutoStashBranches ? ApplyCheckout(source => source.DetachAt(target, lifetime.Token), true) : UpdateHistory(() => repo!.DetachAt(target, lifetime.Token))
        );

    void ApplyDialog(HistoryTarget target, CommitAction action)
    {
        bool pick = action == CommitAction.CherryPick,
            auto = true,
            append = true;
        var label = pick ? Strings.CherryPick : Strings.Revert;
        var parents = target.Commit.Parents;
        var mainline = parents.Length > 1 ? 1 : 0;
        Node Parent(string id, int index)
        {
            var title = data!.History.FirstOrDefault(r => r.Id == id)?.Subject;
            return Hit(
                "line parentOption" + (mainline == index + 1 ? " parentActive" : ""),
                () => Update(() => mainline = index + 1),
                Icon(mainline == index + 1 ? L.CircleCheck : L.Circle, 15, mainline == index + 1 ? "accent" : "muted"),
                T(Strings.Parent + (index + 1), "tiny muted"),
                T(id[..8], "mono small"),
                T(title ?? id, "small wrap grow")
            );
        }
        Show(
            Strings.CommitOperation(label),
            () =>
                Box(
                    "form opForm",
                    CommitCard(target),
                    Box("column planRefs", FlowRef(Strings.CurrentBranch, target.Branch, target.Head)),
                    T(pick ? Strings.ApplyThisCommitSChangesToThe : Strings.ApplyTheInverseChangesWhileKeepingThe, "small muted wrap"),
                    parents.Length > 1 ? Field(Strings.SelectTheMainlineParentForCalculatingThe, ListBox("column", parents.Select(Parent))) : null,
                    Box(
                        "column opChecks",
                        Option(
                            "autoCommit",
                            Strings.CommitAutomatically,
                            auto,
                            () =>
                                Update(() =>
                                {
                                    auto = !auto;
                                    accept = auto ? label : Strings.ApplyToIndex;
                                }),
                            note: Strings.LeaveUncheckedToReviewStagedChangesBefore
                        ),
                        pick && auto ? Option("appendSHA", Strings.AppendSourceHashToCommitMessage, append, () => Update(() => append = !append)) : null
                    )
                ),
            label,
            () => UpdateHistory(() => repo!.ApplyCommit(target, action, auto, append && auto, mainline, lifetime.Token), review: !auto)
        );
    }

    Node PendingBanner(PendingCommit operation)
    {
        var label = operation.Action == CommitAction.CherryPick ? Strings.CherryPick : Strings.Revert;
        var conflict = data!.Changes.Any(c => c.Conflict);
        Task Resume(RebaseAction action) => UpdateHistory(() => repo!.ResumeCommit(operation, action, lifetime.Token));
        void Confirm(RebaseAction action)
        {
            var verb = action == RebaseAction.Abort ? Strings.Abort : Strings.Skip;
            Show(
                Strings.OperationTitle(verb, label),
                () => Box("form", T(Strings.DropOperationStep(verb, label, operation.Id[..8]), "small wrap")),
                verb,
                () => Resume(action),
                destructive: true
            );
        }
        return Box(
            "column pendingBanner",
            Box("line", Icon(PickCommitIcon, 16, "accent"), T(Strings.ProgressAction(label), "small strong grow"), T(operation.Id[..8], "tiny mono")),
            T(conflict ? Strings.ResolveAndStageConflictsBeforeContinuing : Strings.ReviewStagedChangesBeforeContinuingSkipIf, "small muted wrap"),
            Box(
                "line",
                Btn(Strings.Abort, () => Confirm(RebaseAction.Abort), null, "flat abortPending"),
                Btn(Strings.Skip, () => Confirm(RebaseAction.Skip), null, "flat skipPending"),
                Gap(),
                conflict
                    ? Box("btn inactive blockedAction", T(Strings.ContinueAction(label)))
                    : Btn(Strings.ContinueAction(label), () => Run(Strings.ContinueAction(label), () => Resume(RebaseAction.Continue)), L.Play, "primary")
            )
        );
    }

    void ExportRevision(Revision revision, bool archive) => Run(archive ? Strings.ExportArchive : Strings.ExportPatch, async () =>
        {
            var extension = archive ? "zip" : "patch";
            var file = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title =
                        archive ? Strings.ExportThisCommitAsZIP
                        : revision.Parents.Length > 1 ? Strings.ExportDiffAgainstFirstParent
                        : Strings.SaveAsPatch,
                    SuggestedFileName = repo!.Name + "-" + revision.Short + "." + extension,
                    DefaultExtension = extension,
                }
            );
            if (file?.Path is { Length: > 0 } path)
                ExportRepository(path, () => repo.SaveCommit(revision, path, archive, lifetime.Token));
        });

    void TagActions(HistoryTarget target, string name, MenuItem add, Action divider) => PopulateTagMenu(name, target, add, divider, false);
}
