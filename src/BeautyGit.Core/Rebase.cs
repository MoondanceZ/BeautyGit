namespace BeautyGit.Core;

public sealed record RebasePlan(
    string Branch,
    string Head,
    string Target,
    string Onto,
    int LocalCount,
    int TargetCount,
    bool Remote = false,
    bool RevisionTarget = false,
    bool Root = false
);

public sealed record RebaseState(string? Branch, string Original, string Onto, string Stopped, int Step, int Total, bool Editing = false);

public enum RebaseAction
{
    Continue,
    Skip,
    Abort,
}

public enum ReplayAction
{
    Pick,
    Reword,
    Edit,
    Squash,
    Fixup,
    Drop,
}

public sealed record ReplayCommit(string Id, string Subject, ReplayAction Action = ReplayAction.Pick, string Message = "");

public sealed partial class Repository
{
    static string? LocalName(string? reference) => reference?.StartsWith("refs/heads/", StringComparison.Ordinal) == true ? reference[11..] : null;

    // The per-worktree Git directory also covers linked worktrees where .git is a file.
    RebaseState? ReadRebase()
    {
        string dir = Path.Combine(gitDirectory, "rebase-merge");
        bool mergeBackend = Directory.Exists(dir);
        if (!mergeBackend)
        {
            dir = Path.Combine(gitDirectory, "rebase-apply");
            if (!File.Exists(Path.Combine(dir, "rebasing")))
                return null;
        }
        string Read(string name)
        {
            string file = Path.Combine(dir, name);
            return File.Exists(file) ? File.ReadAllText(file).Trim() : "";
        }
        int Number(string name) => int.TryParse(Read(name), out int n) ? n : 0;
        return new(
            LocalName(Read("head-name")),
            Read("orig-head"),
            Read("onto"),
            Read(mergeBackend ? "stopped-sha" : "original-commit"),
            Number(mergeBackend ? "msgnum" : "next"),
            Number(mergeBackend ? "end" : "last"),
            mergeBackend && File.Exists(Path.Combine(dir, "amend"))
        );
    }

    public async Task<RebasePlan> PrepareRebase(string target, CancellationToken ct = default, bool remote = false)
    {
        if (
            ReadRebase() != null
            || File.Exists(Path.Combine(gitDirectory, "MERGE_HEAD"))
            || File.Exists(Path.Combine(gitDirectory, "CHERRY_PICK_HEAD"))
            || File.Exists(Path.Combine(gitDirectory, "REVERT_HEAD"))
        )
            throw new InvalidOperationException("请先完成或中止当前 Git 操作。");
        string branch = LocalName(await Optional("symbolic-ref", "-q", "HEAD")) ?? throw new InvalidOperationException("请先检出要变基的本地分支。");
        if (!remote && branch == target)
            throw new InvalidOperationException("请选择其他分支作为变基目标。");
        async Task<string> Tip(string name, bool remoteRef = false) => (await Run(["show-ref", "--verify", "--hash", BranchReference(name, remoteRef)], ct: ct)).Require().Trim();
        var head = await Tip(branch);
        var onto = await Tip(target, remote);
        var counts = (await Run(["rev-list", "--left-right", "--count", head + "..." + onto, "--"], ct: ct)).Require().Trim().Split('\t');
        return new(branch, head, target, onto, int.Parse(counts[0]), int.Parse(counts[1]), remote);
    }

