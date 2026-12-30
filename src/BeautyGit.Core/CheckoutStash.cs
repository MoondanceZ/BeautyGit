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
        string name = "BeautyGit 切换分支 " + Guid.NewGuid().ToString("N");
        await PushStash(state, name, includeUntracked: false, ct: ct);
        var entry = (await ReadStashes(ct)).FirstOrDefault(e => e.Subject.EndsWith(name, StringComparison.Ordinal) && e.Parents.FirstOrDefault() == state.Head);
        if (entry == null)
            throw new InvalidOperationException("无法确认刚刚创建的储藏，已停止切换。请检查储藏列表。");

        bool switched = false;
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
                        (switched ? "已切换分支。" : "切换分支未完成。") + $"未能完整恢复本地修改，储藏 {entry.Id[..8]} 已保留。请检查工作区和储藏列表。" + ex.Message,
                        ex
                    );
                }
                await DropStash(entry, ct);
            }
        }
    }
}
