namespace BeautyGit.Core;

public sealed class ProjectGroup
{
    public string Name { get; set; } = "";
    public string? Folder { get; set; }
    public int Mark { get; set; }
    public int Color { get; set; }
    public bool Folded { get; set; }
    public List<string> Members { get; set; } = [];
}

public sealed class Projects(Preferences config)
{
    static bool Reserved(string name) => name is "未分组" or "未分組" || name.Equals("Ungrouped", StringComparison.OrdinalIgnoreCase);

    public static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public ProjectGroup? For(string path) => config.Projects.FirstOrDefault(p => p.Members.Contains(path, Paths));

    public string DisplayName(string path) => config.RepositoryNames.GetValueOrDefault(path) ?? Path.GetFileName(path);

    public void SetDisplayName(string path, string value)
    {
        var name = value.Trim();
        if (name.Length > 80 || name.Any(char.IsControl))
            throw new ArgumentException(Strings.UseASingleLineUpTo80);
        if (name.Length == 0 || name == Path.GetFileName(path))
            config.RepositoryNames.Remove(path);
        else
            config.RepositoryNames[path] = name;
    }

    public void Register(string path)
    {
        config.Recent.RemoveAll(x => Paths.Equals(path, x));
        config.Recent.Insert(0, path);
        config.LastOpened[path] = DateTime.Now;
    }

    public void Move(string path, ProjectGroup? group)
    {
        foreach (var g in config.Projects)
            g.Members.RemoveAll(x => Paths.Equals(path, x));
        group?.Members.Add(path);
    }

    public (ProjectGroup Group, int Added, int AlreadyGrouped) Import(ProjectFolder scan, int folderIcon, int color)
    {
        var group = config.Projects.FirstOrDefault(g => Paths.Equals(g.Folder, scan.Folder));
        var taken = config.Projects.Where(g => g != group).SelectMany(g => g.Members).ToHashSet(Paths);
        var paths = scan.Repositories.Distinct(Paths).ToArray();
        var available = paths.Where(p => !taken.Contains(p)).ToArray();
        if (group == null)
        {
            if (paths.Length == 0)
                throw new InvalidOperationException(scan.Skipped > 0 ? Strings.NoRepositoriesCouldBeOpenedSomeFolders : Strings.NoGitRepositoriesFoundSelectAParent);
            if (available.Length == 0)
                throw new InvalidOperationException(Strings.AllRepositoriesAlreadyBelongToOtherProjects);
            group = new ProjectGroup
            {
                Name = FolderName(scan.Folder),
                Folder = scan.Folder,
                Mark = folderIcon,
                Color = color,
            };
            config.Projects.Add(group);
        }

        // Importing is additive. Keep manual members, favorites and the actual last-opened time.
        var members = group.Members.ToHashSet(Paths);
        var known = config.Recent.ToHashSet(Paths);
        var added = 0;
        foreach (var path in available)
        {
            if (!known.TryGetValue(path, out var existing))
                config.Recent.Add(path);
            if (members.Add(path))
            {
                group.Members.Add(existing ?? path);
                added++;
            }
        }
        group.Folded = false;
        return (group, added, paths.Length - available.Length);
    }

    string FolderName(string folder)
    {
        var stem = Path.GetFileName(folder).Trim();
        if (stem.Length == 0)
            stem = Strings.LocalProject;
        for (var i = 1; ; i++)
        {
            var suffix = i == 1 ? "" : $" ({i})";
            var length = Math.Min(stem.Length, 40 - suffix.Length);
            if (char.IsHighSurrogate(stem[length - 1]))
                length--;
            var name = stem[..length].TrimEnd() + suffix;
            if (!Reserved(name) && !config.Projects.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return name;
        }
    }

    public void Set(ProjectGroup? existing, string name, int icon, int color, IEnumerable<string> members)
    {
        name = name.Trim();
        if (name.Length is 0 or > 40 || Reserved(name))
            throw new ArgumentException(Strings.Enter1To40CharactersUngroupedIs);
        if (config.Projects.Any(x => x != existing && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException(Strings.ProjectNameAlreadyInUse);
        var selected = members.Distinct(Paths).ToArray();
        var target = existing ?? new ProjectGroup();
        if (existing == null)
            config.Projects.Add(target);
        target.Name = name;
        target.Color = color;
        target.Mark = icon;
        target.Folded = false;
        target.Members.Clear();
        foreach (var path in selected)
            Move(path, target);
    }

    public void Forget(string path)
    {
        Move(path, null);
        config.Recent.RemoveAll(x => Paths.Equals(path, x));
        config.Favorites.RemoveAll(x => Paths.Equals(path, x));
        config.LastOpened.Remove(path);
        config.RepositoryNames.Remove(path);
        config.SetRepositoryPull(path, null);
    }
}

public record RepoSummary(string Branch, int Changes, Technology Technology, string? Error = null, int Ahead = 0, int Behind = 0, bool Conflict = false)
{
    public bool IsLinkedWorktree { get; init; }

    public static async Task<RepoSummary> Read(string path, CancellationToken token)
    {
        var repo = await Repository.Open(path, token);
        if (!Projects.Paths.Equals(repo.Root, path))
            throw new InvalidOperationException(Strings.ThisFolderIsNoLongerARepository);
        var workspace = repo.ReadWorkspace(token, lightweight: false);
        var technology = TechnologyDetector.Scan(repo, token);
        await Task.WhenAll(workspace, technology);
        var status = await workspace;
        return new(status.Branch ?? "HEAD", status.Changes.Length, await technology, null, status.Ahead, status.Behind, status.Changes.Any(c => c.Conflict))
        {
            IsLinkedWorktree = repo.IsLinkedWorktree,
        };
    }
}
