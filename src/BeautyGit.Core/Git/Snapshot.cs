namespace BeautyGit.Core;

public sealed record Snapshot(
    string Branch,
    string? Head,
    string? Upstream,
    int Ahead,
    int Behind,
    Change[] Changes,
    string[] Branches,
    string[] Remotes,
    string[] Tags,
    StashEntry[] Stashes,
    Revision[] History,
    bool Merging,
    string UserName,
    string Email,
    RebaseState? Rebase = null
)
{
    public FileTools Tools { get; init; } = new(false, null, null);
    public string StagedVersion { get; init; } = "";
    public PendingCommit? Pending { get; init; }
    public GitSettings LocalConfig { get; init; } = new();
    public GitSettings InheritedConfig { get; init; } = new();
    public GitSettings EffectiveConfig { get; init; } = new();
    public BranchNode[] BranchTree { get; } = BranchNode.Build(Branches);
    public IReadOnlyDictionary<string, LocalRef> LocalRefs { get; init; } = new Dictionary<string, LocalRef>();
    public RemoteTree[] RemoteTrees { get; init; } = [];
    public SubmoduleInfo[]? Submodules { get; init; } = [];
    public WorktreeInfo[] Worktrees { get; init; } = [];

    public PushOptions? CurrentPush()
    {
        if (Branch == "HEAD" || Rebase != null)
            return null;
        var local = LocalRefs.GetValueOrDefault(Branch);
        if (local?.TracksRemote == true)
            return new(Branch, local.Remote, local.RemoteBranch[11..], LocalTip: Head);
        if (local?.Remote == "." || Remotes.Length == 0 || Remotes.Length > 1 && !Remotes.Contains("origin"))
            return null;
        return new(Branch, Remotes.Contains("origin") ? "origin" : Remotes[0], Branch, true, LocalTip: Head);
    }

    public RemoteRef? RemoteByName(string fullName)
    {
        foreach (var remote in RemoteTrees)
        {
            var end = remote.Name.Length;
            if (
                fullName.Length > end
                && fullName[end] == '/'
                && fullName.StartsWith(remote.Name, StringComparison.Ordinal)
                && remote.Branches.TryGetValue(fullName[(end + 1)..], out var branch)
            )
                return branch;
        }
        return null;
    }

    public IEnumerable<string> OrderedBranches => BranchTree.SelectMany(n => n.Leaves());
}
