using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    // Only the UI context records completed reads/layouts. Retain no path,
    // command arguments or file content, and never write measurements to disk.
    sealed class PerformanceLog
    {
        public int Hits,
            Misses,
            Shared,
            Skipped,
            DetailHits,
            DetailMisses;
        public readonly Dictionary<string, Queue<double>> Samples = [];

        public void Record(string operation, long start)
        {
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (!Samples.TryGetValue(operation, out var times))
                Samples[operation] = times = new();
            if (times.Count >= 100)
                times.Dequeue();
            times.Enqueue(ms);
        }
    }

    readonly PerformanceLog performance = new();
    long lastInput = Environment.TickCount64;
    bool Idle => Environment.TickCount64 - lastInput >= 60000;

    // Startup settings, styles and the first Git reads leave committed pages behind.
    // Compact at most once, only for a small heap after the initial view has settled.
    async Task ReleaseStartupMemory(CancellationToken ct)
    {
        const int mib = 1024 * 1024;
        try
        {
            for (var attempt = 0; attempt < 10; attempt++)
            {
                await Task.Delay(1500, ct);
                if (restoringSession || busy != "" || tabRead != null || panelDrag != null || Environment.TickCount64 - lastInput < 1200)
                    continue;
                var used = GC.GetTotalMemory(false);
                if (used < 48 * mib && GC.GetGCMemoryInfo().TotalCommittedBytes - used >= 6 * mib)
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                return;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    string? indexingRoot;

    async Task UpdateCommitGraph(Repository source)
    {
        var start = Stopwatch.GetTimestamp();
        indexingRoot = source.Root;
        try
        {
            await Task.Run(() => source.WriteCommitGraph(lifetime.Token), lifetime.Token);
            if (!IsMounted)
                return;
            performance.Record(Strings.UpdateCommitGraph, start);
            Notify(ToastKind.Success, Strings.CommitGraphUpdated, path: source.Root);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (IsMounted)
                NotifyError(ex.Message, source.Root);
        }
        finally
        {
            indexingRoot = null;
            if (IsMounted)
                Invalidate();
        }
    }

    Node? CommitGraphAction()
    {
        if (home || repo is not { } source || data?.Head == null)
            return null;
        void Confirm() =>
            Show(
                Strings.UpdateCommitGraph,
                () =>
                    Box(
                        "form",
                        T(projects.DisplayName(source.Root), "strong wrap"),
                        T(Strings.GitWillUpdateTheLocalCommitGraph, "wrap"),
                        T(Strings.YouCanSwitchTabsDuringTheUpdate, "small muted")
                    ),
                Strings.UpdateIndex,
                () =>
                {
                    if (indexingRoot == null)
                        _ = UpdateCommitGraph(source);
                    return Task.CompletedTask;
                },
                returnTo: () => ShowCommandLog(true)
            );
        return Box(
            "line",
            Box("column grow", T(Strings.CommitGraph, "strong"), T(Strings.SpeedUpHistoryAndBranchNavigation, "small muted")),
            indexingRoot == null
                ? Btn(Strings.UpdateIndex, Confirm, L.RefreshCw, "outline graphUpdate")
                : Box(
                    "line btn blockedAction",
                    Icon(L.LoaderCircle, 14, "actionRing"),
                    T(Projects.Paths.Equals(indexingRoot, source.Root) ? Strings.UpdatingIndex : Strings.AnotherRepositoryIsUpdating)
                )
        );
    }

    Node PerformancePanel()
    {
        static string Ratio(int hits, int misses) => hits + misses == 0 ? "—" : $"{100d * hits / (hits + misses):0}%";
        Node Stat(string title, string value) => Box("line grow", T(title, "muted small"), T(value, "strong mono"));
        Node Row(string name, string count, string median, string p95, string slow, string max, bool heading = false) =>
            Box(
                "line logLine " + (heading ? "logHeading" : "logEntry perfRow"),
                T(name, "grow"),
                T(count, "perfCell"),
                T(median, "perfCell"),
                T(p95, "perfCell"),
                T(slow, "perfCell" + (!heading && slow != "0" ? " perfSlow" : "")),
                T(max, "perfCell")
            );
        Node Sample(KeyValuePair<string, Queue<double>> pair)
        {
            var ordered = pair.Value.Order().ToArray();
            string Ms(double value) => $"{value:0.#} ms";
            return Row(
                pair.Key,
                ordered.Length.ToString(),
                Ms((ordered[(ordered.Length - 1) / 2] + ordered[ordered.Length / 2]) / 2),
                Ms(ordered[(int)Math.Ceiling(.95 * ordered.Length) - 1]),
                ordered.Count(n => n >= 100).ToString(),
                Ms(ordered[^1])
            );
        }
        var stats = performance;
        return Box(
            "column listGroup logContent",
            Box(
                "line logToolbar",
                Stat(Strings.TabCacheHits, Ratio(stats.Hits, stats.Misses)),
                Stat(Strings.DetailCacheHits, Ratio(stats.DetailHits, stats.DetailMisses)),
                Stat(Strings.CoalescedReads, stats.Shared.ToString()),
                Stat(Strings.SkippedDiffReads, stats.Skipped.ToString())
            ),
            Box(
                "column listGroup logTable",
                Row(Strings.Operation, Strings.Count, Strings.Median, "P95", "≥ 100 ms", Strings.Slowest, true),
                ListBox("column scroll logList", stats.Samples.Select(Sample))
            ),
            CommitGraphAction()
        );
    }
}
