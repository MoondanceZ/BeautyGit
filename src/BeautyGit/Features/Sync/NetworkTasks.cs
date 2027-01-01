namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class Transfer(string path, string label, CancellationTokenSource stop)
    {
        public readonly string Path = path;
        public string Label = label;
        public string? CommonDirectory;
        public bool Cancellable = true,
            Generating,
            Quiet;
        public Repository.DiscardUndo? Undo;
        public readonly CancellationTokenSource Stop = stop;
        public readonly DateTime Started = DateTime.Now;
        public SubmitAction? Submitting;
        public bool FromCommit,
            DraftEdited;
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

    Transfer? RunningTransfer(string path) => transfers.FirstOrDefault(t => t.Running && Projects.Paths.Equals(path, t.Path));

    bool Transferring(string path) => RunningTransfer(path) != null;

    string? CommonDirectory(string path) =>
        Projects.Paths.Equals(repo?.Root, path) ? repo!.CommonDirectory : snapshots.Find(t => Projects.Paths.Equals(t.Source.Root, path))?.Source.CommonDirectory;

    bool WriteBlocked(string path)
    {
        if (removingWorktrees.Contains(path))
            return true;
        var common = CommonDirectory(path);
        return transfers.Any(t => t.Running && (Projects.Paths.Equals(t.Path, path) || common != null && Projects.Paths.Equals(common, t.CommonDirectory)));
    }

    void StartTransfer(string path, string label, Func<Transfer, CancellationToken, Task<string>> execute, bool batch = false, bool fetchOnly = false, bool fromCommit = false)
    {
        if (IsActiveTab(path) && !fetchOnly && AwaitingReferences())
            return;
        var job = BeginTransfer(path, label, batch);
        if (job == null)
            return;
        job.FromCommit = fromCommit;
        job.Completion = RunTransfer(job, execute, batch, fetchOnly);
    }

    Transfer? BeginTransfer(string path, string label, bool batch = false)
    {
        if (WriteBlocked(path))
        {
            if (!batch)
                Notify(ToastKind.Info, "此仓库或关联工作树正在执行任务", path: path);
            return null;
        }
        var job = new Transfer(path, label, CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) { CommonDirectory = CommonDirectory(path) };
        transfers.RemoveAll(t => !t.Running && Projects.Paths.Equals(t.Path, path));
        transfers.Insert(0, job);
        // Keep completed results available even after their toast has gone.
        foreach (var old in transfers.Where(t => !t.Running).Skip(80).ToArray())
            transfers.Remove(old);
        Invalidate();
        return job;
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
        FinishTransfer(job, batch, fetchOnly);
    }

    void FinishTransfer(Transfer job, bool batch = false, bool fetchOnly = false, bool refreshed = false)
    {
        var path = job.Path;
        job.Running = false;
        job.Stop.Dispose();
        if (!IsMounted || lifetime.IsCancellationRequested)
            return;
        var tab = snapshots.FirstOrDefault(t => Projects.Paths.Equals(t.Source.Root, path));
        // A fetch that moved no refs needs no new snapshot. Pull, push with
        // upstream changes and uncertain operations still get a full check.
        if (!refreshed && tab != null && (!fetchOnly || !tab.Watch.CoversRepository))
            tab.MarkNetworkChange();
        if (IsActiveTab(path))
            checkWorkspace = checkWorkspace || tab == null || tab.NetworkChanged || tab.Watch.Version != tab.FileVersion;
        else if (tab == null && prefs.Recent.Contains(path, Projects.Paths))
            _ = Scan(path);
        if (!batch && (!job.Quiet || job.Failed || job.Warning))
        {
            if (job.Cancelled)
                Notify(ToastKind.Info, job.Status, path: path);
            else if (job.Failed)
                NotifyError(job.Status, path);
            else
                Notify(job.Warning ? ToastKind.Warning : ToastKind.Success, job.Status, job.Details, path, job.Undo);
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
                return Hit("line openTransfers", ShowTransfers, Icon(L.CircleAlert, 14, "scopeWarning"), T("任务待处理", "tiny scopeWarning"));
            return null;
        }

        if ((job.Generating || !job.Cancellable) && IsActiveTab(job.Path))
            return TaskStatus(job.Trace, job.Status);
        var count = transfers.Count(t => t.Running);
        var current = job.Trace?.Current ?? ("", "");
        var text = job.Stop.IsCancellationRequested ? job.Status : CommandCaption(current, job.Status);
        if (count > 1 || !IsActiveTab(job.Path))
            text = Shorten(projects.DisplayName(job.Path), NarrowWindow ? 12 : 20) + " · " + text;
        if (count > 1)
            text = $"{count} 个仓库 · " + text;

        var button = Hit("line openTransfers", ShowTransfers, ProgressCaption(text));
        button.AriaLabel = text + "，查看仓库任务";
        return Hint(job.Trace?.Details is { Length: > 0 } command ? command : "查看仓库任务", button);
    }

    Func<Node>? retryTransferDialog;

    static string TransferHint(Transfer item)
    {
        if (item.Running)
            return item.Status == "正在取消" ? "" : item.Trace?.Current.Progress ?? "";
        if (!item.Failed)
            return item.Status == item.Label + "完成" || item.Status == item.Label + "成功" ? "" : item.Status;
        if (item.Cancelled)
            return item.FromCommit ? "本地提交已成功，请核对远程状态。" : "请核对仓库状态。";

        bool Has(string text) => item.Status.Contains(text, StringComparison.OrdinalIgnoreCase);
        var reason =
            Has("操作超时") || Has("推送超时") || Has("timed out") ? "操作超时，请核对仓库状态后重试。"
            : Has("Authentication failed") || Has("Permission denied (publickey)") ? "身份验证失败，请检查登录凭据或 SSH 密钥。"
            : Has("does not appear to be a git repository") || Has("repository not found") || Has("could not read from remote repository")
                ? "无法访问远程仓库，请检查仓库地址和访问权限。"
            : Has("could not resolve host") || Has("failed to connect") || Has("could not resolve hostname") ? "无法连接远程服务器，请检查网络和代理设置。"
            : Has("non-fast-forward") || Has("fetch first") ? "远程分支有新提交，请先获取并核对分支差异。"
            : Has("index.lock") ? "暂存区已被锁定，请稍后重试。"
            : "请展开详情查看失败原因。";
        return item.FromCommit ? "本地提交已成功。" + reason : reason;
    }

    void ShowTransfers()
    {
        var expanded = new HashSet<Transfer>();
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
            var (icon, tone, status) =
                item.Running ? (L.LoaderCircle, "accent", item.Status == "正在" + item.Label ? item.Status : item.Label + " · " + item.Status)
                : item.Cancelled ? (L.CircleX, "muted", item.Label + "已取消")
                : item.Failed ? (L.CircleAlert, "error", item.Label + "失败")
                : item.Warning ? (L.TriangleAlert, "scopeWarning", item.Label + (item.Review == null ? "需注意" : "待处理"))
                : (L.CircleCheck, "accent", item.Label + "成功");
            var name = projects.DisplayName(item.Path);
            var hint = TransferHint(item);
            var open = expanded.Contains(item);
            var log = item.Trace is { Revision: > 0 } trace ? trace : null;
            var message = item.Failed && !item.Cancelled ? item.Status : item.Details;
            var action =
                item.Running && item.Cancellable && item.Submitting == null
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
                : item.Retry != null ? Btn("重试", Retry, L.RotateCcw, "outline retryTransfer")
                : null;
            var toggle = Hit(
                "btn flat muted syncToggle",
                () =>
                    Update(() =>
                    {
                        if (!expanded.Remove(item))
                            expanded.Add(item);
                    }),
                T(open ? "收起" : "详情"),
                Icon(open ? L.ChevronUp : L.ChevronDown, 14)
            );
            toggle.AriaLabel = (open ? "收起" : "查看") + name + "任务详情";
            return Box(
                "column transferRow",
                Box(
                    "line syncHeading",
                    Icon(icon, 17, item.Running ? "actionRing accent" : tone),
                    Hint(item.Path, T(name, "strong syncRepo")),
                    T(status, "small " + tone),
                    T(item.Started.ToString(item.Started.Date == DateTime.Today ? "HH:mm:ss" : "MM-dd HH:mm"), "tiny"),
                    Gap(),
                    action,
                    log != null || message != null ? toggle : null
                ),
                hint.Length > 0 ? T(hint, "small muted wrap syncHint") : null,
                open ? TraceLines(log, message) : null
            );
        }
        Show("仓库任务", () => ListBox("column scroll syncList", transfers.Select(Row)), footer: () => T($"共 {transfers.Count} 个仓库 · 每个仓库仅显示最近一次操作", "tiny"));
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

    Transfer? FetchJob(string path, string? remote = null, bool batch = false)
    {
        var prune = prefs.Sync.Prune;
        var current = IsActiveTab(path) ? repo : null;
        if (WriteBlocked(path) && batch)
            return null;
        StartTransfer(
            path,
            "获取",
            async (job, ct) =>
            {
                var source = current ?? await Repository.Open(path, ct);
                if (!Projects.Paths.Equals(source.Root, path))
                    throw new InvalidOperationException("仓库路径已经变化。");
                if (transfers.Any(t => t != job && t.Running && Projects.Paths.Equals(t.CommonDirectory, source.CommonDirectory)))
                    throw new InvalidOperationException("关联工作树正在执行任务，请稍后重试。");
                job.CommonDirectory = source.CommonDirectory;
                if (!IsActiveTab(path) && current == null)
                    source.CommandLogged += RecordCommand;
                await source.FetchRemote(remote, ct, prune);
                return "获取完成";
            },
            batch,
            fetchOnly: true
        );
        return RunningTransfer(path);
    }

    void FetchProject(ProjectGroup group)
    {
        var jobs = group.Members.Distinct(Projects.Paths).Select(p => FetchJob(p, batch: true)).OfType<Transfer>().ToArray();
        if (jobs.Length > 0)
            _ = ReportBatch(group.Name, jobs);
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
