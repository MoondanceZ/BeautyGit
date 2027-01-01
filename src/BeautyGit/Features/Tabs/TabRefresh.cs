using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    enum ReadScope
    {
        Workspace,
        References,
        Full,
    }

    sealed record TabRead(long Version, long Metadata, int Generation, WorkspaceStatus? Status, Snapshot? Fresh);

    // Only the UI thread owns the request and publishes its result. Another
    // consumer (e.g. activation during a background read) can join the same
    // generation. Cancelling one wait must not cancel another consumer.
    sealed partial class TabSnapshot
    {
        sealed record Pending(long Version, long Metadata, int Generation, ReadScope Scope, CancellationTokenSource Stop, Task<TabRead> Work);

        Pending? reading;
        int generation;

        public void MarkNetworkChange()
        {
            generation++;
            NetworkChanged = true;
        }

        public void Close()
        {
            generation++;
            if (reading != null)
                _ = reading.Stop.CancelAsync();
            Watch.Dispose();
        }

        public bool Current(TabRead read) => read.Generation == generation && read.Metadata == Watch.MetadataVersion;

        public ReadScope Scope(bool verify = false)
        {
            if (NetworkChanged || verify && NeedsVerification || Watch.RequiresFullRead(MetadataVersion))
                return ReadScope.Full;
            return MetadataVersion != Watch.MetadataVersion ? ReadScope.References : ReadScope.Workspace;
        }

        public Task<TabRead> Read(MainPage owner, ReadScope scope, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            long version = Watch.Version,
                meta = Watch.MetadataVersion;
            if (scope != ReadScope.Full && meta != MetadataVersion)
                scope = Scope();
            var id = generation;
            if (reading is { } active && active.Version == version && active.Metadata == meta && active.Generation == id && active.Scope == scope)
            {
                owner.performance.Shared++;
                return active.Work.WaitAsync(token);
            }
            var stop = CancellationTokenSource.CreateLinkedTokenSource(owner.lifetime.Token);
            stop.CancelAfter(TimeSpan.FromSeconds(30));
            var background = !owner.IsActiveTab(Source.Root);
            var previous = State;
            var inspectModules = !background && (owner.showModules || owner.FilteringRefs) && version != FileVersion;
            var start = Stopwatch.GetTimestamp();
            var job = Task.Run(
                async () =>
                {
                    var ct = stop.Token;
                    WorkspaceStatus? files = null;
                    Snapshot? fresh = null;
                    if (scope == ReadScope.Workspace)
                    {
                        var reader = background ? Source.LocalReader(false) : Source;
                        files = await reader.ReadWorkspace(ct);
                        // Fallback for a missed event. A status read cannot update
                        // history or resolve an interrupted operation by itself.
                        bool ModuleChanged(Change change) =>
                            change.Path == ".gitmodules" || previous.Submodules is { Length: > 0 } entries && entries.Any(m => m.Path == change.Path);
                        if (files.Head != previous.Head || (files.Branch ?? previous.Rebase?.Branch ?? "HEAD") != previous.Branch)
                            fresh = background ? await Source.Preload(ct) : await Source.Load(ct);
                        else if (inspectModules && previous.Submodules is { Length: > 0 } || files.Changes.Any(ModuleChanged) || previous.Changes.Any(ModuleChanged))
                        {
                            // A submodule can change revisions without moving the parent HEAD.
                            // Do not walk the parent's history again on every editor save.
                            var modules = await reader.ReadModuleSummary(ct);
                            if (modules == null ? previous.Submodules != null : previous.Submodules == null || !modules.SequenceEqual(previous.Submodules))
                                fresh = previous with { Changes = files.Changes, StagedVersion = files.StagedVersion, Submodules = modules };
                        }
                    }
                    else if (scope == ReadScope.References)
                        fresh = await Source.ReloadReferences(previous, ct, background);
                    else
                        fresh = background ? await Source.Preload(ct) : await Source.Load(ct);
                    return new TabRead(version, meta, id, files, fresh);
                },
                stop.Token
            );
            var item = new Pending(version, meta, id, scope, stop, job);
            reading = item;
            _ = Finish();
            return job.WaitAsync(token);

            async Task Finish()
            {
                try
                {
                    await job;
                    owner.performance.Record(
                        scope switch
                        {
                            ReadScope.Workspace => Strings.WorkingTreeStatus,
                            ReadScope.References => Strings.IncrementalRefRefresh,
                            _ => Strings.FullRefresh,
                        },
                        start
                    );
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                { /* Each live waiter handles the error. */
                }
                finally
                {
                    if (reading == item)
                        reading = null;
                    stop.Dispose();
                }
            }
        }
    }

    // Do not open a confirmation based on stale ref labels. Browsing and tab
    // navigation remain independent of this short verification.
    bool AwaitingReferences()
    {
        if (home || ActiveSnapshot?.VerifyingRefs != true)
            return false;
        checkWorkspace = true;
        Notify(ToastKind.Info, Strings.CheckingBranchesTryAgainShortly);
        return true;
    }
}
