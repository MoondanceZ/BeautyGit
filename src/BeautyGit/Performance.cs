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
            performance.Record("更新提交图索引", start);
            Notify(ToastKind.Success, "提交图索引已更新", path: source.Root);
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
                "更新提交图索引",
                () =>
                    Box(
                        "form",
                        T(projects.DisplayName(source.Root), "strong wrap"),
                        T("Git 将在本地生成或更新 commit-graph，加速历史翻页和分支定位。工作区、暂存区和提交内容保持不变。", "wrap"),
                        T("索引在后台生成，期间可以继续切换标签。", "small muted")
                    ),
                "更新索引",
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
            Box("column grow", T("提交图索引", "strong"), T("加速当前仓库的历史翻页和分支定位", "small muted")),
            indexingRoot == null
                ? Btn("更新索引", Confirm, L.RefreshCw, "outline graphUpdate")
                : Box("line btn blockedAction", Icon(L.LoaderCircle, 14, "actionRing"), T(Projects.Paths.Equals(indexingRoot, source.Root) ? "正在更新索引" : "其他仓库正在更新"))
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
                Stat("标签缓存命中", Ratio(stats.Hits, stats.Misses)),
                Stat("提交详情命中", Ratio(stats.DetailHits, stats.DetailMisses)),
                Stat("合并读取", stats.Shared.ToString()),
                Stat("跳过差异读取", stats.Skipped.ToString())
            ),
            Box("column listGroup logTable", Row("操作", "次数", "中位数", "P95", "≥ 100 ms", "最慢", true), ListBox("column scroll logList", stats.Samples.Select(Sample))),
            CommitGraphAction()
        );
    }
}
