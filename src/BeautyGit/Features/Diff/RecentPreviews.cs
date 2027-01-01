namespace BeautyGit;

public sealed partial class MainPage
{
    // A path can mean a working copy, an index entry or any one of several
    // commits. Include both sides of renames and the Git preview option.
    readonly record struct PreviewTarget(Change? File, bool Index, string? Commit, FileDelta? Delta, bool IgnoreCr, string? CompareTo = null, bool Stash = false)
    {
        public string Path => File?.Path ?? Delta!.Path;

        public Task<string> Read(Repository source, CancellationToken ct) =>
            File != null ? ReadPreview(source, File, Index, ct)
            : Delta!.Binary ? Task.FromResult(Strings.BinaryFile)
            : source.Patch(Commit!, Delta, ct);
    }

    sealed partial class TabSnapshot
    {
        readonly List<(PreviewTarget Key, PreparedDiff Diff)> previews = [];
        long previewVersion = -1;
        public long PreviewBytes { get; private set; }

        public bool CanPreview(long stamp) => Watch.CoversRepository && FileVersion == stamp && Watch.Version == stamp && !NetworkChanged && git == GitInstallation.Executable;

        public void TrimPreviews(long budget)
        {
            if (!CanPreview(previewVersion))
                budget = 0;
            while (previews.Count > 0 && (PreviewBytes > budget || previews.Count > 32))
            {
                PreviewBytes -= previews[^1].Diff.EstimatedBytes;
                previews.RemoveAt(previews.Count - 1);
            }
        }

        public PreparedDiff? FindPreview(PreviewTarget key, long stamp)
        {
            if (previewVersion != stamp || !CanPreview(stamp))
                return null;
            var i = previews.FindIndex(p => p.Key == key);
            if (i < 0)
                return null;
            var hit = previews[i];
            if (i != 0)
            {
                previews.RemoveAt(i);
                previews.Insert(0, hit);
            }
            return hit.Diff;
        }

        public void RememberPreview(PreviewTarget key, long stamp, PreparedDiff diff, long budget)
        {
            // Never reuse errors, binary notices or a result overtaken by an edit.
            if (diff.Patch.Hunks.Length == 0 || diff.EstimatedBytes > budget || !CanPreview(stamp))
                return;
            if (previewVersion != stamp)
            {
                TrimPreviews(0);
                previewVersion = stamp;
            }
            var i = previews.FindIndex(p => p.Key == key);
            if (i >= 0)
            {
                PreviewBytes -= previews[i].Diff.EstimatedBytes;
                previews.RemoveAt(i);
            }
            previews.Insert(0, (key, diff.NewView()));
            PreviewBytes += diff.EstimatedBytes;
            TrimPreviews(budget);
        }
    }

    static long PreviewBudget(long budget) => Math.Min(24L << 20, budget / 8);

    sealed class HoverRead(TabSnapshot tab, PreviewTarget key, long stamp, CancellationTokenSource stop)
    {
        public readonly TabSnapshot Tab = tab;
        public readonly PreviewTarget Key = key;
        public readonly long Stamp = stamp;
        public readonly CancellationTokenSource Stop = stop;
        public Task<PreparedDiff?>? Work;
    }

    HoverRead? hoverRead;

    void StopHover()
    {
        var old = hoverRead;
        hoverRead = null;
        if (old != null)
            _ = old.Stop.CancelAsync();
    }

    void PrepareOnHover(Div row, PreviewTarget key)
    {
        if (key.Delta is { Binary: true } || key.Delta is { } delta && delta.Added + delta.Deleted > 30000)
            return;
        row.OnPointerEnter = e => _ = HoverPreview(key);
        row.OnPointerLeave = e =>
        {
            if (hoverRead?.Key == key)
                StopHover();
        };
    }

    async Task HoverPreview(PreviewTarget key)
    {
        if (ActiveSnapshot is not { } tab || hoverRead?.Key == key)
            return;
        StopHover();
        var stamp = tab.Watch.Version;
        bool Ready() =>
            IsMounted
            && !home
            && busy == ""
            && dialog == null
            && !MenuVisible
            && tabRead == null
            && previewRead == null
            && tabCacheBudget > 0
            && tab == ActiveSnapshot
            && tab.CanPreview(stamp)
            && !Transferring(tab.Source.Root)
            && HostWindow?.WindowState != WindowState.Minimized
            && (
                key.File != null
                    ? InWork && (picked != key.File || stagedSide != key.Index)
                    : page == "history" && detailTab == 1 && ViewedCommit == key.Commit && detailPath != key.Path
            );
        if (!Ready() || tab.FindPreview(key, stamp) != null)
            return;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var item = hoverRead = new HoverRead(tab, key, stamp, stop);
        var ct = stop.Token;
        try
        {
            // Passing the pointer across a list must not start a Git process per row.
            await Task.Delay(90, ct);
            if (hoverRead != item || !Ready())
                return;
            stop.CancelAfter(TimeSpan.FromSeconds(3));
            var reader = tab.Source.LocalReader(key.IgnoreCr);
            var options = DiffSettings;
            item.Work = Task.Run(async () =>
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (key.File != null && !key.Index)
                    {
                        var info = new FileInfo(reader.WorkPath(key.Path));
                        if (!info.Exists || info.Length > 1024 * 1024 || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                            return null;
                    }
                    var text = key.File != null ? await reader.Diff(key.File, key.Index, ct, log: false) : await reader.Patch(key.Commit!, key.Delta, ct);
                    ct.ThrowIfCancellationRequested();
                    if (text.Length > 1024 * 1024)
                        return null;
                    return options.Parse(key.Path, text, ct);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return null;
                }
            });
            var diff = await item.Work;
            if (hoverRead == item && Ready() && diff != null)
                tab.RememberPreview(key, stamp, diff, PreviewBudget(tabCacheBudget));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            if (hoverRead == item)
                hoverRead = null;
        }
    }

    void ReadDiff(PreviewTarget key, Action<PreparedDiff> display, Action starting)
    {
        var tab = ActiveSnapshot;
        var stamp = tab?.Watch.Version ?? -1;
        var options = DiffSettings;
        if (tab?.FindPreview(key, stamp) is { } cached)
        {
            CancelTabNavigation();
            CancelPreview();
            performance.Skipped++;
            display(cached.NewView());
            Invalidate();
            return;
        }
        // Claim the in-flight local read before ReadView cancels any other hover.
        // If a partial clone needs an object, retry normally only after a click.
        Task<PreparedDiff?>? shared = null;
        if (hoverRead is { Work: not null } pending && pending.Tab == tab && pending.Key == key && pending.Stamp == stamp)
        {
            shared = pending.Work;
            hoverRead = null;
            performance.Shared++;
        }
        ReadView(
            async (source, ct) =>
            {
                if (shared != null && await shared.WaitAsync(ct) is { } warm && tab!.Watch.Version == stamp)
                    return warm;
                var text = await key.Read(source, ct);
                return options.Parse(key.Path, text, ct);
            },
            result =>
            {
                tab?.RememberPreview(key, stamp, result, PreviewBudget(tabCacheBudget));
                display(result);
            },
            starting
        );
    }
}
