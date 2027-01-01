namespace BeautyGit;

public sealed partial class MainPage
{
    // A view query is replaceable. Navigating away cancels its result, never a Git write.
    void QueryRepository(Func<CancellationToken, Task> query)
    {
        if (busy != "" || home || repo == null || openingTab != null)
            return;
        RunTabRead(query);
    }

    void RunReadOnly(string caption, Func<Task> action) => Run(caption, action, readOnly: true);

    void ChangeFiles(string label, Func<Repository, Task> change)
    {
        var source = repo!;
        _ = ChangeRepository(label, () => change(source), filesOnly: true, quiet: true);
    }

    // Invoke the Git delegate immediately on the UI context, before the user can switch.
    // Multi-step operations capture their source explicitly. Only the final view update
    // uses the selected tab, and that update is itself a cancellable navigation.
    Task ChangeRepository(
        string label,
        Func<Task> change,
        Func<CancellationToken, Task>? after = null,
        bool filesOnly = false,
        bool quiet = false,
        string? success = null,
        Func<Repository.DiscardUndo?>? undo = null,
        bool refresh = true
    )
    {
        if (repo is not { } source || home || refresh && AwaitingReferences())
            return Task.CompletedTask;
        var job = BeginTransfer(source.Root, label);
        if (job == null)
            return Task.CompletedTask;
        job.Quiet = quiet;
        error = null;
        job.Cancellable = false;
        CancelPreview();
        CancelTabNavigation();
        if (branchLookup != null)
            _ = branchLookup.CancelAsync();
        job.Completion = Execute();
        return Task.CompletedTask;

        async Task Execute()
        {
            var refreshed = !refresh;
            try
            {
                using var trace = job.Trace = TraceTask();
                job.Status = Strings.ProgressAction(label);
                await change();
                job.Undo = undo?.Invoke();
                job.Status = success ?? Strings.CompletedAction(label);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                job.Failed = true;
                job.Status = ex.Message;
            }
            // Let Apply close the original confirmation even for synchronous completions.
            await Task.Yield();
            if (refresh && IsMounted && !lifetime.IsCancellationRequested && repo == source && !home && tabRead == null && dialog == null && merge == null && !MenuVisible)
            {
                await ReadTabAsync(async ct =>
                {
                    if (filesOnly)
                        await RefreshFiles(ct);
                    else
                        await Refresh(ct);
                    ct.ThrowIfCancellationRequested();
                    refreshed = true;
                    if (data!.Changes.Any(c => c.Conflict) || data.Pending != null || data.Rebase != null)
                    {
                        job.Warning = true;
                        if (!job.Failed)
                            job.Status = label + Strings.ActionRequiredInWorkingTree;
                        await ReviewWorkspace(ct);
                    }
                    else if (!job.Failed && after != null)
                        await after(ct);
                });
            }
            if (IsActiveTab(job.Path) && job.Trace?.LastOperation != null)
                _ = RememberCommand(job.Trace);
            FinishTransfer(job, refreshed: refreshed);
        }
    }

    async Task ReviewWorkspace(CancellationToken token)
    {
        focusDiff = false;
        closedGroups.Remove(ConflictGroup(data!));
        closedGroups.Remove(Strings.Staged);
        if (!InWork)
        {
            page = "work";
            await PreviewChange(token: token);
        }
    }

    // The native path chooser is modal, the actual file export is not.
    void ExportRepository(string path, Func<Task> save) => _ = ChangeRepository(Strings.Export, save, success: Strings.Exported + Path.GetFileName(path), refresh: false);
}
