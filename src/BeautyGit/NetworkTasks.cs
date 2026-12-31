namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class Transfer(string path, string label, CancellationTokenSource stop)
    {
        public readonly string Path = path,
            Label = label;
        public readonly CancellationTokenSource Stop = stop;
        public bool FromCommit { get; init; }
        public Task Completion = Task.CompletedTask;
        public ExecutionTrace? Trace;
        public string Status = "等待中";
        public string? Details;
        public bool Running = true,
            Failed,
            Warning,
            Cancelled;
        public Action? Retry,
            Review;
    }

    readonly List<Transfer> transfers = [];
    readonly SemaphoreSlim networkSlots = new(3);

    bool Transferring(string path) => transfers.Any(t => t.Running && Projects.Paths.Equals(path, t.Path));

    void StartTransfer(string path, string label, Func<Transfer, CancellationToken, Task<string>> execute, bool batch = false, bool fetchOnly = false, bool fromCommit = false)
    {
        if (IsActiveTab(path) && !fetchOnly && AwaitingReferences())
            return;
        if (Transferring(path))
        {
            if (!batch)
                Notify(ToastKind.Info, "此仓库正在同步", path: path);
            return;
        }
        if (IsActiveTab(path) && remoteFetch != null)
            _ = remoteFetch.CancelAsync();
        var job = new Transfer(path, label, CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) { FromCommit = fromCommit };
        transfers.RemoveAll(t => !t.Running && Projects.Paths.Equals(t.Path, path));
        transfers.Insert(0, job);
        // Keep completed results available even after their toast has gone.
        foreach (var old in transfers.Where(t => !t.Running).Skip(80).ToArray())
            transfers.Remove(old);
        Invalidate();
        job.Completion = RunTransfer(job, execute, batch, fetchOnly);
    }

    async Task RunTransfer(Transfer job, Func<Transfer, CancellationToken, Task<string>> execute, bool batch, bool fetchOnly)
    {
        var path = job.Path;
        var ct = job.Stop.Token;
        try
        {
            await networkSlots.WaitAsync(ct);
            try
            {
                job.Stop.CancelAfter(TimeSpan.FromMinutes(5));
                using var trace = job.Trace = TraceTask();
                job.Status = "正在" + job.Label;
                Invalidate();
                job.Status = await execute(job, ct);
            }
            finally
            {
                networkSlots.Release();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            job.Failed = true;
            job.Cancelled = ex is OperationCanceledException && job.Status == "正在取消";
            job.Status = ex switch
            {
                OperationCanceledException when job.FromCommit => job.Cancelled ? "本地提交已成功，推送已取消，请核对远程状态" : "本地提交已成功，推送超时，请核对远程状态",
                OperationCanceledException => job.Cancelled ? "已取消，请核对仓库状态" : "操作超时，请核对仓库状态",
                _ when job.FromCommit => "本地提交已成功，推送未完成。" + ex.Message,
                _ => ex.Message,
            };
            job.Retry = () => StartTransfer(path, job.Label, execute, fetchOnly: fetchOnly, fromCommit: job.FromCommit);
        }
        finally
        {
            job.Running = false;
            job.Stop.Dispose();
        }
        if (!IsMounted || lifetime.IsCancellationRequested)
            return;
        var tab = snapshots.FirstOrDefault(t => Projects.Paths.Equals(t.Source.Root, path));
        // A fetch that moved no refs needs no new snapshot. Pull, push with
        // upstream changes and uncertain operations still get a full check.
        if (tab != null && (!fetchOnly || !tab.Watch.CoversRepository))
            tab.MarkNetworkChange();
        if (IsActiveTab(path))
            checkWorkspace = checkWorkspace || tab == null || tab.NetworkChanged || tab.Watch.Version != tab.FileVersion;
        else if (tab == null && prefs.Recent.Contains(path, Projects.Paths))
            _ = Scan(path);
        if (!batch)
        {
            if (job.Cancelled)
                Notify(ToastKind.Info, job.Status, path: path);
            else if (job.Failed)
                NotifyError(job.Status, path);
            else
                Notify(job.Warning ? ToastKind.Warning : ToastKind.Success, job.Status, job.Details, path);
        }

        if (job.Review != null && IsActiveTab(path) && dialog == null && busy == "" && tabRead == null && !MenuVisible)
            ReviewJob(job);
        Invalidate();
    }

    void ReviewJob(Transfer job)
    {
        if (!IsActiveTab(job.Path))
        {
            Dismiss();
            SelectTab(job.Path);
            return;
        }
        var review = job.Review;
        job.Review = null;
        review?.Invoke();
    }

    Node? TransferStatus()
    {
        var job = transfers.FirstOrDefault(t => t.Running && t.Trace != null && IsActiveTab(t.Path))
            ?? transfers.FirstOrDefault(t => t.Running && t.Trace != null)
            ?? transfers.FirstOrDefault(t => t.Running);
        if (job == null)
        {
            if (transfers.Any(t => t.Review != null))
                return Hit("line openTransfers", ShowTransfers, Icon(L.CircleAlert, 14, "scopeWarning"), T("推送待处理", "tiny scopeWarning"));
            return remoteFetch is { IsCancellationRequested: false } ? TaskStatus(fetchTrace, "正在获取") : null;
        }

        var count = transfers.Count(t => t.Running);
        var current = job.Trace?.Current ?? ("", "");
        var text = job.Stop.IsCancellationRequested ? job.Status : CommandCaption(current, job.Status);
        if (count > 1 || !IsActiveTab(job.Path))
            text = Shorten(projects.DisplayName(job.Path), NarrowWindow ? 12 : 20) + " · " + text;
        if (count > 1)
            text = $"{count} 个仓库 · " + text;

        var button = Hit("line openTransfers", ShowTransfers, ProgressCaption(text));
        button.AriaLabel = text + "，查看同步记录";
        return Hint(job.Trace?.Details is { Length: > 0 } command ? command : "查看同步记录", button);
    }

    Func<Node>? retryTransferDialog;

    void ShowTransfers()
    {
        Node Row(Transfer item)
        {
            void Retry()
            {
                Show(
                    "重试" + item.Label,
                    () => Box("form", T(item.Path, "small wrap"), T("请先核对仓库状态，已完成的远程操作无法通过取消撤回。", "small wrap")),
                    "重试",
                    () =>
                    {
                        onDismiss = null;
                        Dismiss();
                        item.Retry?.Invoke();
                        return Task.CompletedTask;
                    },
                    returnTo: ShowTransfers
                );
                retryTransferDialog = dialog;
            }
            return Box(
                "line transferRow",
                Icon(
                    item.Running ? L.LoaderCircle
                        : item.Cancelled ? L.CircleX
                        : item.Failed || item.Warning ? L.CircleAlert
                        : L.CircleCheck,
                    16,
                    item.Running ? "actionRing accent"
                        : item.Cancelled ? "muted"
                        : item.Failed ? "error"
                        : "accent"
                ),
                Box(
                    "column grow",
                    Hint(item.Path, T(projects.DisplayName(item.Path) + "  ·  " + item.Label, "small strong")),
                    T(Shorten(item.Status, 160), "tiny wrap " + (item.Failed && !item.Cancelled ? "error" : "muted")),
                    item.Trace is { Revision: > 0 } trace ? TraceLines(trace) : null
                ),
                item.Running
                        ? Btn(
                            "取消",
                            () =>
                            {
                                if (item.Running)
                                {
                                    item.Status = "正在取消";
                                    _ = item.Stop.CancelAsync();
                                    Invalidate();
                                }
                            },
                            null,
                            "flat stopTransfer"
                        )
                    : item.Review != null ? Btn(IsActiveTab(item.Path) ? "处理" : "打开仓库", () => ReviewJob(item), null, "flat accent")
                    : item.Retry != null ? Btn("重试", Retry, null, "flat accent retryTransfer")
                    : null
            );
        }
        Show("同步记录", () => ListBox("column scroll refLogRows", transfers.Select(Row)));
    }

    void NetworkOperation(string label, string description, Func<Repository, CancellationToken, Task> action) =>
        Show(label, () => Box("form", T(description, "wrap")), label, () => QueueNetwork(label, action));

    Task QueueNetwork(string label, Func<Repository, CancellationToken, Task> action)
    {
        var source = repo!;
        StartTransfer(source.Root, label, async (_, ct) =>
        {
            await action(source, ct);
            return label + "完成";
        });
        return Task.CompletedTask;
    }

    void FetchJob(string path, string? remote = null, bool batch = false)
    {
        var prune = prefs.Sync.Prune;
        var current = IsActiveTab(path) ? repo : null;
        StartTransfer(
            path,
            "获取",
            async (_, ct) =>
            {
                var source = current ?? await Repository.Open(path, ct);
                if (!Projects.Paths.Equals(source.Root, path))
                    throw new InvalidOperationException("仓库路径已经变化。");
                if (!IsActiveTab(path) && current == null)
                    source.CommandLogged += RecordCommand;
                await source.FetchRemote(remote, ct, prune);
                return "获取完成";
            },
            batch,
            fetchOnly: true
        );
    }

    void FetchProject(ProjectGroup group)
    {
        var members = group.Members.Distinct(Projects.Paths).Where(p => !Transferring(p)).ToArray();
        foreach (var path in members)
            FetchJob(path, batch: true);
        if (members.Length > 0)
            _ = ReportBatch(group.Name, transfers.Take(members.Length).ToArray());
    }

    async Task ReportBatch(string name, Transfer[] batch)
    {
        await Task.WhenAll(batch.Select(t => t.Completion));
        if (!IsMounted || lifetime.IsCancellationRequested)
            return;
        int failed = batch.Count(t => t.Failed && !t.Cancelled),
            cancelled = batch.Count(t => t.Cancelled);
        var result = $"{name} · 获取成功 {batch.Length - failed - cancelled} 个";
        if (failed > 0)
            result += $"，失败 {failed} 个";
        if (cancelled > 0)
            result += $"，已取消 {cancelled} 个";
        Notify(failed == 0 ? ToastKind.Info : ToastKind.Warning, result, path: "");
    }

    void CloneJob(string url, string destination)
    {
        StartTransfer(destination, "克隆", async (job, ct) =>
        {
            var clone = await Repository.Clone(url, destination, ct);
            if (!IsMounted)
                return "克隆完成";
            projects.Register(clone.Root);
            if (!tabs.Contains(clone.Root, Projects.Paths))
                tabs.Add(clone.Root);
            SaveSoon();
            if (home && dialog == null && tabRead == null)
                SelectTab(clone.Root);
            else
                _ = PreloadTabs();
            return "克隆完成";
        });
    }
}
