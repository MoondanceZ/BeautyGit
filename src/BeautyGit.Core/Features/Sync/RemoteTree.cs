namespace BeautyGit.Core;

public sealed record RemoteRef(string Remote, string Name, string Tip)
{
    public string FullName => Remote + "/" + Name;
    public string Reference => Repository.BranchReference(FullName, true);
    public string Source => "refs/heads/" + Name;

    public string? TrackedLocal(Snapshot state) =>
        state
            .LocalRefs.Where(pair => pair.Value.Upstream == Reference)
            .Select(pair => pair.Key)
            .OrderBy(n =>
                n == state.Branch ? 0
                : n == Name ? 1
                : 2
            )
            .ThenBy(n => n, StringComparer.Ordinal)
            .FirstOrDefault();
}

public sealed record RemoteTree(string Name, IReadOnlyDictionary<string, RemoteRef> Branches)
{
    public BranchNode[] Nodes { get; } = BranchNode.Build(Branches.Keys);

    public static RemoteTree[] Build(string[] remotes, IEnumerable<(string Name, string Tip)> refs)
    {
        var groups = remotes.ToDictionary(n => n, _ => new Dictionary<string, RemoteRef>(StringComparer.Ordinal), StringComparer.Ordinal);
        // Remote names can themselves contain slashes. Match the longest configured prefix.
        foreach (var (name, tip) in refs)
        {
            for (var slash = name.LastIndexOf('/'); slash > 0; slash = name.LastIndexOf('/', slash - 1))
            {
                var remote = name[..slash];
                if (!groups.TryGetValue(remote, out var branches))
                    continue;
                var branch = name[(slash + 1)..];
                branches[branch] = new(remote, branch, tip);
                break;
            }
        }
        return remotes.Select(name => new RemoteTree(name, groups[name])).ToArray();
    }
}

public sealed partial class Repository
{
    public async Task<string> RemoteAddress(string remote)
    {
        var url = (await Git("remote", "get-url", "--", remote)).Trim();
        return DisplayAddress(url);
    }

    public async Task<bool> HasConflicts() => (await Git("ls-files", "-u", "-z")).Length != 0;

    public async Task FetchRemote(string? remote, CancellationToken ct, bool prune = false)
    {
        if (prune)
        {
            var remotes = remote == null ? Lines(await Git("remote")) : [remote];
            foreach (var name in remotes)
                await CheckPruneScope(name, ct);
        }
        string[] target = remote == null ? ["--all"] : ["--", remote];
        (await Run(["fetch", prune ? "--prune" : "--no-prune", "--no-prune-tags", .. target], ct: ct)).Require();
    }

    static bool TrackingMapping(string remote, string mapping) =>
        mapping.StartsWith('^')
        || mapping.TrimStart('+').StartsWith("refs/heads/", StringComparison.Ordinal)
            && mapping.Split(':') is [_, var destination]
            && destination.StartsWith("refs/remotes/" + remote + "/", StringComparison.Ordinal);

    async Task CheckPruneScope(string remote, CancellationToken ct)
    {
        var cfg = await Run(["config", "--get-all", $"remote.{remote}.fetch"], ct: ct);
        if (cfg.Code == 1)
            return;
        if (Lines(cfg.Require()).Any(m => !TrackingMapping(remote, m)))
            throw new InvalidOperationException(Strings.HasCustomFetchRefspecsPruningMayDelete(remote));
    }

    public async Task FetchInBackground(bool prune, CancellationToken ct)
    {
        foreach (var remote in Lines((await Run(["remote"], ct: ct)).Require()))
        {
            ct.ThrowIfCancellationRequested();
            if (await Optional("config", "--bool", "--get", $"remote.{remote}.skipFetchAll") == "true")
                continue;
            // Never let mirror, tag or local-branch refspecs write outside this remote's namespace.
            var mappings = Lines(await Optional("config", "--get-all", $"remote.{remote}.fetch") ?? "");
            var branches = mappings.Where(m => TrackingMapping(remote, m)).ToArray();
            if (!branches.Any(m => !m.StartsWith('^')))
                continue;
            (
                await Run(
                    [
                        "fetch",
                        "--no-write-fetch-head",
                        "--no-tags",
                        "--no-prune-tags",
                        "--no-recurse-submodules",
                        prune ? "--prune" : "--no-prune",
                        "--refmap=",
                        "--",
                        remote,
                        .. branches,
                    ],
                    ct: ct,
                    background: true
                )
            ).Require();
        }
    }

    public async Task PruneRemote(string remote, CancellationToken ct)
    {
        await CheckPruneScope(remote, ct);
        (await Run(["-c", "fetch.pruneTags=false", "-c", $"remote.{remote}.pruneTags=false", "remote", "prune", "--", remote], ct: ct)).Require();
    }

    public async Task FetchRemoteBranch(RemoteRef branch, CancellationToken ct) =>
        (await Run(["fetch", "--no-tags", "--", branch.Remote, branch.Source + ":" + branch.Reference], ct: ct)).Require();

    public async Task IntegrateRemote(RemoteRef branch, string current, bool pull, CancellationToken ct)
    {
        var head = await ResolveCommit("HEAD", ct);
        if (pull)
            await Pull(current, head, branch.Remote, branch.Name, PullMode.FastForward, ct: ct);
        else
            await Merge(await PrepareMerge(current, head, branch.FullName, true, ct), MergeMode.Default, ct: ct);
    }

    public async Task CheckoutRemote(RemoteRef branch, string local, CancellationToken ct, string? folder = null)
    {
        local = local.Trim();
        if (local.Length == 0 || local.StartsWith('-') || local.StartsWith("@{"))
            throw new ArgumentException(Strings.EnterAValidLocalBranchName);
        await Git("check-ref-format", "--branch", local);
        if (folder != null && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new InvalidOperationException(Strings.ChooseAnEmptyFolder);
        // Never reset an existing local ref or check out a remote tip in detached HEAD mode.
        string[] args =
            folder == null
                ? ["switch", "--track=direct", "-c", local, branch.Reference]
                : ["worktree", "add", "--track", "-b", local, "--", Path.GetFullPath(folder), branch.Reference];
        (await Run(args, ct: ct)).Require();
    }

    public async Task DeleteRemoteBranch(RemoteRef branch, CancellationToken ct)
    {
        // Nonstandard fetch mappings may not point to refs/heads/<name> on the server.
        var mappings = Lines(await Git("config", "--get-all", $"remote.{branch.Remote}.fetch"));
        if (!mappings.Any(m => m.TrimStart('+') == "refs/heads/*:refs/remotes/" + branch.Remote + "/*" || m.TrimStart('+') == branch.Source + ":" + branch.Reference))
            throw new InvalidOperationException(Strings.AmbiguousRemoteBranchMappingDeletionCanceled);
        var lease = "--force-with-lease=" + branch.Source + ":" + branch.Tip;
        (await Run(["push", "--no-follow-tags", lease, "--", branch.Remote, ":" + branch.Source], ct: ct)).Require();
    }
}
