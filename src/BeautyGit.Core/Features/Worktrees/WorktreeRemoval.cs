using System.Security.Cryptography;
using System.Text;

namespace BeautyGit.Core;

public sealed record WorktreeRemovalPlan(WorktreeInfo Tree, DeletePlan? Local, RemoteRef? Remote, int Changes)
{
    internal string Fingerprint { get; init; } = "";
    internal string PushAddress { get; init; } = "";
}

public sealed record WorktreeRemovalOptions(
    bool DeleteLocal = false,
    bool DeleteRemote = false,
    bool ForceChanges = false,
    bool ForceBranch = false,
    string? ReviewedRemoteTip = null
);

public sealed record WorktreeRemovalResult(bool LocalDeleted, string? Error);

public sealed partial class Repository
{
    async Task<Repository> CheckCheckout(WorktreeInfo tree, CancellationToken ct)
    {
        var trees = await Worktrees(ct);
        if (tree.Main || tree.Current || tree.Locked || tree.Missing || tree.Bare || !trees.Contains(tree))
            throw new InvalidOperationException(Strings.WorktreeChangedOrCannotBeRemovedRefresh);
        if (trees.Any(t => t.Folder.StartsWith(Path.TrimEndingDirectorySeparator(tree.Folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(Strings.MoveOrRemoveNestedWorktreesFirst);
        var linked = await Open(tree.Folder, ct);
        if (!linked.IsLinkedWorktree || !Projects.Paths.Equals(linked.Root, tree.Folder) || !Projects.Paths.Equals(linked.CommonDirectory, CommonDirectory))
            throw new InvalidOperationException(Strings.RemovalStoppedWorktreeFolderDiffersFromRepository);
        return linked;
    }

    // Ignored build output is part of the directory. Only tracked changes and untracked files require consent.
    async Task<(int Count, string Fingerprint)> CheckoutChanges(CancellationToken ct)
    {
        // Keep potentially expensive file reads off the UI thread.
        var status = (await Run(["status", "--porcelain=v1", "-z", "--no-renames", "--untracked-files=all", "--ignore-submodules=none"], ct: ct).ConfigureAwait(false)).Require();
        if (status.Length == 0)
            return (0, "");
        var changes = ParseStatus(status);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(status));
        if (changes.Any(c => c.Staged || c.Conflict))
        {
            var staged = (await Run(["diff", "--cached", "--raw", "-z", "--no-abbrev", "--no-renames", "--ignore-submodules=none"], ct: ct)).Require();
            hash.AppendData(Encoding.UTF8.GetBytes(staged));
        }
        foreach (var change in changes.Where(c => c.Unstaged || c.Conflict))
        {
            ct.ThrowIfCancellationRequested();
            var path = CheckedFile(change.Path);
            if (!File.Exists(path))
                continue;
            await using var stream = File.OpenRead(path);
            hash.AppendData(await SHA256.HashDataAsync(stream, ct));
        }
        return (changes.Length, Convert.ToHexString(hash.GetHashAndReset()));
    }

    async Task<string?> SingleRemoteAddress(string remote, bool push, CancellationToken ct)
    {
        string[] args = push ? ["remote", "get-url", "--push", "--all", "--", remote] : ["remote", "get-url", "--all", "--", remote];
        var result = await Run(args, ct: ct, log: false);
        return result.Code == 0 && Lines(result.Output) is [var url] ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))) : null;
    }

    async Task<(RemoteRef? Remote, string Address)> WorktreeUpstream(string branch, CancellationToken ct)
    {
        var local = "refs/heads/" + branch;
        var refs = (await Run(["for-each-ref", "--format=%(refname)%09%(upstream:remotename)%09%(upstream:remoteref)%09%(upstream)", local], ct: ct)).Require();
        var fields = Lines(refs).FirstOrDefault(line => line.StartsWith(local + "\t", StringComparison.Ordinal))?.Split('\t');
        if (
            fields is not [_, var remote, var source, var tracking]
            || remote is "" or "."
            || !source.StartsWith("refs/heads/", StringComparison.Ordinal)
            || tracking != "refs/remotes/" + remote + "/" + source[11..]
        )
            return (null, "");
        var tip = await Run(["rev-parse", "--verify", "--quiet", tracking], ct: ct);
        if (tip.Code is not (0 or 1) || await SingleRemoteAddress(remote, true, ct) is not { } address)
            return (null, "");
        return (new RemoteRef(remote, source[11..], tip.Code == 0 ? tip.Output.Trim() : ""), address);
    }