    public async Task<RebasePlan> PrepareRebase(HistoryTarget target, ReplayAction? prefill = null, CancellationToken ct = default)
    {
        if (target.Branch == "HEAD")
            throw new InvalidOperationException("请先检出本地分支。");
        await VerifyTarget(target, ct);
        var head = target.Head!;
        string onto = target.Id,
            caption = target.Caption;
        if (prefill != null)
        {
            if (target.Commit.Parents.Length > 1 || !await IsAncestor(target.Id, head, ct))
                throw new InvalidOperationException("只能改写当前分支历史中的普通提交。");
            // To fold a commit into its parent the sequence must include both commits.
            int depth = prefill is ReplayAction.Squash or ReplayAction.Fixup ? 2 : 1;
            for (int n = 0; n < depth; n++)
            {
                string[] parents = (await Git("show", "-s", "--no-show-signature", "--format=%P", onto, "--")).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parents.Length > 1)
                    throw new InvalidOperationException("无法将所选提交压缩到合并提交。");
                if (parents.Length == 0)
                {
                    if (depth == 2 && n == 0)
                        throw new InvalidOperationException("根提交没有父提交。");
                    var count = int.Parse(await Git("rev-list", "--count", head, "--"));
                    return new(target.Branch, head, "从根提交开始", onto, count, 0, RevisionTarget: true, Root: true);
                }
                onto = parents[0];
            }
            caption = onto[..10];
        }
        var counts = (await Run(["rev-list", "--left-right", "--count", head + "..." + onto, "--"], ct: ct)).Require().Trim().Split('\t');
        return new(target.Branch, head, caption, onto, int.Parse(counts[0]), int.Parse(counts[1]), RevisionTarget: true);
    }

    public async Task<ReplayCommit[]> ReplayList(RebasePlan plan, CancellationToken ct = default)
    {
        string[] range = plan.Root ? [plan.Head] : ["--cherry-pick", "--right-only", plan.Onto + "..." + plan.Head];
        var fields = (await Run(["log", "--reverse", "--topo-order", "--no-merges", "--no-show-signature", "-z", "--format=%H%x00%s%x00%B", .. range, "--"], ct: ct))
            .Require()
            .Split('\0');
        var commits = new List<ReplayCommit>();
        for (int i = 0; i + 2 < fields.Length; i += 3)
            commits.Add(new(fields[i], fields[i + 1], Message: fields[i + 2].TrimEnd('\r', '\n')));
        return [.. commits];
    }

    public async Task StartRebase(RebasePlan plan, CancellationToken ct = default, IReadOnlyList<ReplayCommit>? replay = null, bool autoStash = false)
    {
        if (plan.RevisionTarget)
        {
            CommitId(plan.Onto);
            await ValidateHead(plan.Branch, plan.Head, ct);
        }
        else if (await PrepareRebase(plan.Target, ct, plan.Remote) != plan)
            throw new InvalidOperationException("当前分支或目标提交已变化，请刷新并重新确认。");
        if (plan.TargetCount == 0 && replay == null)
            return;
        if (!autoStash && (await Git("status", "--porcelain=v1", "--untracked-files=no")).Length != 0)
            throw new InvalidOperationException("请先提交或储藏工作区和暂存区的修改，再开始变基。");
        var stash = autoStash ? "--autostash" : "--no-autostash";
        if (replay == null)
        {
            await RunRebase(["rebase", stash, "--no-update-refs", plan.Onto], ct);
            return;
        }
        var expected = await ReplayList(plan, ct);
        if (!expected.Select(c => c.Id).Order().SequenceEqual(replay.Select(c => c.Id).Order()))
            throw new InvalidOperationException("提交列表已变化，请重新选择。");
        var first = replay.FirstOrDefault(c => c.Action != ReplayAction.Drop);
        if (
            first == null && !(plan.RevisionTarget && !plan.Root && replay.Count == 1 && plan.LocalCount == 1 && plan.TargetCount == 0)
            || first?.Action is ReplayAction.Fixup or ReplayAction.Squash
        )
            throw new InvalidOperationException("请至少保留一个提交，第一条保留的提交不能合并到上一条。");
        if (replay.Any(c => c.Action == ReplayAction.Reword && (string.IsNullOrWhiteSpace(c.Message) || c.Message.Contains('\0'))))
            throw new InvalidOperationException("请填写要改写的提交说明。");
        // Only allow validated commit IDs and known verbs in the generated sequence.
        var lines = replay.Select(c =>
            (
                c.Action switch
                {
                    ReplayAction.Pick => "pick",
                    ReplayAction.Fixup => "fixup",
                    ReplayAction.Drop => "drop",
                    ReplayAction.Reword => "reword",
                    ReplayAction.Squash => "squash",
                    ReplayAction.Edit => "edit",
                    _ => throw new ArgumentOutOfRangeException(nameof(replay)),
                }
            )
            + " "
            + c.Id
        );
        string path = Path.GetTempFileName();
        string messages = path + ".messages";
        try
        {
            await File.WriteAllTextAsync(path, string.Join('\n', lines) + "\n", ct);
            foreach (var step in replay.Where(c => c.Action == ReplayAction.Reword))
            {
                Directory.CreateDirectory(messages);
                await File.WriteAllTextAsync(Path.Combine(messages, step.Id), step.Message.Trim() + "\n", ct);
            }
            await RunRebase(["rebase", "--interactive", "--no-autosquash", "--no-rebase-merges", stash, "--no-update-refs", plan.Root ? "--root" : plan.Onto], ct, path);
        }
        finally
        {
            File.Delete(path);
            if (Directory.Exists(messages))
            {
                foreach (var step in replay.Where(c => c.Action == ReplayAction.Reword))
                    File.Delete(Path.Combine(messages, step.Id));
                Directory.Delete(messages);
            }
        }
    }

    public async Task AmendRebase(RebaseState expected, string head, string message, CancellationToken ct = default)
    {
        if (!expected.Editing || ReadRebase() != expected || await ResolveCommit("HEAD", ct) != head)
            throw new InvalidOperationException("变基进度已变化，请刷新后重试。");
        if (string.IsNullOrWhiteSpace(message))
            throw new InvalidOperationException("提交说明不能为空。");
        (await Run(["commit", "--amend", "-F", "-"], message.Trim() + "\n", ct)).Require();
    }

    public async Task ResumeRebase(RebaseState expected, RebaseAction action, CancellationToken ct = default)
    {
        if (ReadRebase() != expected)
            throw new InvalidOperationException("变基进度已变化，请刷新后重试。");
        if (action == RebaseAction.Continue && (await Git("ls-files", "-u", "-z")).Length != 0)
            throw new InvalidOperationException("请先解决冲突并暂存处理结果。");
        string command = action switch
        {
            RebaseAction.Continue => "--continue",
            RebaseAction.Skip => "--skip",
            RebaseAction.Abort => "--abort",
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        await RunRebase(["rebase", command], ct);
    }

    async Task RunRebase(string[] args, CancellationToken ct, string? todo = null)
    {
        var result = await Run(args, ct: ct, todo: todo);
        // A conflict pauses the sequence and is handled in the workspace, not as a failed dialog.
        if (result.Code == 1 && args[1] != "--abort" && ReadRebase() != null && (await Git("ls-files", "-u", "-z")).Length > 0)
            return;
        result.Require();
    }
}
