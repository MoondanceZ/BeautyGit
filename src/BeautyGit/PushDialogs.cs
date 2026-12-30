namespace BeautyGit;

public sealed partial class MainPage
{
    static string PullLabel(PullMode mode) =>
        mode switch
        {
            PullMode.Rebase => "变基 Rebase",
            PullMode.Merge => "合并 Merge",
            _ => "仅快进 FF-only",
        };

    Node UpdateMethods(PullMode mode, Action<PullMode> select, bool retry = false)
    {
        Node Method(PullMode value, string key) => Strategy(key, PullLabel(value), mode == value, () => Update(() => select(value)));
        return Box("line opMethods pullMethods", Method(PullMode.Rebase, "pullRebase"), Method(PullMode.Merge, "pullMerge"), retry ? null : Method(PullMode.FastForward, "pullFF"));
    }

    static string UpdateHint(PullMode mode) =>
        mode switch
        {
            PullMode.Merge => "能快进时直接快进，分叉时创建合并提交，保留双方历史。",
            PullMode.Rebase => "把本地独有的提交重放到远程最新提交之后，提交 ID 会改变。",
            _ => "仅在可以快进时更新本地分支，遇到分叉时停止。",
        };

    static string RejectionHint(PushRejectionMode mode) =>
        mode switch
        {
            PushRejectionMode.Rebase => "远程有新提交时，自动变基并重试一次推送。变基会改写本地提交。",
            PushRejectionMode.Merge => "远程有新提交时，自动合并并重试一次推送。分叉时会生成合并提交。",
            PushRejectionMode.Stop => "远程有新提交时停止推送，保留本地提交，等待你手动更新。",
            _ => "远程有新提交时，先询问你要变基、合并还是取消推送。",
        };

    PushRejectionMode CurrentPushPolicy => prefs.Sync.RejectionFor(prefs.PullFor(repo?.Root));

    Node? PushPolicyHint()
    {
        var policy = CurrentPushPolicy;
        if (policy == PushRejectionMode.Ask || prefs.Sync.RejectedPush == PushRejectionMode.Stop)
            return null;
        string hint = policy == PushRejectionMode.Stop ? "本仓库仅允许快进。远程有新提交时将停止推送。" : RejectionHint(policy);
        return Box("line", Icon(L.Info, 15, "muted"), T(hint, "small muted grow wrap"));
    }

    Task SendPush(PushOptions options, bool committed = false, bool allowUpdate = true)
    {
        var mode = CurrentPushPolicy;
        bool eligible =
            allowUpdate
            && options.Local == data!.Branch
            && data.Rebase == null
            && data.LocalRefs.TryGetValue(options.Local, out var local)
            && local.TracksRemote
            && local.Remote == options.Remote
            && local.RemoteBranch == "refs/heads/" + options.Destination
            && !options.SetUpstream
            && !options.IncludeTags
            && options.Lease == null
            && mode != PushRejectionMode.Stop;
        var source = repo!;
        bool stash = prefs.Sync.AutoStash;
        StartTransfer(source.Root, "推送", async (job, ct) =>
        {
            RejectedPush? pending = null;
            try
            {
                if (eligible)
                    pending = await source.PushOrRequestUpdate(options, ct);
                else
                    await source.Push(options, ct);
            }
            catch (Exception ex) when (committed && ex is not OperationCanceledException)
            {
                throw new InvalidOperationException("本地提交已成功，推送未完成。" + ex.Message, ex);
            }
            if (pending == null)
                return committed ? "提交并推送成功" : "推送成功";
            if (mode == PushRejectionMode.Ask)
            {
                job.Warning = true;
                job.Review = () => AskPushUpdate(pending, committed);
                return "远程分支有新提交，请选择更新方式";
            }
            return await UpdatePush(source, job, pending, mode == PushRejectionMode.Merge ? PullMode.Merge : PullMode.Rebase, stash, ct);
        });
        return Task.CompletedTask;
    }

    void AskPushUpdate(RejectedPush rejected, bool committed)
    {
        var o = rejected.Options;
        var method = prefs.PullFor(repo?.Root) == PullMode.Merge ? PullMode.Merge : PullMode.Rebase;
        bool remember = false,
            stash = prefs.Sync.AutoStash;
        Show(
            "远程分支有新提交",
            () =>
                Box(
                    "form opForm",
                    Box("column planRefs", FlowRef("本地分支", o.Local, o.LocalTip), FlowRef("远程上游", o.Remote + "/" + o.Destination, remote: true)),
                    T("本地提交已保留。更新成功后会重试一次推送，遇到冲突会停在工作区。", "small wrap"),
                    Field("更新方式", UpdateMethods(method, v => method = v, true)),
                    T(UpdateHint(method), "small wrap muted"),
                    Box(
                        "column opChecks",
                        Option("retryStash", "本次自动储藏并恢复已跟踪文件的修改", stash, () => Update(() => stash = !stash)),
                        Option("rememberRetry", "记住更新方式，以后所有仓库都自动更新并重试", remember, () => Update(() => remember = !remember))
                    )
                ),
            "更新并推送",
            async () =>
            {
                if (remember)
                {
                    if (failedSettings)
                        throw new InvalidOperationException("无法保存设置。请取消勾选「记住更新方式」后重试。");
                    var previous = prefs.Sync;
                    prefs.Sync = previous with { RejectedPush = method == PullMode.Merge ? PushRejectionMode.Merge : PushRejectionMode.Rebase };
                    Save();
                    if (error != null)
                    {
                        prefs.Sync = previous;
                        throw new InvalidOperationException(error);
                    }
                }
                await RetryPush(rejected, method, stash, committed);
            }
        );
    }

    Task RetryPush(RejectedPush rejected, PullMode mode, bool stash, bool committed)
    {
        var source = repo!;
        StartTransfer(source.Root, "更新并推送", (job, ct) => UpdatePush(source, job, rejected, mode, stash, ct));
        return Task.CompletedTask;
    }

    static async Task<string> UpdatePush(Repository source, Transfer job, RejectedPush rejected, PullMode mode, bool stash, CancellationToken ct)
    {
        bool sent = await source.UpdateAndRetry(rejected, mode, stash, ct);
        job.Warning = !sent;
        if (!sent)
        {
            var state = await source.Load(ct);
            job.Details =
                state.Rebase != null ? "变基遇到冲突。请解决并暂存，继续变基后手动推送，或中止变基。"
                : state.Merging ? "合并遇到冲突。请解决并提交后手动推送，或中止合并。"
                : "恢复储藏的修改时遇到冲突，已停止推送。请检查工作区和储藏记录，再手动推送。";
        }
        return sent ? "已" + (mode == PullMode.Merge ? "合并" : "变基") + "并重新推送" : "推送已暂停，请在工作区处理冲突，检查储藏记录后手动推送";
    }
}
