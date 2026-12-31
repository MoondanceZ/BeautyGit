namespace BeautyGit.Core;

public sealed record WorktreeInfo(string Folder, string Branch, string Head, bool Main, bool Current, bool Locked, bool Missing)
{
    public bool Bare { get; init; }
    public bool Prunable { get; init; }
    public string LockReason { get; init; } = "";
}

public sealed partial class Repository
{
    // An ordinary checkout already has all the information for its only row.
    // Linked checkouts have a commondir file, even when their HEAD is detached.
    async Task<WorktreeInfo[]> ReadWorktreeSummary(CancellationToken token)
    {
        try
        {
            return await Worktrees(token);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Unsupported Git versions and broken worktree records must not block opening a repository.
            return [];
        }
    }

    public async Task<WorktreeInfo[]> Worktrees(CancellationToken token = default)
    {
        var raw = (await Run(["worktree", "list", "--porcelain", "-z"], ct: token)).Require();
        var result = new List<WorktreeInfo>();
        foreach (var record in raw.Split("\0\0", StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\0');
            string Value(string key) => fields.FirstOrDefault(s => s.StartsWith(key + " ", StringComparison.Ordinal))?[(key.Length + 1)..] ?? "";
            var folder = Path.GetFullPath(Value("worktree"));
            var branch = Value("branch");
            if (branch.StartsWith("refs/heads/", StringComparison.Ordinal))
                branch = branch[11..];
            result.Add(
                new WorktreeInfo(
                    folder,
                    branch,
                    Value("HEAD"),
                    result.Count == 0,
                    Projects.Paths.Equals(folder, Root),
                    fields.Any(s => s == "locked" || s.StartsWith("locked ")),
                    !Directory.Exists(folder)
                )
                {
                    Bare = fields.Contains("bare"),
                    Prunable = fields.Any(s => s == "prunable" || s.StartsWith("prunable ", StringComparison.Ordinal)),
                    LockReason = Value("locked"),
                }
            );
        }
        return [.. result];
    }

    public const string DefaultWorktreeDirectory = ".worktrees";

    public static string NormalizeWorktreeDirectory(string? directory) => directory?.Trim().Trim('"').Trim() is { Length: > 0 } path ? path : DefaultWorktreeDirectory;

    public static string ResolveWorktreeDirectory(string root, string directory)
    {
        var path = NormalizeWorktreeDirectory(directory);
        if (Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path))
            throw new ArgumentException("请使用相对路径或包含盘符的完整路径。");
        var full = Path.GetFullPath(path, root);
        var parts = full[Path.GetPathRoot(full)!.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(p => p.Equals(".git", StringComparison.OrdinalIgnoreCase) || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p.EndsWith('.') || p.EndsWith(' ')))
            throw new ArgumentException("工作树目录包含无效名称或位于 .git 内，请更换目录。");
        if (File.Exists(Path.TrimEndingDirectorySeparator(full)))
            throw new ArgumentException("工作树目录指向了文件，请选择文件夹。");
        return full;
    }

    public static string DefaultWorktreeFolder(string directory, string branch)
    {
        var name = branch.Trim().Replace('/', '-').Replace('\\', '-');
        return name is "" or "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "" : Path.Combine(directory, name);
    }

    // Apply only after Git has created the checkout. Keep sibling files visible
    // and leave the project's tracked .gitignore untouched.
    public async Task<bool> TryExcludeWorktree(string folder, IReadOnlyList<WorktreeInfo> existing, CancellationToken token = default)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            var roots = existing.Where(t => !t.Bare && !t.Missing).Select(t => t.Folder).Prepend(Root).ToHashSet(Projects.Paths);
            var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(full));
            while (parent != null && !roots.Contains(parent.FullName))
                parent = parent.Parent;
            if (parent == null)
                return true;
            if (!File.Exists(Path.Combine(full, ".git")))
                return false;
            var owner = Projects.Paths.Equals(parent.FullName, Root) ? this : new Repository(parent.FullName);
            var relative = Path.GetRelativePath(owner.Root, Path.TrimEndingDirectorySeparator(full)).Replace('\\', '/') + "/";
            async Task<bool> Ignored() => (await owner.Run(["check-ignore", "-q", "--", relative], ct: token, literalPaths: false, log: false)).Code == 0;
            if (await Ignored())
                return true;
            var path = (await owner.Run(["rev-parse", "--path-format=absolute", "--git-path", "info/exclude"], ct: token, log: false)).Require().TrimEnd('\r', '\n');
            var info = Path.GetDirectoryName(path);
            if (info == null || !Path.IsPathFullyQualified(path) || new DirectoryInfo(info).LinkTarget != null || new FileInfo(path).LinkTarget != null)
                return false;
            Directory.CreateDirectory(info);
            await AppendIgnoreRules(path, ["/" + IgnoreLiteral(relative)], token);
            return await Ignored();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException)
        {
            // The worktree exists even if the local exclude file is read-only.
            return false;
        }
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
        if (current != expected || expected.Main || action is not ("lock" or "unlock" or "remove" or "prune"))
            throw new InvalidOperationException("工作树状态已变化或不支持此操作，请刷新后重试。");
        if (action == "prune")
        {
            // Remove only the missing entry the user confirmed. A global prune can also
            // unregister unrelated worktrees on temporarily disconnected drives.
            if (!current.Missing || !current.Prunable || current.Current || current.Locked || Path.Exists(current.Folder))
                throw new InvalidOperationException("只能清理 Git 确认已失效且未锁定的工作树记录。");
            (await Run(["worktree", "remove", "--", current.Folder], ct: token)).Require();
            return;
        }
        if (current.Missing)
            throw new InvalidOperationException("工作树目录不可用，请检查路径或重新连接设备。");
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
}
