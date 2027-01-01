namespace BeautyGit.Core;

public sealed partial class Repository
{
    // Only trust the client-side status for the exact refspec. A server-side
    // rejection (permissions, hooks, protected refs) must never start an update.
    static bool IsOutdatedPush(CommandResult result, string from, string to)
    {
        var statuses = Lines(result.Output).Where(line => line.Length > 1 && line[1] == '\t').ToArray();
        var prefix = "!\t" + from + ":" + to + "\t[rejected] ";
        return result.Code == 1 && statuses.Length == 1 && (statuses[0] == prefix + "(fetch first)" || statuses[0] == prefix + "(non-fast-forward)");
    }

    async Task<string> CheckPushUpstream(PushOptions options, CancellationToken ct)
    {
        await ValidateHead(options.Local, options.LocalTip!, ct);
        var from = "refs/heads/" + options.Local;
        var tracking = BranchReference(options.Remote + "/" + options.Destination, true);
        var refs = (await Run(["for-each-ref", "--format=%(refname)%09%(upstream:remotename)%09%(upstream:remoteref)%09%(upstream)", from], ct: ct)).Require();
        if (!Lines(refs).Contains($"{from}\t{options.Remote}\trefs/heads/{options.Destination}\t{tracking}"))
            throw new InvalidOperationException(Strings.PushRejectedOnlyTheUpstreamOfThe);
        var fetch = Lines((await Run(["remote", "get-url", "--all", "--", options.Remote], ct: ct)).Require());
        var push = Lines((await Run(["remote", "get-url", "--push", "--all", "--", options.Remote], ct: ct)).Require());
        if (fetch.Length != 1 || !fetch.SequenceEqual(push))
            throw new InvalidOperationException(Strings.FetchAndPushURLsDifferOrMultiple);
        return fetch[0];
    }

    /// <summary>Updates the rejected branch and retries once. False means Git paused for conflict resolution.</summary>
    public async Task<bool> UpdateAndRetry(RejectedPush rejected, PullMode mode, bool autoStash = false, CancellationToken ct = default)
    {
        if (mode is not (PullMode.Merge or PullMode.Rebase))
            throw new ArgumentOutOfRangeException(nameof(mode));
        var options = rejected.Options;
        var head = options.LocalTip!;
        var upstream = new RemoteRef(options.Remote, options.Destination, rejected.PreviousTip);
        async Task Verify(PushOptions expected)
        {
            if (await CheckPushUpstream(expected, ct) != rejected.Address)
                throw new InvalidOperationException(Strings.RemoteURLChangedConfirmThePushDestination);
        }
        await Verify(options);
        if (await HasConflicts())
            throw new InvalidOperationException(Strings.PushUpdateResolveWorkingTreeConflictsFirst);
        if (!autoStash && (await Run(["status", "--porcelain=v1", "--untracked-files=no"], ct: ct)).Require().Length != 0)
            throw new InvalidOperationException(Strings.PushRejectedCommitOrStashTrackedChanges);

        // Limit the fetch to the confirmed destination. Use the resulting commit
        // ID, never a shared FETCH_HEAD that another client could replace.
        (
            await Run(
                [
                    "fetch",
                    "--no-tags",
                    "--no-prune",
                    "--no-recurse-submodules",
                    "--no-write-fetch-head",
                    "--refmap=",
                    "--",
                    upstream.Remote,
                    upstream.Source + ":" + upstream.Reference,
                ],
                ct: ct
            )
        ).Require();
        var tip = await ResolveCommit(upstream.Reference, ct);
        if (!await IsAncestor(rejected.PreviousTip, tip, ct))
            throw new InvalidOperationException(Strings.RemoteHistoryWasRewrittenCompareBranchesAnd);
        if ((await Run(["merge-base", head, tip], ct: ct)).Code != 0)
            throw new InvalidOperationException(Strings.NoCommonAncestorVerifiedCheckLocalAnd);
        if (mode == PullMode.Rebase && (await Run(["rev-list", "--merges", "-1", tip + ".." + head, "--"], ct: ct)).Require().Length > 0)
            throw new InvalidOperationException(Strings.LocalMergeCommitsFoundAutoRebaseMay);

        await Verify(options);
        var stash = autoStash ? "--autostash" : "--no-autostash";
        if (mode == PullMode.Rebase)
            await RunRebase(["rebase", stash, "--no-update-refs", "--no-fork-point", tip], ct);
        else
            await FinishIntegration(await Run(["merge", "--no-edit", "--ff", "--commit", "--no-squash", stash, tip], ct: ct));
        // Applying an autostash may leave unmerged paths even when Git exits successfully.
        if (ReadRebase() != null || File.Exists(Path.Combine(gitDirectory, "MERGE_HEAD")) || await HasConflicts())
            return false;
        var updated = await ResolveCommit("HEAD", ct);
        var retry = options with { LocalTip = updated };
        await Verify(retry);
        if (!await IsAncestor(tip, updated, ct))
            throw new InvalidOperationException(Strings.PushStoppedTheUpdateDidNotInclude);
        try
        {
            await PushOnce(retry, false, ct, pinCommit: true);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException(Strings.LocalBranchUpdatedButPushRetryFailed + ex.Message, ex);
        }
        return true;
    }
}
