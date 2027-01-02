namespace BeautyGit;

public sealed partial class MainPage
{
    static string PullLabel(PullMode mode) =>
        mode switch
        {
            PullMode.Rebase => Strings.PushDialogsRebase,
            PullMode.Merge => Strings.PushDialogsMerge,
            _ => Strings.FFOnly,
        };

    Node UpdateMethods(PullMode mode, Action<PullMode> select, bool retry = false)
    {
        Node Method(PullMode value, string key) => Strategy(key, PullLabel(value), mode == value, () => Update(() => select(value)));
        return Box("line opMethods pullMethods", Method(PullMode.Rebase, "pullRebase"), Method(PullMode.Merge, "pullMerge"), retry ? null : Method(PullMode.FastForward, "pullFF"));
    }

    static string UpdateHint(PullMode mode) =>
        mode switch
        {
            PullMode.Merge => Strings.FastForwardWhenPossibleOnDivergenceCreate,
            PullMode.Rebase => Strings.ReplayLocalCommitsOntoTheRemoteTip,
            _ => Strings.FastForwardOnlyStopOnDivergence,
        };

    static string RejectionHint(PushRejectionMode mode) =>
        mode switch
        {
            PushRejectionMode.Rebase => Strings.RebaseOntoNewRemoteCommitsAndRetry,
            PushRejectionMode.Merge => Strings.MergeNewRemoteCommitsAndRetryOnce,
            PushRejectionMode.Stop => Strings.StopPushingIfTheRemoteIsAhead,
            _ => Strings.AskWhetherToRebaseMergeOrCancel,
        };

    PushRejectionMode CurrentPushPolicy => prefs.Sync.RejectionFor(prefs.PullFor(repo?.Root));

    Task SendPush(PushOptions options)
    {
        StartTransfer(repo!.Root, Strings.TagActionsPush, PreparePush(repo, data!, options, CurrentPushPolicy, prefs.Sync.AutoStash), sync: SyncAction.Push);
        return Task.CompletedTask;
    }

    Func<Transfer, CancellationToken, Task<string>> PreparePush(Repository source, Snapshot state, PushOptions options, PushRejectionMode mode, bool stash, bool allowUpdate = true)
    {
        var eligible =
            allowUpdate
            && options.Local == state.Branch
            && state.Rebase == null
            && state.LocalRefs.TryGetValue(options.Local, out var local)
            && local.TracksRemote
            && local.Remote == options.Remote
            && local.RemoteBranch == "refs/heads/" + options.Destination
            && !options.SetUpstream
            && !options.IncludeTags
            && options.Lease == null
            && mode != PushRejectionMode.Stop;
        return async (job, ct) =>
        {
            RejectedPush? pending = null;
            if (eligible)
                pending = await source.PushOrRequestUpdate(options, ct);
            else
                await source.Push(options, ct);
            if (pending == null)
                return job.FromCommit ? Strings.CommittedAndPushed : Strings.PushSucceeded;
            if (mode == PushRejectionMode.Ask)
            {
                job.Warning = true;
                job.Review = () => AskPushUpdate(pending, job.FromCommit);
                return Strings.RemoteHasNewCommitsChooseHowTo;
            }
            return await UpdatePush(source, job, pending, mode == PushRejectionMode.Merge ? PullMode.Merge : PullMode.Rebase, stash, ct);
        };
    }

    void AskPushUpdate(RejectedPush rejected, bool committed)
    {
        var o = rejected.Options;
        var method = prefs.PullFor(repo?.Root) == PullMode.Merge ? PullMode.Merge : PullMode.Rebase;
        bool remember = false,
            stash = prefs.Sync.AutoStash;
        Show(
            Strings.RemoteHasNewCommits,
            () =>
                Box(
                    "form opForm",
                    Box(
                        "column planRefs",
                        FlowRef(Strings.IntegrationDialogsLocalBranch, o.Local, o.LocalTip),
                        FlowRef(Strings.Upstream, o.Remote + "/" + o.Destination, remote: true)
                    ),
                    T(Strings.LocalCommitsKeptPushRetriesOnceAfter, "small wrap"),
                    Field(Strings.UpdateMethod, UpdateMethods(method, v => method = v, true)),
                    T(UpdateHint(method), "small wrap muted"),
                    Box(
                        "column opChecks",
                        Option("retryStash", Strings.AutoStashAndRestoreTrackedChangesThis, stash, () => Update(() => stash = !stash)),
                        Option(
                            "rememberRetry",
                            Strings.RememberMethod,
                            remember,
                            () => Update(() => remember = !remember),
                            note: Strings.AllRepositoriesWillUpdateAndRetryAutomatically
                        )
                    )
                ),
            Strings.UpdateAndPush,
            async () =>
            {
                if (remember)
                {
                    if (failedSettings)
                        throw new InvalidOperationException(Strings.CannotSaveSettingsUncheckRememberMethodAnd);
                    var previous = prefs.Sync;
                    prefs.Sync = previous with { RejectedPush = method == PullMode.Merge ? PushRejectionMode.Merge : PushRejectionMode.Rebase };
                    Save();
                    if (error != null)
                    {
                        prefs.Sync = previous;
                        throw new InvalidOperationException(error);
                    }
                }
                await RetryPush(rejected, method, stash, committed);
            }
        );
    }

    Task RetryPush(RejectedPush rejected, PullMode mode, bool stash, bool committed)
    {
        var source = repo!;
        StartTransfer(source.Root, Strings.UpdateAndPush, (job, ct) => UpdatePush(source, job, rejected, mode, stash, ct), fromCommit: committed, sync: SyncAction.Push);
        return Task.CompletedTask;
    }

    static async Task<string> UpdatePush(Repository source, Transfer job, RejectedPush rejected, PullMode mode, bool stash, CancellationToken ct)
    {
        var sent = await source.UpdateAndRetry(rejected, mode, stash, ct);
        job.Warning = !sent;
        if (!sent)
        {
            var state = await source.Load(ct);
            job.Details =
                state.Rebase != null ? Strings.RebaseConflictResolveStageContinueAndPush
                : state.Merging ? Strings.MergeConflictResolveCommitAndPushManually
                : Strings.PushStoppedDueToStashConflictsCheck;
        }
        return sent
            ? Strings.Completed + (mode == PullMode.Merge ? Strings.Merge : Strings.RebaseRebase) + Strings.AndPushedAgain
            : Strings.PushPausedResolveConflictsCheckStashesAnd;
    }
}
