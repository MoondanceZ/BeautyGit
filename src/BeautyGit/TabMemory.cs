namespace BeautyGit;

public sealed partial class MainPage
{
    long nextMemorySample,
        tabCacheBudget;

    void BalanceTabCache(bool changed = false)
    {
        if (snapshots.Count == 0)
            return;
        long now = Environment.TickCount64;
        if (now >= nextMemorySample)
        {
            tabCacheBudget = TabCacheBudget.Current();
            nextMemorySample = now + 5000;
        }
        else if (!changed)
            return;
        TrimTabCache(tabCacheBudget);
    }

    // Snapshots are ordered by last activation, most recent first. Never
    // discard a bookmark, base Git state or a watcher to meet this budget.
    void TrimTabCache(long budget)
    {
        long perTab = PreviewBudget(budget);
        var active = ActiveSnapshot;
        active?.TrimPreviews(perTab);
        long remaining = budget - (active?.PreviewBytes ?? 0);
        foreach (var tab in snapshots)
        {
            string path = tab.Source.Root;
            if (IsActiveTab(path))
                continue;
            if (Projects.Paths.Equals(path, openingTab))
            {
                tab.TrimPreviews(perTab);
                continue;
            }
            tabViews.TryGetValue(path, out var view);
            long size =
                tab.DetailBytes
                + 1024L * tab.Searches.Sum(x => x.Rows.Length)
                + 160L * (tab.FirstGraph?.Rows.Length ?? 0)
                + (view?.Content?.EstimatedBytes(tab) ?? 0)
                + (tab.WarmPatch?.Prepared.EstimatedBytes ?? 0);
            tab.TrimPreviews(Math.Min(perTab, remaining - size));
            if (size <= remaining)
            {
                remaining -= size + tab.PreviewBytes;
                continue;
            }
            // An individual preview larger than the entire budget should
            // not displace every other tab. Otherwise evict the oldest tail.
            if (size <= budget)
                remaining = 0;
            tab.ReleaseDetails();
            if (view != null)
                view.Content = null;
        }
    }

    // Estimate once per saved view. Count UTF-16 text, arrays and common
    // per-row costs without walking the UI tree or allocating a copy.
    static long EstimateTabContent(TabContent view, TabSnapshot tab)
    {
        static long Text(string? text) => 2L * (text?.Length ?? 0);
        static long Strings(string[]? lines)
        {
            long bytes = 0;
            if (lines != null)
                foreach (var line in lines)
                    bytes += 32 + Text(line);
            return bytes;
        }

        long bytes = 1024 + Strings(view.Paths) + Text(view.Preview) + Text(view.Patch);
        if (view.Rows is { } rows && rows != tab.State.History)
            foreach (var row in rows)
                bytes += 360 + Text(row.Subject) + Text(row.Author) + Text(row.Mail) + Text(row.Decorations) + Strings(row.Parents);
        if (view.Graph is { } graph)
        {
            bytes += 80L * graph.Hues.Count;
            foreach (var row in graph.Rows)
                bytes += 72 + 12L * row.Edges.Length;
        }
        if (view.Detail is { } detail && !tab.HasDetail(detail))
            bytes += RecentDetails.Estimate(detail);
        long Browser(PreviewBrowser? browser) => browser?.Files is { } files ? RecentDetails.Estimate(files.Detail) + Text(browser.Patch) : 0;
        bytes += Browser(view.Pair) + Browser(view.Stash);
        if (view.Diff is not { } diff)
            return bytes;

        // The raw patch often shares its string with the selected preview.
        // Hunk and line slices share that text. Budget for each line being
        // rendered once, without materializing any strings to measure them.
        if (
            !ReferenceEquals(diff.Source, view.Patch)
            && !ReferenceEquals(diff.Source, view.Preview)
            && !ReferenceEquals(diff.Source, view.Pair?.Patch)
            && !ReferenceEquals(diff.Source, view.Stash?.Patch)
        )
            bytes += Text(diff.Source);
        if (diff.Original is { } patch)
        {
            bytes += 24L * patch.Changes.Length + Text(diff.Source);
            foreach (var hunk in patch.Hunks)
                bytes += 112L + 104L * hunk.Lines.Length;
        }
        if (diff.IgnoreSpace && diff.Patch is { } filtered)
            bytes += 24L * filtered.Changes.Length + filtered.Hunks.Sum(h => 96L + 88L * h.Lines.Length);
        bytes += Strings(diff.Full?.Lines) + 12L * diff.Hits.Capacity;
        if (diff.Layout is { } layout)
            bytes += 32L * layout.Rows.Capacity + 8L * layout.Top.Length + 80L * layout.Replacements.Count;
        return bytes;
    }
}
