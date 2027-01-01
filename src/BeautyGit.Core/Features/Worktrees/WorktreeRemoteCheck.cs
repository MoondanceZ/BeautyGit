namespace BeautyGit.Core;

public enum WorktreeRemoteState
{
    InSync,
    LocalAhead,
    RemoteAhead,
    Missing,
    Unavailable,
}

public sealed record WorktreeRemoteCheck(WorktreeRemoteState State, string Tip = "", int RemoteOnly = 0)
{
    public bool CanDelete => State is WorktreeRemoteState.InSync or WorktreeRemoteState.LocalAhead;
}

public sealed partial class Repository
{
    // Check the actual upstream against the linked checkout, never the current tab's HEAD.
    public async Task<WorktreeRemoteCheck> CheckWorktreeRemote(WorktreeRemovalPlan plan, CancellationToken ct = default)
    {
        if (plan.Remote is not { } branch || plan.Local == null)
            return new(WorktreeRemoteState.Unavailable);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        try
        {
            // ls-remote uses the fetch endpoint. Don't approve deletion against a different push endpoint.
            if (await SingleRemoteAddress(branch.Remote, true, token) != plan.PushAddress || await SingleRemoteAddress(branch.Remote, false, token) != plan.PushAddress)
                return new(WorktreeRemoteState.Unavailable);
            var refs = await Run(["ls-remote", "--exit-code", "--refs", "--", branch.Remote, branch.Source], ct: token, background: true);
            if (refs.Code == 2)
                return new(WorktreeRemoteState.Missing);
            if (
                refs.Code != 0
                || Lines(refs.Output) is not [var row]
                || row.Split('\t') is not [var tip, var name]
                || name != branch.Source
                || tip.Length != plan.Tree.Head.Length
                || !tip.All(char.IsAsciiHexDigit)
            )
                return new(WorktreeRemoteState.Unavailable);
            if (tip == plan.Tree.Head)
                return new(WorktreeRemoteState.InSync, tip);

            // Download missing history without moving tracking refs, tags, or FETCH_HEAD.
            if ((await Run(["cat-file", "-e", tip + "^{commit}"], ct: token, background: true)).Code != 0)
            {
                var fetched = await Run(
                    [
                        "fetch",
                        "--no-write-fetch-head",
                        "--no-tags",
                        "--no-prune",
                        "--no-prune-tags",
                        "--no-recurse-submodules",
                        "--no-auto-maintenance",
                        "--refmap=",
                        "--",
                        branch.Remote,
                        branch.Source,
                    ],
                    ct: token,
                    background: true
                );
                if (fetched.Code != 0)
                    return new(WorktreeRemoteState.Unavailable);
            }
            var count = await Run(["rev-list", "--count", plan.Tree.Head + ".." + tip, "--"], ct: token, background: true);
            if (count.Code != 0 || !int.TryParse(count.Output.Trim(), out var remoteOnly))
                return new(WorktreeRemoteState.Unavailable);
            return new(remoteOnly == 0 ? WorktreeRemoteState.LocalAhead : WorktreeRemoteState.RemoteAhead, tip, remoteOnly);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or IOException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            ct.ThrowIfCancellationRequested();
            return new(WorktreeRemoteState.Unavailable);
        }
    }
}