    public async Task<WorktreeRemovalPlan> PrepareWorktreeRemoval(WorktreeInfo tree, CancellationToken ct = default)
    {
        var linked = await CheckCheckout(tree, ct);
        var changes = await linked.CheckoutChanges(ct);
        var local = tree.Branch.Length > 0 && tree.Head.Trim('0').Length > 0 ? await PrepareDelete(tree.Branch, ct) : null;
        var (remote, address) = local == null ? (null, "") : await WorktreeUpstream(local.Branch, ct);
        return new(tree, local, remote, changes.Count) { Fingerprint = changes.Fingerprint, PushAddress = address };
    }

    async Task RemoveCheckout(WorktreeInfo tree, string? approvedChanges, CancellationToken ct)
    {
        var linked = await CheckCheckout(tree, ct);
        var changes = await linked.CheckoutChanges(ct);
        if (changes.Fingerprint != (approvedChanges ?? ""))
            throw new InvalidOperationException(Strings.WorktreeFilesOrIndexChangedConfirmRemoval);
        string[] force = changes.Count == 0 ? [] : ["--force"];
        (await Run(["worktree", "remove", .. force, "--", tree.Folder], ct: ct)).Require();
    }

    public async Task<WorktreeRemovalResult> RemoveWorktree(WorktreeRemovalPlan plan, WorktreeRemovalOptions options, CancellationToken ct = default)
    {
        if (plan.Changes != 0 && !options.ForceChanges)
            throw new InvalidOperationException(Strings.CommitOrStashWorktreeChangesOrSelect);
        if (options.DeleteLocal)
        {
            if (plan.Local == null || plan.Local.Branch != plan.Tree.Branch || await PrepareDelete(plan.Local.Branch, ct) != plan.Local)
                throw new InvalidOperationException(Strings.LocalBranchChangedConfirmDeletionAgain);
            if (plan.Local.Unique > 0 && !options.ForceBranch)
                throw new InvalidOperationException(Strings.LocalBranchContainsUnmergedCommitsConfirmForce);
        }
        RemoteRef? target = null;
        if (options.DeleteRemote)
        {
            if (plan.Remote == null || await WorktreeUpstream(plan.Tree.Branch, ct) != (plan.Remote, plan.PushAddress))
                throw new InvalidOperationException(Strings.RemoteTrackingBranchOrPushURLChanged);
            var check = await CheckWorktreeRemote(plan, ct);
            if (!check.CanDelete || check.Tip != (options.ReviewedRemoteTip ?? plan.Remote.Tip))
                throw new InvalidOperationException(Strings.RemoteBranchChangedOrCouldNotBe);
            target = plan.Remote with { Tip = check.Tip };
        }

        await RemoveCheckout(plan.Tree, options.ForceChanges ? plan.Fingerprint : null, ct);
        // Git cannot roll back a removed checkout. Report exactly which step failed so the tab is still closed.
        var localDeleted = false;
        try
        {
            if (options.DeleteLocal)
            {
                await DeleteLocal(plan.Local!, options.ForceBranch && plan.Local!.Unique > 0, ct);
                localDeleted = true;
            }
            if (target != null)
            {
                if (await SingleRemoteAddress(target.Remote, true, ct) != plan.PushAddress)
                    throw new InvalidOperationException(Strings.PushURLChanged);
                await DeleteRemoteBranch(target, ct);
            }
            return new(localDeleted, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var completed = localDeleted ? Strings.WorktreeAndLocalBranchRemoved : Strings.WorktreeRemoved;
            var failed = options.DeleteLocal && !localDeleted ? Strings.LocalBranch + plan.Tree.Branch : Strings.RemoteBranch + plan.Remote!.FullName;
            return new(localDeleted, Strings.CouldNotRemove(completed, failed, ex.Message));
        }
    }
}
