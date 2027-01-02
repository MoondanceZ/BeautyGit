namespace BeautyGit;

public sealed partial class MainPage
{
    enum SubmitAction
    {
        Commit,
        CommitAndPush,
    }

    void Submit(bool push)
    {
        if (repo is not { } source || data is not { } s || busy != "" || tabRead != null || AwaitingReferences() || WriteBlocked(source.Root))
            return;
        var replace = amend && !s.Merging && s.Head != null;
        var destination = push ? s.CurrentPush() : null;
        if (push && destination == null)
        {
            if (s.Remotes.Length == 0)
                RemoteEditor(null);
            else
                Update(() => error = Strings.UnknownPushDestinationCheckOutALocal);
            return;
        }
        void Start()
        {
            var job = BeginTransfer(source.Root, Strings.Commit);
            if (job == null)
                return;
            CancelPreview();
            if (branchLookup != null)
                _ = branchLookup.CancelAsync();
            error = null;
            notice = "";
            job.Submitting = push ? SubmitAction.CommitAndPush : SubmitAction.Commit;
            job.Status = Strings.CommitTasksCommitting;
            job.Completion = RunCommit(job, source, s, commit, replace, destination, CurrentPushPolicy, prefs.Sync);
        }
        if (replace)
        {
            var label = push ? Strings.AmendAndPush : Strings.AmendLastCommit;
            var hint =
                Strings.ThisRewritesTheLatestCommitOnThe
                + (destination == null ? "" : Strings.AfterCommitPushTo(destination.Remote, destination.Destination))
                + (push && prefs.Sync.CheckSubmodules ? Strings.SubmoduleCommitsWillBeCheckedBeforePush : "");
            var scope = workList?.Source == s.Changes ? workList : new WorkList(this, s.Changes);
            Show(
                label,
                () => Box("form", T(s.Branch, "strong"), T(hint, "wrap"), T(commit, "wrap muted small"), scope.HiddenStaged > 0 ? CommitContents(scope) : null),
                label,
                () =>
                {
                    Start();
                    return Task.CompletedTask;
                }
            );
        }
        else
            Start();
    }

    // The tab can change at every await. All Git inputs belong to the original click.
    async Task RunCommit(Transfer job, Repository source, Snapshot expected, string message, bool replace, PushOptions? destination, PushRejectionMode mode, SyncPreferences sync)
    {
        var ct = job.Stop.Token;
        Func<Transfer, CancellationToken, Task<string>>? push = null;
        var committed = false;
        try
        {
            using var trace = job.Trace = TraceTask();
            if (expected.Changes.Any(c => c.Conflict))
                throw new InvalidOperationException(Strings.ResolveAllConflictsFirst);
            if (!expected.Changes.Any(c => c.Staged) && !expected.Merging && !replace)
                throw new InvalidOperationException(Strings.StageTheFilesToCommitFirst);
            if (string.IsNullOrWhiteSpace(message))
                throw new InvalidOperationException(Strings.CommitTasksEnterACommitMessage);
            if (replace || destination != null)
            {
                var current = await source.Load(ct);
                if (current.Head != expected.Head || current.Branch != expected.Branch || destination != null && current.CurrentPush() != destination)
                    throw new InvalidOperationException(Strings.BranchCommitOrPushDestinationChangedRefresh);
            }
            await source.CheckCommitSnapshot(expected, ct);
            ct.ThrowIfCancellationRequested();
            await source.Commit(message, replace);
            committed = true;
            job.Status = Strings.CommitTasksCommittedLocally;
            ClearSubmittedDraft(job);
            if (destination != null)
            {
                var fresh = await source.Load(ct);
                var options = destination with { LocalTip = fresh.Head };
                if (options != fresh.CurrentPush())
                    throw new InvalidOperationException(Strings.PushDestinationChangedReviewAndPushManually);
                ShowCommittedWorkspace(source, expected, fresh);
                push = PreparePush(source, fresh, options with { CheckSubmodules = sync.CheckSubmodules }, mode, sync.AutoStash, !replace);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            job.Failed = true;
            job.Status = (committed ? Strings.CommittedLocallyPushIncomplete : "") + ex.Message;
        }
        job.Submitting = null;
        if (push == null)
        {
            FinishTransfer(job);
            return;
        }

        // Keep the same repository reservation. A network retry must never repeat the commit.
        job.Label = Strings.TagActionsPush;
        job.Sync = SyncAction.Push;
        job.FromCommit = true;
        job.Waiting = true;
        job.Status = Strings.Queued;
        job.Trace = null;
        Invalidate();
        await RunTransfer(job, push, batch: false, fetchOnly: false);
    }

    // The workspace monitor waits for the push. Show the local result now only if the original view is still active.
    void ShowCommittedWorkspace(Repository source, Snapshot expected, Snapshot fresh)
    {
        if (repo != source || !InWork || tabRead != null || dialog != null || merge != null || data?.Head != expected.Head)
            return;
        data = fresh;
        ResetHistory();
        ReconcileSelection(fresh.Changes);
        UpdateSummary(source, fresh);
        CancelPreview();
        var (file, index) = DefaultPreview(fresh.Changes, picked, stagedSide);
        picked = null;
        patch = "";
        if (file == null)
            focusDiff = false;
        else if (!file.Conflict)
            ViewChange(file, index);
    }
}
