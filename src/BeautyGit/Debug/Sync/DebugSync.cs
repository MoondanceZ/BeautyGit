#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckSyncUi(string output, Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        void Check(bool ok, string text)
        {
            if (!ok)
                throw new InvalidOperationException(text + " / " + error + " / " + notice + " / " + title);
            File.AppendAllText(Path.Combine(output, "sync.log"), text + "\n");
        }
        async Task Tap(string cls)
        {
            await click(cls, 0);
            if (cls is "applyDialog" or "pushBtn")
                await WaitForTransfer();
        }
        async Task OpenPullOptions()
        {
            var point = Button("pullAction").BoundingRect.Center;
            var time = Environment.TickCount64;
            foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        type,
                        PointerType.Mouse,
                        1,
                        point,
                        PointerButtons.Right,
                        type == RawPointerEventType.Down ? PointerButtons.Right : PointerButtons.None,
                        KeyModifiers.None,
                        TimeSpan.FromMilliseconds(time += 45),
                        0,
                        0,
                        0,
                        false
                    )
                );
            await Idle();
            Check(dialog != null && title == Strings.PullBranch && !transfers.Any(t => t.Running), "右键仅打开拉取选项");
        }
        async Task WaitForTransfer()
        {
            for (
                var i = 0;
                i < 700 && (transfers.Any(t => t.Running) || dialog == null && (ActiveSnapshot?.NetworkChanged == true || tabRead != null || historySearch != null));
                i++
            )
                await Task.Delay(40);
            Check(!transfers.Any(t => t.Running), "后台同步已结束");
            await Task.Delay(150);
        }
        string LastPush()
        {
            lock (commands)
                return commands.Last(entry => entry.Name == "push").Options;
        }
        async Task Idle()
        {
            for (var i = 0; i < 600 && (busy != "" || tabRead != null); i++)
                await Task.Delay(50);
            if (error != null || busy != "")
                throw new InvalidOperationException(error ?? busy);
            await Task.Delay(200);
        }
        var bare = Path.Combine(output, "origin.git");
        var client = await Repository.Init(Path.Combine(output, "Aurora.UI"));
        async Task<string> Git(params string[] args) => (await Runner.Run(client.Root, GitInstallation.Executable, args)).Require().Trim();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.autocrlf", "false");
        await Git("config", "http.sslVerify", "true");
        await Git("config", "core.hooksPath", Path.Combine(output, "nohooks"));
        await client.SetIdentity("林雨", "dev@example.invalid");
        await Git("init", "--bare", "-b", "main", bare);
        await client.SaveRemote(null, "origin", bare);
        async Task StageFile(string file, string text)
        {
            File.WriteAllText(Path.Combine(client.Root, file), text + "\n");
            await client.Stage(null);
        }
        async Task<string> Advance(string message)
        {
            var id = await Git("commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", message);
            await Git("push", bare, id + ":refs/heads/main");
            return id;
        }
        var shared = string.Concat(Enumerable.Range(1, 40).Select(i => $"// 共同内容 {i}\n"));
        var originalTail = shared + "// end\n";
        await StageFile("app.cs", "// Aurora\n" + originalTail.TrimEnd('\n'));
        await client.Commit("初始化项目");
        await client.Push(new("main", "origin", "main", true));
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_DROPDOWNS") == "1")
        {
            await client.SaveRemote(null, "upstream", bare);
            await client.SaveRemote(null, "mirror", bare);
            foreach (var branch in new[] { "develop", "feature/search", "release/stable" })
            {
                await Git("branch", branch);
                await Git("update-ref", "refs/remotes/origin/" + branch, "HEAD");
            }
            await Open(client.Root);
            await CheckDropdowns(walk, capture, Check);
            return;
        }
        await Open(client.Root);
        Element Button(string name) => walk(Root!.RootElement).Single(e => e.HasClass(name));
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_COMMIT_TABS") == "1")
        {
            await CheckCommitTabs(output, client, bare, capture, walk, Check);
            return;
        }
        await Idle();
        foreach (var width in new[] { 1440, 1080 })
        {
            HostWindow!.Resize(new Size(width, width == 1440 ? 900 : 660));
            foreach (var language in new[] { UiLocale.English, UiLocale.Traditional, UiLocale.Simplified })
            {
                UiLocale.Use(language);
                Invalidate();
                await Idle();
                Check(Button("pullAction").AriaLabel == Strings.SyncDialogsPull && Button("pushAction").BoundingRect.Right < width, $"同步工具栏 {language} {width}");
                await OpenPullOptions();
                await capture($"pull-{language}-{width}");
                Check(Button("applyDialog").BoundingRect.Bottom <= HostWindow.ClientSize.Height, "拉取按钮在窗口内");
                await Tap("cancelDialog");
                Check(dialog == null && !transfers.Any(t => t.Running), "取消临时拉取不执行操作");
            }
        }
        await Git("branch", "--unset-upstream");
        await Refresh();
        await Tap("pullAction");
        Check(dialog != null && title == Strings.PullBranch, "没有上游时要求选择来源");
        await Tap("cancelDialog");
        await Git("branch", "--set-upstream-to=origin/main");
        await Refresh();
        await Idle();
        foreach (var action in new[] { "fetchAction", "pullAction", "shortcut" })
        {
            var button = action == "shortcut" ? "pullAction" : action;
            var before = Button(button).BoundingRect;
            var held = networkSlots.CurrentCount;
            for (var i = 0; i < held; i++)
                await networkSlots.WaitAsync();
            try
            {
                if (action == "shortcut")
                {
                    foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                        Root!.Input.DispatchKey(
                            new RawKeyEvent(type, PhysicalKey.KeyL, KeyModifiers.Control | KeyModifiers.Alt, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)),
                            "L"
                        );
                }
                else
                    await Tap(button);
                await Idle();
                Check(
                    dialog == null
                        && Button(button).HasClass("pendingAction")
                        && Button(button).BoundingRect == before
                        && walk(Button(button)).Any(e => e.HasClass("actionRing"))
                        && !walk(Button("repoTab")).Any(e => e.HasClass("tabProgress"))
                        && Button("pushAction").HasClass("unavailable"),
                    action + " 原位显示进度，保留标签图标"
                );
                await Tap("pushAction");
                Check(dialog == null && transfers.Count(t => t.Running) == 1, "禁用互斥的推送操作");
                await capture(action);
            }
            finally
            {
                networkSlots.Release(held);
            }
            await WaitForTransfer();
            Check(!transfers[0].Failed && !Button(button).HasClass("pendingAction"), action + " 结束后恢复图标");
        }
        async Task AddRemote(string name, bool uncheck = false)
        {
            RemoteEditor(null);
            await Idle();
            var modal = walk(Root!.RootElement).Single(e => e.HasClass("modal"));
            var fields = walk(modal).OfType<InputElement>().ToArray();
            fields[0].Focus();
            Root.Input.DispatchTextInput(name);
            fields[1].Focus();
            Root.Input.DispatchTextInput(bare);
            if (uncheck)
                await Tap("fetchAfterEdit");
            await Tap("applyDialog");
            Check(dialog == null && data!.Remotes.Contains(name), "保存远程仓库 " + name);
        }
        await AddRemote("mirror");
        Check(await Git("rev-parse", "refs/remotes/mirror/main") == data!.Head, "添加远程仓库后默认获取远程分支");
        await AddRemote("backup", uncheck: true);
        async Task<bool> NoBackupRefs() => await Git("for-each-ref", "--format=%(refname)", "refs/remotes/backup/") == "";
        Check(await NoBackupRefs(), "取消勾选后只保存远程配置");
        RemoteEditor("backup");
        await Idle();
        await Tap("applyDialog");
        Check(dialog == null && await NoBackupRefs(), "编辑远程仓库时默认不获取分支");
        await Git("remote", "remove", "backup");
        await Git("remote", "remove", "mirror");
        var leaseTip = await Advance("远程待替换的提交");
        await Git("fetch", "origin");
        await Refresh();
        PushCurrent();
        await Tap("pushForce");
        await Tap("cancelDialog");
        Check(dialog == null && await Git("--git-dir", bare, "rev-parse", "main") == leaseTip, "取消安全强推保留远程提交");

        HostWindow!.Resize(new Size(1080, 660));
        await LocateBranch("origin/main", lifetime.Token, remote: true);
        await Idle();
        Check(ViewedCommit == leaseTip, "强推前选中将被替换的远程提交");
        PushCurrent();
        await Tap("pushForce");
        Check(accept == "安全强推", "勾选安全强推后显示对应的执行按钮");
        await Tap("applyDialog");
        Check(
            dialog == null && LastPush().Contains("--force-with-lease") && await Git("--git-dir", bare, "rev-parse", "main") == data!.Head,
            "安全强推一次点击即更新远程分支，无二次确认"
        );
        Check(data!.RemoteByName("origin/main")?.Tip == data.Head && data.Ahead == 0 && data.Behind == 0, "强推后远程跟踪分支和同步计数已更新");
        Check(
            !HistoryRows.Any(row => row.Id == leaseTip)
                && HistoryRows.Single(row => row.Id == data.Head).Labels.Any(label => label.Reference == "refs/remotes/origin/main")
                && ViewedCommit == data.Head,
            "强推后无需手动刷新即可移除旧远程提交并定位新的分支头"
        );

        await StageFile("readme.md", "Aurora");
        page = "work";
        commit = "补充项目介绍";
        await Refresh();
        await Idle();
        var pushButton = Button("pushBtn");
        var pushBounds = pushButton.BoundingRect;
        // Holding all network slots must not block the local commit.
        var slots = networkSlots.CurrentCount;
        for (var i = 0; i < slots; i++)
            await networkSlots.WaitAsync();
        try
        {
            Root!.Input.DispatchClick(pushButton);
            Check(busy == "" && RunningTransfer(client.Root)?.Submitting == SubmitAction.CommitAndPush, "提交并推送只标记发起仓库");
            for (var i = 0; i < 300 && RunningTransfer(client.Root)?.Submitting != null; i++)
                await Task.Delay(40);
            await Idle();
            var pending = Button("pushBtn");
            Check(
                commit == ""
                    && pending.AriaLabel == "等待中"
                    && pending.BoundingRect == pushBounds
                    && walk(pending).Any(e => e.HasClass("actionRing"))
                    && Button("submitBtn").HasClass("unavailable"),
                "本地提交完成后原按钮在等待推送时保持加载状态和尺寸"
            );
        }
        finally
        {
            if (slots > 0)
                networkSlots.Release(slots);
        }
        await WaitForTransfer();
        Check(!Button("pushBtn").HasClass("pendingAction"), "推送完成后恢复提交按钮");
        Check(
            dialog == null && commit == "" && await Git("log", "-1", "--format=%s") == "补充项目介绍" && await Git("--git-dir", bare, "rev-parse", "main") == data!.Head,
            "点击提交并推送直接更新远程分支"
        );
        HostWindow!.Resize(new Size(1440, 900));
        page = "history";
        await Refresh();
        PullDialog();
        await Idle();
        await Tap("remoteChoice");
        await Tap("planRefs");
        Check(dropdown == Dropdown.None && title == "拉取分支" && dialog != null, "点击外部只收起远程仓库列表");
        await Tap("pickDestination");
        var picker = walk(Root!.RootElement).Single(e => e.HasClass("opPicker"));
        Root.Input.DispatchClick(walk(picker).Single(e => e.HasClass("searchInput")));
        await Idle();
        Check(dropdown == Dropdown.Destination, "点击分支搜索框不收起列表");
        await Tap("remoteChoice");
        Check(dropdown == Dropdown.Remote, "切换下拉时只保留当前列表");
        await Tap("choice");
        Check(dropdown == Dropdown.None, "选中远程仓库后收起列表");
        Dismiss();
        PushCurrent();
        await Idle();
        await Tap("localSource");
        await Tap("pickDestination");
        await Tap("remoteChoiceRow");
        Check(dropdown == Dropdown.None && title == "推送分支" && dialog != null, "从本地分支切换至目标分支并选中");
        await Tap("localSource");
        await Tap("targetInfo");
        Check(dropdown == Dropdown.None, "点击外部收起本地分支列表");
        Dismiss();
        Settings();
        await Task.Delay(180);
        await Tap("prefsTab1");
        await Tap("gitSslfalse");
        await Tap("gitEoltrue");
        await Tap("gitEolinput");
        await Tap("prefsTab0");
        try
        {
            await Tap("savePrefs");
        }
        catch (Exception) when (error?.Contains("先确认关闭 HTTPS") == true) { }
        Check(
            InPreferences && error != null && await Git("config", "--local", "http.sslVerify") == "true" && await Git("config", "--local", "core.autocrlf") == "false",
            "从其他页保存时仍要求确认关闭证书验证，校验失败不写入"
        );
        await capture("ssl-warning");
        await Tap("confirmInsecure");
        Check(await Git("config", "--local", "http.sslVerify") == "true", "勾选风险确认不会直接修改仓库");
        await Tap("gitSsltrue");
        await Tap("ignoreCr");
        await capture("git");
        await Tap("prefsTab4");
        await Tap("onRejectFollowPull");
        await Tap("syncTimerCheck");
        await Tap("syncPrune");
        await Tap("syncSubmodules");
        await Tap("syncStash");
        await Tap("syncBranchStash");
        await Tap("pullRebase");
        await capture("sync");
        HostWindow!.Resize(new Size(1080, 660));
        await capture("compact-sync");
        Check(
            !prefs.IgnoreCrAtEol && Preferences.Load(SettingsPath).Sync == new SyncPreferences() && await Git("config", "--local", "core.autocrlf") == "false",
            "切页和调整窗口大小不写入草稿"
        );
        await Tap("onRejectAsk");
        await Tap("savePrefs");
        Check(data?.LocalConfig.AutoCrlf == "input" && prefs.IgnoreCrAtEol && data.LocalConfig.SslVerify == "true", "从同步页统一保存配置页和同步页的修改");
        Check(
            prefs.Sync is { AutoFetch: true, AutoStash: true, AutoStashBranches: true, Prune: true, CheckSubmodules: true, DefaultPull: PullMode.Rebase }
                && Preferences.Load(SettingsPath).Sync == prefs.Sync
                && InPreferences
                && toast?.Kind == ToastKind.Success,
            "保存后停留在设置并可重新读取"
        );
        await Tap("prefsTab1");
        await Idle();
        await capture("compact-git");
        Dismiss();
        HostWindow!.Resize(new Size(1440, 900));
        var initial = data!.Head;
        var first = await Advance("完善搜索条件");
        commit = "添加筛选按钮";
        nextRemoteFetch = 0;
        for (var i = 0; i < 400 && data.Behind == 0; i++)
            await Task.Delay(70);
        Check(data.Behind == 1 && data.Head == initial && commit == "添加筛选按钮", "定时获取后刷新领先与落后数量，保留当前分支和草稿");
        await Git("remote", "set-url", "origin", Path.Combine(output, "missing.git"));
        try
        {
            await FetchWhileIdle(repo!, lifetime.Token);
            Check(toast is { Kind: ToastKind.Error, Message: "定时获取失败，请手动获取以查看详情" } && notice == "", "定时获取失败在顶部提示并清除旧的获取状态");
        }
        finally
        {
            await Git("remote", "set-url", "origin", bare);
        }
        await StageFile("search.cs", "// filter");
        page = "work";
        await Refresh();
        Invalidate();
        await Task.Delay(280);
        await Tap("pushBtn");
        Check(title == "远程分支有新提交" && dialog != null && commit == "" && data.Ahead == 1 && data.Behind == 1, "提交并推送遇到远程更新时询问");
        Check(LastPush().Contains("--recurse-submodules=check"), "提交并推送沿用子模块检查选项");
        await Tap("rememberRetry");
        await capture("rejected");
        await Tap("applyDialog");
        Check(
            data.Ahead == 0 && data.Behind == 0 && await Git("rev-parse", "HEAD^") == first && Preferences.Load(SettingsPath).Sync.RejectedPush == PushRejectionMode.Rebase,
            "记住变基并成功重试推送"
        );
        var second = await Advance("更新界面文案");
        await StageFile("list.cs", "// list");
        await client.Commit("显示搜索结果");
        await Refresh();
        PushCurrent();
        await Task.Delay(240);
        await Tap("applyDialog");
        Check(dialog == null && data.Ahead == 0 && data.Behind == 0 && await Git("rev-parse", "HEAD^") == second, "普通推送沿用已记住的更新方式");
        Check(LastPush().Contains("--recurse-submodules=check"), "普通推送和重试保留子模块检查选项");
        page = "history";
        await Refresh();
        await capture("pushed");

        var remoteTip = await Advance("调整搜索排序");
        await StageFile("filters.cs", "// filters");
        await client.Commit("保存筛选条件");
        await Refresh();
        Invalidate();
        var localTip = data.Head;
        await Task.Delay(180);
        await OpenPullOptions();
        await Tap("pullFF");
        try
        {
            await Tap("applyDialog");
        }
        catch (Exception) when (error != null) { }
        Check(
            transfers[0].Failed && toast?.Kind == ToastKind.Error && dialog == null && data.Head == localTip && Preferences.Load(SettingsPath).RepositoryPull(client.Root) == null,
            "分叉时仅快进失败，不写入仓库默认方式"
        );
        Dismiss();
        await Task.Delay(180);
        await OpenPullOptions();
        await Tap("pullMerge");
        await capture("pull-merge");
        await Tap("applyDialog");
        Check(
            dialog == null
                && await Git("rev-parse", "HEAD^1") == localTip
                && await Git("rev-parse", "HEAD^2") == remoteTip
                && Preferences.Load(SettingsPath).RepositoryPull(client.Root) == null
                && prefs.Sync.DefaultPull == PullMode.Rebase,
            "临时合并不改写全局和本仓库的默认方式"
        );
        await client.Push(new("main", "origin", "main"));
        PreferencesPage(4);
        await Idle();
        await Tap("repoPullMerge");
        await Tap("savePrefs");
        await Tap("closePrefs");
        PreferencesPage(4);
        await Idle();
        await Tap("repoPullInherit");
        await Tap("cancelPrefs");
        await Tap("discardPrefs");
        Check(Preferences.Load(SettingsPath).RepositoryPull(client.Root) == PullMode.Merge, "取消设置保留仓库覆盖");
        PreferencesPage(4);
        await Idle();
        await Tap("onRejectFollowPull");
        await Tap("repoPullFastForward");
        await Tap("savePrefs");
        await Tap("closePrefs");
        remoteTip = await Advance("更新默认排序");
        await StageFile("sort.cs", "// sorter");
        await client.Commit("添加排序");
        await Refresh();
        localTip = data.Head;
        PushCurrent();
        await Task.Delay(220);
        try
        {
            await Tap("applyDialog");
        }
        catch (Exception) when (error != null) { }
        Check(
            transfers[0].Failed
                && toast?.Kind == ToastKind.Error
                && CurrentPushPolicy == PushRejectionMode.Stop
                && data.Head == localTip
                && await Git("--git-dir", bare, "rev-parse", "main") == remoteTip,
            "仅快进时拒绝推送不会改变任一侧历史"
        );
        Dismiss();
        PreferencesPage(4);
        await Idle();
        await Tap("repoPullMerge");
        await capture("sync-override");
        await Tap("savePrefs");
        await Tap("closePrefs");
        Check(Preferences.Load(SettingsPath).RepositoryPull(client.Root) == PullMode.Merge, "设置页能为当前仓库单独指定合并");
        PushCurrent();
        await Task.Delay(220);
        await Tap("applyDialog");
        Check(
            data.Ahead == 0 && data.Behind == 0 && await Git("rev-parse", "HEAD^2") == remoteTip && await Git("--git-dir", bare, "rev-parse", "main") == data.Head,
            "推送被拒后按本仓库默认合并并重试"
        );
        PreferencesPage(4);
        await Idle();
        await Tap("repoPullInherit");
        await Tap("savePrefs");
        await Tap("closePrefs");
        Check(Preferences.Load(SettingsPath).RepositoryPull(client.Root) == null && CurrentPushPolicy == PushRejectionMode.Rebase, "恢复跟随全局后拉取和推送都使用变基");
        remoteTip = await Advance("整理筛选项");
        await StageFile("items.cs", "// items");
        await client.Commit("显示筛选项");
        await Refresh();
        localTip = data.Head;
        await Tap("pullAction");
        await WaitForTransfer();
        Check(
            dialog == null && data.Head != localTip && await Git("rev-parse", "HEAD^") == remoteTip && await Git("rev-list", "--count", remoteTip + "..HEAD") == "1",
            "从上游一键拉取直接使用全局变基方式"
        );
        PushCurrent();
        await Task.Delay(220);
        await Tap("pushCheck");
        await Tap("applyDialog");
        Check(!LastPush().Contains("--recurse-submodules=check") && prefs.Sync.CheckSubmodules, "本次推送可以临时取消子模块检查");

        var longLine = string.Concat(Enumerable.Repeat("任务索引里的长文本需要自动换行。", 10));
        await StageFile("app.cs", "// remote " + longLine + "\n" + shared + "// remote end");
        var conflicting = await Git("commit-tree", await Git("write-tree"), "-p", "HEAD", "-m", "更新远程配置");
        await Git("push", bare, conflicting + ":refs/heads/main");
        await StageFile("app.cs", "// local " + longLine + "\n" + shared + "// local end");
        await client.Commit("调整本地配置");
        await Refresh();
        PushCurrent();
        await Task.Delay(250);
        await Tap("applyDialog");
        Check(
            dialog == null
                && InWork
                && data.Rebase != null
                && data.Changes.Any(c => c.Conflict)
                && toast?.Kind == ToastKind.Warning
                && toast.Details?.Contains("变基遇到冲突") == true
                && await Git("--git-dir", bare, "rev-parse", "main") == conflicting,
            "冲突时显示工作区并保留远程提交"
        );
        await capture("sync-conflict");
        await PreviewChange(data.Changes.Single(c => c.Conflict));
        Invalidate();
        await Idle();
        Element[] Controls(string cls) => walk(Root!.RootElement).Where(x => x.HasClass(cls)).ToArray();
        bool Located(int i)
        {
            var view = Controls("editorScroll").Single().BoundingRect;
            var header = Controls("middle")[i];
            return header.HasClass("activeConflict") && header.BoundingRect.Top >= view.Top && header.BoundingRect.Bottom <= view.Bottom;
        }
        var range = merge!.Ranges.First(r => r.Conflict);
        await Tap("nextConflict");
        Check(merge.Pending == 2 && Located(0) && Controls("pendingConflicts").Length == 1, "向下定位首个未处理冲突并显示警告色");
        await Tap("prevConflict");
        Check(Located(1) && !merge.CanUndo, "向上循环到末尾冲突，跳转不写入撤销记录");
        await click("ignoreSide", 2);
        await click("ignoreSide", 2);
        await Tap("nextConflict");
        Check(Located(0) && merge.Pending == 1, "跳过已处理的冲突");
        await Tap("takeSide");
        var singleHeight = Controls("result")[0].BoundingRect.Height;
        Check(Controls("pick").Length == 2 && merge.Pending == 1, "仅未处理的一侧保留采用和忽略");
        await Tap("takeSide");
        Check(Controls("pick").Length == 0 && merge.Pending == 0 && merge.Result == range.Left + range.Right + originalTail, "双边采用保留两侧全文并收起操作");
        Check(Controls("result")[0].BoundingRect.Height > singleHeight + prefs.Fonts.CodeSize * 2, "合并结果随长行折行增高");
        Check(Controls("pendingConflicts").Length == 0 && Controls("conflictJump").Count(e => e.HasClass("disabled")) == 2, "冲突清零时停用两个跳转按钮");
        await Tap("resetRange");
        await Tap("prevConflict");
        Check(Controls("pick").Length == 4 && merge.Pending == 1 && merge.Result == range.Base + originalTail && Located(0), "重置冲突块恢复跳转、两侧操作和原文");
        merge = null;
        await client.ResumeRebase(data.Rebase!, RebaseAction.Abort);
    }
}
#endif
