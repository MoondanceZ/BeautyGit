namespace BeautyGit.Core;

public enum PullMode
{
    FastForward,
    Merge,
    Rebase,
}

public enum MergeMode
{
    Default,
    FastForward,
    NoFastForward,
    Squash,
    NoCommit,
}

public sealed record PushOptions(
    string Local,
    string Remote,
    string Destination,
    bool SetUpstream = false,
    bool IncludeTags = false,
    bool CheckSubmodules = false,
    RemoteRef? Lease = null,
    string? LocalTip = null
);

public sealed record MergePlan(string Current, string Head, string Source, string Reference, string Tip, int LocalCount, int Incoming);

public sealed record DeletePlan(string Branch, string Tip, string Head, int Unique);

public sealed partial class Repository
{
    async Task<string> ResolveCommit(string reference, CancellationToken ct) =>
        (await Run(["rev-parse", "--verify", "--end-of-options", reference + "^{commit}"], ct: ct)).Require().Trim();

    async Task ValidateHead(string current, string head, CancellationToken ct)
    {
        if (await Optional("symbolic-ref", "-q", "HEAD") != (current == "HEAD" ? null : "refs/heads/" + current) || await ResolveCommit("HEAD", ct) != head)
            throw new InvalidOperationException("当前分支或提交已经变化，请刷新后重新确认。");
        if (ReadRebase() != null || new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD" }.Any(n => File.Exists(Path.Combine(gitDirectory, n))))
            throw new InvalidOperationException("请先完成或中止当前 Git 操作。");
    }

    async Task CheckDestination(string remote, string branch, CancellationToken ct)
    {
        if (remote.Length == 0 || remote.StartsWith('-') || !(Lines(await Git("remote")).Contains(remote)))
            throw new ArgumentException("请选择已配置的远程仓库。");
        if (branch.Length == 0 || branch.StartsWith('-') || branch == "HEAD" || (await Run(["check-ref-format", "refs/heads/" + branch], ct: ct)).Code != 0)
            throw new ArgumentException("远程分支名无效，请填写不含远程仓库前缀的分支名。");
    }

    public Task Push(PushOptions options, CancellationToken ct = default) => PushOnce(options, false, ct);

    public Task<RejectedPush?> PushOrRequestUpdate(PushOptions options, CancellationToken ct = default) =>
        PushOnce(options, !options.SetUpstream && !options.IncludeTags && options.Lease == null, ct);

    async Task<RejectedPush?> PushOnce(PushOptions options, bool allowUpdate, CancellationToken ct, bool pinCommit = false)
    {
        string destination = options.Destination.Trim();
        await CheckDestination(options.Remote, destination, ct);
        string from = "refs/heads/" + options.Local,
            to = "refs/heads/" + destination;
        var actual = await ResolveCommit(from, ct);
        if (options.LocalTip != null && actual != options.LocalTip)
            throw new InvalidOperationException("本地分支已经变化，请重新打开推送窗口。");
        List<string> args = ["push"];
        if (allowUpdate)
            args.Add("--porcelain");
        args.Add(options.IncludeTags ? "--tags" : "--no-follow-tags");
        if (options.SetUpstream)
            args.Add("--set-upstream");
        if (options.CheckSubmodules)
            args.Add("--recurse-submodules=check");
        if (options.Lease is { } lease)
        {
            if (lease.Remote != options.Remote || lease.Name != destination || lease.Tip.Length == 0 || await ResolveCommit(lease.Reference, ct) != lease.Tip)
                throw new InvalidOperationException("远程跟踪记录已变化，请获取远程更新后再次确认目标。");
            args.Add("--force-with-lease=" + to + ":" + lease.Tip);
        }
        args.AddRange(["--", options.Remote, (pinCommit ? actual : from) + ":" + to]);
        var result = await Run([.. args], ct: ct);
        if (result.Code == 0)
            return null;
        if (allowUpdate && IsOutdatedPush(result, from, to))
        {
            var pinned = options with { LocalTip = actual, Destination = destination };
            var address = await CheckPushUpstream(pinned, ct);
            var previous = await ResolveCommit(BranchReference(options.Remote + "/" + destination, true), ct);
            return new(pinned, address, previous);
        }
        result.Require();
        return null;
    }

    public async Task Pull(string current, string head, string remote, string branch, PullMode mode, bool autoStash = false, CancellationToken ct = default, bool prune = false)
    {
        if (remote != ".")
            await CheckDestination(remote, branch, ct);
        else
            await ResolveCommit("refs/heads/" + branch, ct);
        await ValidateHead(current, head, ct);
        string[] strategy = mode switch
        {
            PullMode.FastForward => ["--no-rebase", "--ff-only"],
            PullMode.Merge => ["--no-rebase", "--ff"],
            PullMode.Rebase => ["--rebase", "--ff"],
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        // An explicit source ref limits git pull --prune to that one branch.
        if (prune && remote != ".")
        {
            await PruneRemote(remote, ct);
            await ValidateHead(current, head, ct);
        }
        var result = await Run(["pull", "--no-edit", "--no-prune", .. strategy, autoStash ? "--autostash" : "--no-autostash", "--", remote, "refs/heads/" + branch], ct: ct);
        await FinishIntegration(result);
    }

    public async Task<MergePlan> PrepareMerge(string current, string head, string source, bool remote = false, CancellationToken ct = default) =>
        await MergePlanFor(current, head, source, BranchReference(source, remote), ct);

    public Task<MergePlan> PrepareMerge(HistoryTarget target, CancellationToken ct = default) => MergePlanFor(target.Branch, target.Head!, target.Caption, CommitId(target.Id), ct);

    async Task<MergePlan> MergePlanFor(string current, string head, string source, string reference, CancellationToken ct)
    {
        await ValidateHead(current, head, ct);
        string tip = await ResolveCommit(reference, ct);
        string[] counts = (await Run(["rev-list", "--left-right", "--count", head + "..." + tip, "--"], ct: ct)).Require().Trim().Split('\t');
        return new(current, head, source, reference, tip, int.Parse(counts[0]), int.Parse(counts[1]));
    }

    public async Task<string[]> CheckMerge(MergePlan plan, CancellationToken ct = default)
    {
        var result = await Run(["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", plan.Head, plan.Tip], ct: ct);
        if (result.Code == 0)
            return [];
        if (result.Code != 1 || result.Output.Length == 0)
            result.Require();
        return result.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToArray();
    }

    public async Task Merge(MergePlan plan, MergeMode mode, string? message = null, CancellationToken ct = default, bool autoStash = false)
    {
        await ValidateHead(plan.Current, plan.Head, ct);
        if (await ResolveCommit(plan.Reference, ct) != plan.Tip)
            throw new InvalidOperationException("合并来源已更新，请重新确认。");
        if (plan.Incoming == 0)
            return;
        string[] flags = mode switch
        {
            MergeMode.Default => [],
            MergeMode.FastForward => ["--ff-only"],
            MergeMode.NoFastForward => ["--no-ff"],
            MergeMode.Squash => ["--squash"],
            MergeMode.NoCommit => ["--no-ff", "--no-commit"],
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        if (mode == MergeMode.FastForward && plan.LocalCount != 0)
            throw new InvalidOperationException("双方均有独立提交，无法快进。");
        bool custom = !string.IsNullOrWhiteSpace(message) && mode is MergeMode.NoFastForward or MergeMode.Default;
        if (mode is MergeMode.NoCommit or MergeMode.Squash && await HasStagedChanges(ct))
            throw new InvalidOperationException("请先提交或取消暂存已有修改，避免与合并结果混在一起。");
        string? file = custom ? Path.GetTempFileName() : null;
        try
        {
            if (file != null)
                await File.WriteAllTextAsync(file, message!.Trim() + "\n", ct);
            string[] edit = file != null ? ["-F", file] : [];
            await FinishIntegration(await Run(["merge", "--no-edit", autoStash ? "--autostash" : "--no-autostash", .. flags, .. edit, plan.Reference], ct: ct));
        }
        finally
        {
            if (file != null)
                File.Delete(file);
        }
    }

    async Task<bool> HasStagedChanges(CancellationToken ct)
    {
        var status = await Run(["diff", "--cached", "--quiet", "--"], ct: ct);
        if (status.Code > 1)
            status.Require();
        return status.Code == 1;
    }

    async Task FinishIntegration(CommandResult result)
    {
        if (result.Code != 0 && await HasConflicts())
            return;
        result.Require();
    }

    public async Task<DeletePlan> PrepareDelete(string name, CancellationToken ct = default)
    {
        string reference = "refs/heads/" + name;
        if (await Optional("symbolic-ref", "-q", "HEAD") == reference)
            throw new InvalidOperationException("无法删除当前分支。");
        var tip = await ResolveCommit(reference, ct);
        var head = await ResolveCommit("HEAD", ct);
        int count = int.Parse((await Run(["rev-list", "--count", head + ".." + tip, "--"], ct: ct)).Require());
        return new(name, tip, head, count);
    }

    public async Task DeleteLocal(DeletePlan plan, bool force = false, CancellationToken ct = default)
    {
        if (await PrepareDelete(plan.Branch, ct) != plan)
            throw new InvalidOperationException("分支提交已更新，请重新确认删除。");
        if (plan.Unique != 0 && !force)
            throw new InvalidOperationException("仍有未合并的提交，已保留该分支。");
        // Git also refuses -D when the branch is checked out in another worktree.
        (await Run(["branch", force ? "-D" : "-d", "--", plan.Branch], ct: ct)).Require();
    }
}
