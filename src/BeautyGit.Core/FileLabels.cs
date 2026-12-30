namespace BeautyGit.Core;

public static class FileLabels
{
    // Git uses '/' even on Windows. Identical paths in the index and worktree count once.
    public static Dictionary<string, string> Disambiguate(IEnumerable<string> paths)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        var conflicts = paths.Distinct(StringComparer.Ordinal).GroupBy(Path.GetFileName, StringComparer.Ordinal).Where(g => g.Count() > 1).SelectMany(g => g).ToArray();
        var suffixes = conflicts.ToDictionary(p => p, p => p.LastIndexOf('/') + 1, StringComparer.Ordinal);
        while (conflicts.Length > 0)
        {
            foreach (var path in conflicts)
            {
                var start = suffixes[path];
                if (start == 0)
                {
                    labels[path] = "./" + path;
                    continue;
                }
                var next = start <= 1 ? 0 : path.LastIndexOf('/', start - 2) + 1;
                labels[path] = path[next..];
                suffixes[path] = next;
            }
            conflicts = conflicts.GroupBy(path => labels[path], StringComparer.Ordinal).Where(g => g.Count() > 1).SelectMany(g => g).ToArray();
        }
        return labels;
    }
}
