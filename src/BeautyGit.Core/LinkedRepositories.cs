namespace BeautyGit.Core;

public sealed record WorktreeInfo(string Folder, string Branch, string Head, bool Main, bool Current, bool Locked, bool Missing);

public sealed record SubmoduleInfo(string Path, string Target, string? Head, bool Conflict);

public sealed partial class Repository
{
    public async Task<WorktreeInfo[]> Worktrees(CancellationToken token = default)
    {
        var raw = (await Run(["worktree", "list", "--porcelain", "-z"], ct: token)).Require();
        var result = new List<WorktreeInfo>();
        foreach (var record in raw.Split("\0\0", StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\0');
            string Value(string key) => fields.FirstOrDefault(s => s.StartsWith(key + " ", StringComparison.Ordinal))?[(key.Length + 1)..] ?? "";
            var folder = Path.GetFullPath(Value("worktree"));
            string branch = Value("branch");
            if (branch.StartsWith("refs/heads/", StringComparison.Ordinal))
                branch = branch[11..];
            result.Add(
                new(
                    folder,
                    branch,
                    Value("HEAD"),
                    result.Count == 0,
                    Projects.Paths.Equals(folder, Root),
                    fields.Any(s => s == "locked" || s.StartsWith("locked ")),
                    !Directory.Exists(folder)
                )
            );
        }
        return [.. result];
    }

    public async Task CreateWorktree(string branch, string folder, bool createBranch, CancellationToken token = default)
    {
        branch = branch.Trim();
        if (!Path.IsPathFullyQualified(folder))
            throw new ArgumentException("请选择工作树的绝对路径。");
        (await Run(["check-ref-format", "refs/heads/" + branch], ct: token)).Require();
        if (branch.StartsWith('-') || branch == "HEAD")
            throw new ArgumentException("请输入有效的本地分支名。");
        if (!createBranch)
        {
            (await Run(["show-ref", "--verify", "--quiet", "refs/heads/" + branch], ct: token)).Require();
            await AddWorktree(branch, folder, token);
            return;
        }
        (await Run(["worktree", "add", "-b", branch, "--", Path.GetFullPath(folder), "HEAD"], ct: token)).Require();
    }

    public async Task ManageWorktree(WorktreeInfo expected, string action, CancellationToken token = default)
    {
        var current = (await Worktrees(token)).SingleOrDefault(w => Projects.Paths.Equals(w.Folder, expected.Folder));
        if (current != expected || expected.Main || expected.Missing || action is not ("lock" or "unlock" or "remove"))
            throw new InvalidOperationException("工作树状态已变化或不支持此操作，请刷新后重试。");
        if (action == "remove")
        {
            if (current.Locked || current.Current)
                throw new InvalidOperationException("无法移除当前或已锁定的工作树。");
            // Git may otherwise delete ignored build output or local configuration.
            var linked = await Open(current.Folder, token);
            if (
                !Projects.Paths.Equals(linked.Root, current.Folder)
                || (await linked.Run(["status", "--porcelain=v1", "-z", "--untracked-files=all", "--ignored", "--ignore-submodules=none"], ct: token)).Require().Length != 0
            )
                throw new InvalidOperationException("工作树包含更改、未跟踪或被忽略的文件。请先手动检查。");
        }
        (await Run(["worktree", action, "--", current.Folder], ct: token)).Require();
    }

    public async Task<SubmoduleInfo[]> Submodules(CancellationToken token = default)
    {
        var modules = new List<SubmoduleInfo>();
        var raw = (await Run(["ls-files", "--stage", "-z"], ct: token)).Require();
        var entries = raw.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s.StartsWith("160000 ", StringComparison.Ordinal))
            .Select(s => s.Split('\t', 2))
            .GroupBy(p => p[1]);
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            var path = entry.Key;
            string folder = WorkPath(path);
            var parts = entry.First()[0].Split(' ');
            bool conflict = parts[2] != "0";
            string? head = null;
            if (!conflict && Path.Exists(Path.Combine(folder, ".git")))
            {
                var child = await Open(folder, token);
                if (Projects.Paths.Equals(child.Root, folder))
                    head = (await child.Run(["rev-parse", "--verify", "HEAD"], ct: token)).Require().Trim();
            }
            modules.Add(new(path, parts[1], head, conflict));
        }
        return [.. modules];
    }

    public async Task AddSubmodule(string url, string path, CancellationToken token = default)
    {
        url = url.Trim();
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith('-') || url.Contains('\n') || url.Contains('\r'))
            throw new ArgumentException("请输入子模块的仓库地址。");
        path = path.Trim().Replace('\\', '/');
        CheckedFile(path);
        (await Run(["submodule", "add", "--", url, path], ct: token)).Require();
    }

    public async Task UpdateSubmodule(SubmoduleInfo expected, bool sync, CancellationToken token = default)
    {
        if (expected.Conflict || !(await Submodules(token)).Contains(expected))
            throw new InvalidOperationException("子模块存在冲突或状态已变化，请重新检查。");
        if (!sync && expected.Head != null)
        {
            var child = await Open(WorkPath(expected.Path), token);
            if (await child.HasLocalChanges())
                throw new InvalidOperationException("子模块有未提交的更改，请先处理。");
        }
        string[] command = sync ? ["submodule", "sync", "--", expected.Path] : ["submodule", "update", "--init", "--checkout", "--", expected.Path];
        (await Run(command, ct: token)).Require();
    }
}
