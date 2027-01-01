namespace BeautyGit;

public sealed partial class MainPage
{
    readonly CommitDraftStore draftStore = new(SettingsPath);
    readonly Dictionary<string, string> pendingDrafts = new(Projects.Paths);
    CancellationTokenSource? draftDelay;
    string draftMessage = "";
    string commit
    {
        get => draftMessage;
        set => EditDraft(value);
    }

    void RestoreDraft(string root)
    {
        draftMessage = "";
        try
        {
            draftMessage = pendingDrafts.TryGetValue(root, out var pending) ? pending : draftStore.Read(root).Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            error = Strings.CannotReadCommitDraft + ex.Message;
        }
    }

    void EditDraft(string text)
    {
        draftMessage = text.Replace("\r\n", "\n");
        if (repo == null)
            return;
        if (RunningTransfer(repo.Root) is { } job && (job.Submitting != null || job.Generating))
            job.DraftEdited = true;
        // An unchanged amend prefill belongs to HEAD, never to a new commit.
        pendingDrafts[repo.Root] = prefilledMessage == commit ? "" : commit;
        draftDelay?.Cancel();
        if (commit.Length == 0)
        {
            FlushDrafts();
            return;
        }
        draftDelay = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _ = SaveDraftAfterPause(draftDelay);
    }

    void ClearSubmittedDraft(Transfer job)
    {
        if (Projects.Paths.Equals(repo?.Root, job.Path))
        {
            ClearAmend();
            if (!job.DraftEdited)
                draftMessage = "";
        }
        if (job.DraftEdited)
            return;
        // A tab switch may already have flushed this draft. Never flush the new tab's edits here.
        pendingDrafts[job.Path] = "";
        try
        {
            draftStore.Write(job.Path, CommitDraft.Empty);
            pendingDrafts.Remove(job.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NotifyError(Strings.CannotClearCommittedDraft + ex.Message, job.Path);
        }
    }

    async Task SaveDraftAfterPause(CancellationTokenSource delay)
    {
        try
        {
            await Task.Delay(350, delay.Token);
            if (delay == draftDelay && IsMounted)
            {
                draftDelay = null;
                FlushDrafts();
                if (pendingDrafts.Count != 0)
                    Invalidate();
            }
        }
        catch (OperationCanceledException) when (delay.IsCancellationRequested) { }
        finally
        {
            delay.Dispose();
        }
    }

    void FlushDrafts()
    {
        draftDelay?.Cancel();
        draftDelay = null;
        if (pendingDrafts.Count == 0)
            return;
        foreach (var (path, value) in pendingDrafts.ToArray())
        {
            try
            {
                draftStore.Write(path, CommitDraft.FromMessage(value));
                pendingDrafts.Remove(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error = Strings.CannotSaveCommitDraftFor(projects.DisplayName(path)) + ex.Message;
            }
        }
    }
}
