namespace BeautyGit.Core;

public sealed record LocalRef(string Upstream, string Remote, string RemoteBranch, bool CanFastForward, string Worktree, string Tip = "")
{
    public string TrackingName =>
        Upstream.StartsWith("refs/remotes/") ? Upstream[13..]
        : Upstream.StartsWith("refs/heads/") ? Upstream[11..]
        : Upstream;
    public bool TracksRemote => Remote is not ("" or ".") && RemoteBranch.StartsWith("refs/heads/");
}

public sealed partial class Repository
{
    public async Task<string[]> RemoteBranches()
    {
        var refs = await Git("for-each-ref", "--format=%(refname)%09%(symref)", "refs/remotes");
        return Lines(refs).Where(r => r.EndsWith('\t')).Select(r => r[13..^1]).ToArray();
    }

    public Task<string> CompareRefs(string left, string right) => Git(["diff", DiffAlgorithmFlag, .. PreviewFlags, "--no-ext-diff", "--no-textconv", left, right, "--"]);

    static string DescriptionKey(string name, bool remote) => (remote ? "beautygit-remote." : "branch.") + name + ".description";

    public async Task<string> BranchDescription(string name, bool remote = false) => await Optional("config", "--local", "--get", DescriptionKey(name, remote)) ?? "";

    public Task SetBranchDescription(string name, string value, bool remote = false) => Git("config", "--local", "--replace-all", DescriptionKey(name, remote), value.Trim());

    public Task Track(string name, string? upstream) =>
        upstream == null ? Git("branch", "--unset-upstream", "--", name) : Git("branch", "--set-upstream-to=refs/remotes/" + upstream, "--", name);

    public async Task FastForward(string name, LocalRef local, bool autoStash = false)
    {
        if (!local.CanFastForward || local.Upstream.Length == 0)
            throw new InvalidOperationException(Strings.CannotFastForwardTheCurrentBranch);
        var reference = "refs/heads/" + name;
        if (await Optional("symbolic-ref", "-q", "HEAD") == reference)
            await Git("merge", "--ff-only", autoStash ? "--autostash" : "--no-autostash", local.Upstream);
        else
            await Git("fetch", "--no-tags", "--no-write-fetch-head", ".", local.Upstream + ":" + reference);
    }

    public async Task FetchInto(string name, LocalRef local, CancellationToken ct)
    {
        if (!local.TracksRemote)
            throw new InvalidOperationException(Strings.NoUpstreamBranchConfigured);
        (await Run(["fetch", "--no-tags", "--", local.Remote, local.RemoteBranch + ":refs/heads/" + name], ct: ct)).Require();
    }

    public Task PushBranch(string name, LocalRef local, string remote, CancellationToken ct) =>
        Push(new(name, remote, local.TracksRemote ? local.RemoteBranch[11..] : name, !local.TracksRemote), ct);

    public async Task AddWorktree(string name, string folder, CancellationToken ct)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new InvalidOperationException(Strings.ChooseAnEmptyFolder);
        (await Run(["worktree", "add", "--", Path.GetFullPath(folder), name], ct: ct)).Require();
    }

    public Task ArchiveBranch(string name, string destination, CancellationToken ct, bool remote = false) => ArchiveRevision(BranchReference(name, remote), destination, ct);

    async Task ArchiveRevision(string reference, string destination, CancellationToken ct)
    {
        var path = Path.GetFullPath(destination);
        if (File.Exists(path))
            throw new InvalidOperationException(Strings.FileAlreadyExistsChooseAnotherName);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            (await Run(["archive", "--format=zip", "--output", tmp, reference], ct: ct)).Require();
            File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }
}
