namespace BeautyGit;

public sealed partial class MainPage
{
    // Each repository snapshot owns its cache. Refresh, eviction and closing a tab
    // drop it, including results affected by shallow history or replace refs.
    sealed class RecentDetails
    {
        const int MaxCount = 48,
            MaxSize = 2 * 1024 * 1024;

        sealed record Entry(string Id, CommitDetail Detail, long Size);

        readonly LinkedList<Entry> recent = [];
        readonly Dictionary<string, LinkedListNode<Entry>> entries = [];
        long total;
        public long EstimatedBytes => total;

        public bool Has(string id) => entries.ContainsKey(id);

        public bool Contains(CommitDetail detail) => recent.Any(e => ReferenceEquals(e.Detail, detail));

        public CommitDetail? Get(string id)
        {
            if (!entries.TryGetValue(id, out var node))
                return null;
            recent.Remove(node);
            recent.AddFirst(node);
            return node.Value.Detail;
        }

        public static long Estimate(CommitDetail detail, long limit = long.MaxValue)
        {
            var size = 256L + 2L * detail.Body.Length;
            foreach (var file in detail.Files)
            {
                size += 112L + 2L * (file.Path.Length + (file.Previous?.Length ?? 0));
                if (size > limit)
                    break;
            }
            return size;
        }

        public void Add(string id, CommitDetail detail)
        {
            if (entries.ContainsKey(id))
                return;
            var size = Estimate(detail, MaxSize);
            if (size > MaxSize)
                return;
            while (entries.Count >= MaxCount || total + size > MaxSize)
            {
                var old = recent.Last!.Value;
                recent.RemoveLast();
                entries.Remove(old.Id);
                total -= old.Size;
            }
            entries.Add(id, recent.AddFirst(new Entry(id, detail, size)));
            total += size;
        }
    }

    RecentDetails? CurrentDetails => ActiveSnapshot?.Details;
    CancellationTokenSource? detailWarmup;

    async Task<CommitDetail> ReadDetail(Repository source, string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cache = source == repo ? CurrentDetails : null;
        if (cache?.Get(id) is { } hit)
        {
            performance.DetailHits++;
            return hit;
        }
        performance.DetailMisses++;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var detail = await Task.Run(() => source.Detail(id, ct), ct);
        ct.ThrowIfCancellationRequested();
        performance.Record(Strings.LoadingCommitDetails, start);
        cache?.Add(id, detail);
        return detail;
    }

    void StopWarmup()
    {
        var pending = detailWarmup;
        detailWarmup = null;
        if (pending != null)
            _ = pending.CancelAsync();
    }

    async Task WarmNeighbors(string id)
    {
        if (repo is not { } source || CurrentDetails is not { } cache || home || page != "history")
            return;
        StopWarmup();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        detailWarmup = request;
        var ct = request.Token;
        try
        {
            await Task.Delay(120, ct);
            if (
                home
                || HostWindow?.WindowState == WindowState.Minimized
                || page != "history"
                || busy != ""
                || dialog != null
                || MenuVisible
                || singleRequest != null
                || cache != CurrentDetails
                || selected < 0
                || ViewedCommit != id
                || selectedCommits.Count != 0
                || !string.IsNullOrWhiteSpace(historyFilter)
            )
                return;
            var rows = HistoryRows;
            string? Missing(int offset)
            {
                var i = selected + offset;
                if (i < 0 || i >= rows.Length || cache.Has(rows[i].Id))
                    return null;
                return rows[i].Id;
            }
            if (Missing(1) == null && Missing(-1) == null && Missing(2) == null)
                return;
            var ids = new[] { 1, -1, 2, -2, 3, 4, 5, 6 }.Select(Missing).OfType<string>().Take(6).ToArray();
            request.CancelAfter(TimeSpan.FromSeconds(3));
            var batch = await Task.Run(() => source.NeighborDetails(ids, ct), ct);
            if (ct.IsCancellationRequested || cache != CurrentDetails)
                return;
            foreach (var (hash, detail) in batch)
                if (detail.Files.Length <= 1500 && detail.Body.Length <= 64000)
                    cache.Add(hash, detail);
        }
        // Speculative reads must never block navigation or show an error. A direct
        // click still requests the full commit independently and reports failures.
        catch (Exception ex)
            when (ex
                    is OperationCanceledException
                        or IOException
                        or InvalidDataException
                        or UnauthorizedAccessException
                        or InvalidOperationException
                        or TimeoutException
                        or FormatException
                        or OverflowException
                        or KeyNotFoundException
                        or System.ComponentModel.Win32Exception
            ) { }
        finally
        {
            if (detailWarmup == request)
                detailWarmup = null;
        }
    }
}
