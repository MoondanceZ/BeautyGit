namespace BeautyGit.Core;

/// <summary>A completed local scan. No preferences are changed during discovery.</summary>
public sealed record ProjectFolder(string Folder, string[] Repositories, int Skipped)
{
    public bool IsRepository => Repositories.Length == 1 && Projects.Paths.Equals(Folder, Repositories[0]);

    static readonly HashSet<string> Excluded = new(Projects.Paths) { ".git", ".vs", ".idea", ".venv", "node_modules", ".cache" };

    public static Task<ProjectFolder> Discover(string folder, CancellationToken ct = default) =>
        Task.Run(
            async () =>
            {
                var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                if (!Directory.Exists(root))
                    throw new DirectoryNotFoundException(Strings.ProjectFolderMissingOrUnreadable(root));
                var pending = new Stack<string>();
                pending.Push(root);
                var found = new HashSet<string>(Projects.Paths);
                var skipped = 0;
                while (pending.TryPop(out var dir))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        // An initialized worktree may use a .git file instead of a directory.
                        var marker = Path.Combine(dir, ".git");
                        if (Directory.Exists(marker) || File.Exists(marker))
                        {
                            var repo = await Repository.Open(dir, ct);
                            if (Projects.Paths.Equals(repo.Root, dir))
                                found.Add(repo.Root);
                            else
                                skipped++;
                            // Stop at repository boundaries so submodules aren't added as peers.
                            continue;
                        }
                        foreach (var child in new DirectoryInfo(dir).EnumerateDirectories())
                        {
                            ct.ThrowIfCancellationRequested();
                            if (!Excluded.Contains(child.Name) && !child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                                pending.Push(child.FullName);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
                    {
                        skipped++;
                    }
                }
                ct.ThrowIfCancellationRequested();
                return new ProjectFolder(root, found.Order(Projects.Paths).ToArray(), skipped);
            },
            ct
        );
}

/// <summary>Resolve everything before changing the UI or saving preferences, including multi-folder drops.</summary>
public sealed record FolderDrop(string[] Repositories, ProjectFolder[] Groups, int Ignored)
{
    public static async Task<FolderDrop> Discover(IEnumerable<string> paths, CancellationToken ct = default)
    {
        var seen = new HashSet<string>(Projects.Paths);
        var repos = new List<string>();
        var groups = new List<ProjectFolder>();
        var ignored = 0;
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            if (!Path.IsPathFullyQualified(path))
            {
                ignored++;
                continue;
            }
            var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!seen.Add(dir))
                continue;
            if (Path.GetFileName(dir).Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                ignored++;
                continue;
            }
            try
            {
                var scan = await ProjectFolder.Discover(dir, ct).ConfigureAwait(false);
                if (scan.IsRepository)
                    repos.Add(scan.Folder);
                else if (scan.Repositories.Length > 0)
                    groups.Add(scan);
                else
                    ignored++;
            }
            catch (DirectoryNotFoundException)
            {
                ignored++;
            }
        }
        ct.ThrowIfCancellationRequested();
        return new(repos.ToArray(), groups.ToArray(), ignored);
    }
}
