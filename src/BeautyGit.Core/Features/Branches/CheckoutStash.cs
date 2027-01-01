namespace BeautyGit.Core;

public sealed partial class Repository
{
    /// <summary>Git switch has no --autostash. Restore exactly our tracked snapshot, including the index.</summary>
    public async Task CheckoutWithStash(Snapshot state, Func<Task> checkout, CancellationToken ct = default)
    {
        if (!state.Changes.Any(c => c.Index != '?'))
        {
            await checkout();
            return;
        }
        var name = Strings.BeautyGitSwitchBranch + Guid.NewGuid().ToString("N");
        await PushStash(state, name, includeUntracked: false, ct: ct);
        var entry = (await ReadStashes(ct)).FirstOrDefault(e => e.Subject.EndsWith(name, StringComparison.Ordinal) && e.Parents.FirstOrDefault() == state.Head);
        if (entry == null)
            throw new InvalidOperationException(Strings.CouldNotVerifyTheNewStashCheckout);

        var switched = false;
        try
        {
            await ValidateHead(state.Branch, state.Head!, ct);
            await checkout();
            switched = true;
        }
        finally
        {
            // A failed checkout usually leaves HEAD intact. Never restore on an unexpected branch.
            if (!ct.IsCancellationRequested)
            {
                try
                {
                    if (!switched)
                        await ValidateHead(state.Branch, state.Head!, ct);
                    (await Run(["stash", "apply", "--quiet", "--index", entry.Id], ct: ct)).Require();
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException(
                        (switched ? Strings.SwitchedBranches : Strings.CheckoutDidNotFinish) + Strings.CouldNotFullyRestoreLocalChangesKept(entry.Id[..8]) + ex.Message,
                        ex
                    );
                }
                await DropStash(entry, ct);
            }
        }
    }
}
