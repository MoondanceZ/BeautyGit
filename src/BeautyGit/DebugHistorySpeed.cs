#if DEBUG
using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckHistorySpeed(string output, Func<Element, IEnumerable<Element>> walk)
    {
        string phase = Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_HISTORY_SPEED")!;
        string report = Path.Combine(output, phase + ".log");
        File.WriteAllText(report, "");
        void Report(string s) => File.AppendAllText(report, s + "\n");
        Element FindRow(int index) => walk(Root!.RootElement).First(el => el.Classes.Contains("commitRow") && el.AriaLabel == data!.History[index].Id);
        async Task Frame()
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Root!.RequestAfterLayout(() => tcs.TrySetResult());
            Invalidate();
            await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        async Task Ready()
        {
            if (singleRequest == null && busy == "")
                return;
            for (int i = 0; i < 3000 && (singleRequest != null || busy != ""); i++)
                await Task.Delay(2);
            await Frame();
        }
        void Verify(int index)
        {
            if (
                selected != index
                || details?.Body != "Revision body " + (149 - index)
                || details.Files.Length != (index == 10 ? 1200 : 10)
                || !details.Files.All(f => f.Path.StartsWith($"src/{149 - index}/"))
                || error != null
                || !FindRow(index).Classes.Contains("activeRev")
            )
                throw new Exception($"Expected {index}, got {selected} {details?.Body} {error}");
        }
        await Ready();
        async Task Series(string name, int[] rows)
        {
            List<long> samples = [];
            int collapsed = 0;
            foreach (int n in rows)
            {
                var hit = FindRow(n);
                var time = Stopwatch.StartNew();
                Root!.Input.DispatchClick(hit);
                await Frame();
                if (!walk(Root.RootElement).Any(e => e.Classes.Contains("inspector")))
                    collapsed++;
                await Ready();
                samples.Add(time.ElapsedMilliseconds);
                Verify(n);
                await Task.Delay(210);
            }
            Report($"{name} ms {string.Join(' ', samples)}");
            samples.Sort();
            Report($"{name} median {(samples[(samples.Count - 1) / 2] + samples[samples.Count / 2]) / 2.0}ms, collapsed {collapsed}");
        }
        await Series("First", [1, 2, 3, 4, 5, 6, 7, 8]);
        await Series("Revisit", [4, 1, 8, 3, 6, 2, 7, 5]);
        await Series("Large", [10, 5, 10, 6]);
        var timer = Stopwatch.StartNew();
        foreach (int n in new[] { 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23 })
        {
            Root!.Input.DispatchClick(FindRow(n));
            await Task.Delay(12);
        }
        await Ready();
        await Frame();
        Report("Burst ms " + timer.ElapsedMilliseconds);
        await Task.Delay(350);
        Verify(23);
        Report("Final selection correct");
        if (phase != "after")
            return;

        var rows = data!.History;
        StopWarmup();
        if (CurrentDetails?.Has(rows[42].Id) != false)
            throw new Exception("Expected a cache miss");
        timer.Restart();
        Root!.Input.DispatchClick(FindRow(42));
        await Frame();
        long feedback = timer.ElapsedMilliseconds;
        Element Find(string style) => walk(Root.RootElement).First(e => e.Classes.Contains(style));
        if (selected != 42 || !FindRow(42).Classes.Contains("activeRev") || Find("commitSubject").BoundingRect.Height <= 0 || Find("inspector").BoundingRect.Height <= 0)
            throw new Exception("No immediate selection feedback");
        await Ready();
        Verify(42);
        Report($"Uncached selection {feedback}ms, details {timer.ElapsedMilliseconds}ms");

        PickCommit(rows[43].Id, KeyModifiers.Control);
        for (int i = 0; i < 300 && revisionBrowser?.Files == null; i++)
            await Task.Delay(20);
        if (revisionBrowser?.Files?.Pair is not { } pair || pair.Left.Id != rows[43].Id || pair.Right.Id != rows[42].Id)
            throw new Exception("Expected a two-commit comparison");
        PickCommit(rows[46].Id, KeyModifiers.Shift);
        if (selectedCommits.Count != 4)
            throw new Exception("Incorrect Shift range");
        ClearInspector();
        historyFilter = "revision 14";
        if (VisibleHistory(rows).Count != 10)
            throw new Exception("Search did not update the visible list");
        PickCommit(rows[0].Id, KeyModifiers.None, 0);
        PickCommit(rows[5].Id, KeyModifiers.Shift);
        if (selectedCommits.Count != 6 || SelectedRows().Any(r => !r.Subject.Contains(historyFilter)))
            throw new Exception("Filtered range selection");
        ClearInspector();
        historyFilter = "";
        Report("Comparison, range and search correct");

        PickCommit(rows[10].Id, KeyModifiers.None, 10);
        await Frame();
        await Ready();
        Verify(10);
        var files = Find("deltaFiles");
        var scroll = files.ScrollController ?? files.GetScrollContainer();
        if (scroll == null || scroll.MaxOffset.Y <= 0)
            throw new Exception("Missing file scroller");
        int initial = changeLimit;
        scroll.JumpTo(0, scroll.MaxOffset.Y);
        for (int i = 0; i < 60 && changeLimit == initial; i++)
            await Task.Delay(20);
        if (changeLimit <= initial)
            throw new Exception("Large change did not load more files");
        Root.Input.DispatchClick(Find("parentLink"));
        await Frame();
        await Ready();
        Verify(11);
        ClearInspector();
        page = "work";
        await Frame();
        ShowHistory();
        await Frame();
        await Ready();
        Verify(0);
        Report("Large change, parent and workspace navigation correct");

        NavigateBranch(data.Branch);
        Root.Input.DispatchClick(FindRow(4));
        await Frame();
        await Ready();
        for (int i = 0; i < 120 && branchLookup != null; i++)
            await Task.Delay(20);
        if (branchLookup != null)
            throw new Exception("Stale branch lookup");
        await Frame();
        Verify(4);
        Report("Click supersedes pending branch navigation");
    }
}
#endif
