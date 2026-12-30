namespace BeautyGit.Core;

/// <summary>Folders are a view over complete Git ref names. Case and full names are preserved.</summary>
public sealed record BranchNode(string Name, string Path, BranchNode[] Children)
{
    public bool IsFolder => Children.Length != 0;
    public int Count { get; } = Children.Length == 0 ? 1 : Children.Sum(child => child.Count);

    public static BranchNode[] Build(IEnumerable<string> branches)
    {
        static int Priority(string name) =>
            name.Equals("master", StringComparison.OrdinalIgnoreCase) ? 0
            : name.Equals("main", StringComparison.OrdinalIgnoreCase) ? 1
            : 2;

        static BranchNode[] ChildrenOf(IEnumerable<string> paths, int start)
        {
            string Segment(string path)
            {
                int end = path.IndexOf('/', start);
                return end < 0 ? path[start..] : path[start..end];
            }
            // Git cannot have both a branch and a folder at the same ref path.
            return paths
                .GroupBy(Segment, StringComparer.Ordinal)
                .Select(group =>
                {
                    int end = start + group.Key.Length;
                    string first = group.First();
                    return new BranchNode(group.Key, first[..end], end == first.Length ? [] : ChildrenOf(group, end + 1));
                })
                .OrderBy(n => start == 0 && !n.IsFolder ? Priority(n.Name) : 2)
                .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(n => n.Name, StringComparer.Ordinal)
                .ToArray();
        }
        return ChildrenOf(branches, 0);
    }

    public IEnumerable<string> Leaves()
    {
        if (!IsFolder)
        {
            yield return Path;
            yield break;
        }
        foreach (var child in Children)
        foreach (var path in child.Leaves())
            yield return path;
    }
}
