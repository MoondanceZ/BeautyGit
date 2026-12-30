namespace BeautyGit.Core;

/// <summary>Only tab identity, order and navigation are persisted. Git data is read again on open.</summary>
public sealed record TabSession(string[] Paths, string? Active, string Page)
{
    public static TabSession Empty { get; } = new([], null, "home");
    public string[] Pinned { get; init; } = [];
    public Dictionary<string, TabPosition>? Positions { get; init; }

    public TabSession Available()
    {
        List<string> paths = [];
        HashSet<string> seen = new(Projects.Paths);
        var activePosition = -1;
        foreach (var raw in Paths ?? [])
        {
            if (string.IsNullOrWhiteSpace(raw) || !Path.IsPathFullyQualified(raw))
                continue;
            string path;
            try
            {
                path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                continue;
            }
            if (!seen.Add(path))
                continue;
            if (Projects.Paths.Equals(path, Active))
                activePosition = paths.Count;
            var marker = Path.Combine(path, ".git");
            if (Directory.Exists(marker) || File.Exists(marker))
                paths.Add(path);
        }
        if (paths.Count == 0)
            return Empty;
        var positions = new Dictionary<string, TabPosition>(Projects.Paths);
        if (Positions != null)
        {
            var open = new HashSet<string>(paths, Projects.Paths);
            foreach (var (path, position) in Positions)
                if (open.Contains(path) && position?.Usable() == true)
                    positions[path] = position;
        }
        // Pinning is per open repository. Use the saved strip order, even if the
        // list of pins is stale, duplicated or in a different order.
        var pins = new HashSet<string>(Pinned ?? [], Projects.Paths);
        TabSession Result(string? path, string page) =>
            new(paths.OrderBy(p => !pins.Contains(p)).ToArray(), path, page) { Pinned = paths.Where(pins.Contains).ToArray(), Positions = positions };
        if (Active == null && Page == "home")
            return Result(null, "home");
        // When the selected directory has disappeared, prefer its right neighbor, then the left.
        var active = paths[Math.Clamp(activePosition, 0, paths.Count - 1)];
        var page = Projects.Paths.Equals(active, Active) && Page is "work" or "stash" ? Page : "history";
        return Result(active, page);
    }

    // The insertion slot refers to the gaps in the original strip, including both outer edges.
    public static bool Move(List<string> tabs, string path, int slot, int pinnedCount = 0)
    {
        var from = tabs.FindIndex(p => Projects.Paths.Equals(p, path));
        if (from < 0 || slot < 0 || slot > tabs.Count)
            return false;
        if (from < pinnedCount ? slot > pinnedCount : slot < pinnedCount)
            return false;
        var to = slot > from ? slot - 1 : slot;
        if (to == from)
            return false;
        var item = tabs[from];
        tabs.RemoveAt(from);
        tabs.Insert(to, item);
        return true;
    }
}
