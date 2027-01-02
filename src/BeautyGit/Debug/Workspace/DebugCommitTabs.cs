#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckCommitTabs(string output, Repository a, string bare, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk, Action<bool, string> check)
    {
        var b = await Repository.Init(Path.Combine(output, "Second"));
        await b.SetIdentity("林雨", "test@example.invalid");
        async Task<string> Git(Repository source, params string[] args) => (await Runner.Run(source.Root, GitInstallation.Executable, args)).Require().Trim();
        async Task Stage(Repository source, string name)
        {
            File.WriteAllText(source.WorkPath(name), name);
            await source.Stage(null);
        }
        Element Find(string name, int index = 0) => walk(Root!.RootElement).Where(e => e.HasClass(name)).ElementAt(index);
        async Task Wait(Func<bool> ready, string label)
        {
            for (var i = 0; i < 400 && !ready(); i++)
                await Task.Delay(30);
            check(ready(), label);
            await Task.Delay(150);
        }
        async Task Switch(Repository target, bool keyboard = false)
        {
            if (keyboard)
            {
                foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                    Root!.Input.DispatchKey(new RawKeyEvent(type, PhysicalKey.Tab, KeyModifiers.Control, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), "Tab");
            }
            else
                Root!.Input.DispatchClick(Find("repoTab", tabs.IndexOf(target.Root)));
            await Wait(() => IsActiveTab(target.Root) && tabRead == null && busy == "", (keyboard ? "Ctrl+Tab" : "鼠标") + "切换到 " + target.Root);
        }
        var hooks = Directory.CreateDirectory(Path.Combine(output, "hooks")).FullName;
        await Git(a, "config", "core.hooksPath", hooks);
        await Git(b, "config", "commit.gpgsign", "false");
        await Git(b, "config", "core.hooksPath", Path.Combine(output, "nohooks"));
        // The test owns both repositories. Gate real Git commands without relying on network timing.
        void Gate(string name) =>
            File.WriteAllText(
                Path.Combine(hooks, name),
                "#!/bin/sh\ncd \"$(dirname \"$0\")\" || exit 1\n"
                    + $"touch {name}.started\nfor i in $(seq 1 400); do\n  if test -f {name}.go; then exit 0; fi\n  sleep 0.1\ndone\nexit 1\n"
            );
        bool Started(string name) => File.Exists(Path.Combine(hooks, name + ".started"));
        void Release(string name) => File.WriteAllText(Path.Combine(hooks, name + ".go"), "");
        await Stage(b, "b.txt");
        await Open(b.Root, "work");
        await Stage(a, "a.txt");
        await Open(a.Root, "work");
        await Refresh();
        Gate("pre-commit");
        Gate("pre-push");
        try
        {
            commit = "A first";
            Invalidate();
            await Task.Delay(350);
            Root!.Input.DispatchClick(Find("pushBtn"));
            await Wait(() => Started("pre-commit"), "A 正在执行提交钩子");
            var first = RunningTransfer(a.Root);
            check(first?.Submitting == SubmitAction.CommitAndPush && busy == "" && Find("pushBtn").AriaLabel == "提交中", "提交中只有 A 显示等待状态");
            check(!walk(Find("repoTab", 0)).Any(e => e.HasClass("tabProgress")), "前台提交保留仓库图标");
            Submit(false);
            check(RunningTransfer(a.Root) == first && transfers.Count(t => t.Running) == 1, "禁止重复提交");
            await Switch(b);
            check(walk(Find("repoTab", 0)).Any(e => e.HasClass("tabProgress")) && !Find("submitBtn").HasClass("pendingAction"), "A 标签显示进度，B 的按钮独立");
            Find("commitInput").Focus();
            Root.Input.DispatchTextInput("B first");
            await Task.Delay(200);
            await capture("commit-on-a");
            Root.Input.DispatchClick(Find("submitBtn"));
            await Wait(() => !Transferring(b.Root) && data!.Head != null && commit == "", "A 提交期间 B 可独立编辑并提交");
            check(await Git(b, "log", "-1", "--format=%s") == "B first" && Transferring(a.Root), "B 只提交自己的说明");
            commit = "B next";
            Release("pre-commit");
            await Wait(() => Started("pre-push"), "A 在后台进入推送钩子");
            check(IsActiveTab(b.Root) && commit == "B next" && draftStore.Read(a.Root) == CommitDraft.Empty, "后台提交只清除 A 草稿");
            HostWindow!.Resize(new Size(1080, 660));
            await Switch(a, keyboard: true);
            check(Find("pushBtn").AriaLabel == "推送中" && commit == "", "推送期间切回 A 显示原始进度");
            check(!walk(Find("repoTab", 0)).Any(e => e.HasClass("tabProgress")) && Find("pushAction").HasClass("pendingAction"), "切回仓库后进度从标签回到推送按钮");
            await capture("push-on-a");
            await Switch(b);
            Release("pre-push");
            await Wait(() => !Transferring(a.Root), "推送完成");
            check(IsActiveTab(b.Root) && commit == "B next" && toast?.Repository == a.Root && toast.Kind == ToastKind.Success, "推送完成提示归属 A，保留 B 焦点和草稿");
            check(
                await Git(a, "log", "-1", "--format=%s") == "A first" && await Git(a, "--git-dir", bare, "rev-parse", "main") == await Git(a, "rev-parse", "HEAD"),
                "远端收到 A 的提交"
            );
            await Switch(a);
            await Wait(() => data!.Ahead == 0 && data.Changes.Length == 0 && !walk(Find("repoTab", 0)).Any(e => e.HasClass("tabProgress")), "任务结束刷新 A 并移除加载动画");
            await Stage(a, "next.txt");
            await Refresh();
            commit = "Keep this";
            File.WriteAllText(Path.Combine(hooks, "pre-commit"), "#!/bin/sh\nsleep 2\nexit 1\n");
            Submit(false);
            await Switch(b);
            await Wait(() => !Transferring(a.Root), "后台提交失败后释放 A");
            check(toast?.Kind == ToastKind.Error && toast.Repository == a.Root && IsActiveTab(b.Root) && commit == "B next" && error == null, "失败通知不覆盖 B 草稿");
            await Switch(a);
            check(commit == "Keep this" && data!.Changes.Any(c => c.Staged), "失败保留 A 草稿和暂存区");
            File.WriteAllText(Path.Combine(hooks, "pre-commit"), "#!/bin/sh\nsleep 1\n");
            Submit(false);
            commit = "A next";
            await Wait(() => !Transferring(a.Root) && data!.Changes.Length == 0, "重新提交完成");
            check(commit == "A next" && await Git(a, "log", "-1", "--format=%s") == "Keep this", "只提交点击时的草稿，保留之后的新输入");
            ToggleAmend();
            await Wait(() => busy == "" && amend, "打开修补");
            Submit(false);
            RequestDismiss();
            check(dialog == null && !Transferring(a.Root) && commit == "A next", "取消修补保留草稿且不启动任务");
            Submit(false);
            Apply();
            check(dialog == null && busy == "" && Transferring(a.Root), "确认修补后可立即切换标签");
            await Switch(b);
            await Wait(() => !Transferring(a.Root), "后台修补完成");
            check(await Git(a, "log", "-1", "--format=%s") == "A next" && commit == "B next", "修补只写入 A");

            await Switch(a);
            await Stage(a, "push-retry.txt");
            await Refresh();
            commit = "Push retry";
            File.WriteAllText(Path.Combine(hooks, "pre-push"), "#!/bin/sh\nexit 1\n");
            Submit(true);
            await Switch(b);
            await Wait(() => !Transferring(a.Root), "后台推送被钩子拒绝");
            var failed = transfers.Single(t => t.Path == a.Root);
            check(failed.Failed && failed.FromCommit && failed.Retry != null && draftStore.Read(a.Root) == CommitDraft.Empty, "推送失败保留本地提交并允许单独重试推送");
            var head = await Git(a, "rev-parse", "HEAD");
            File.WriteAllText(Path.Combine(hooks, "pre-push"), "#!/bin/sh\nexit 0\n");
            failed.Retry!();
            await Wait(() => !Transferring(a.Root), "从 B 重试 A 的推送");
            check(
                IsActiveTab(b.Root) && commit == "B next" && await Git(a, "--git-dir", bare, "rev-parse", "main") == head && await Git(a, "rev-parse", "HEAD") == head,
                "重试不重复提交、不切换仓库、不改动 B 的草稿"
            );
            var c = await Repository.Init(Path.Combine(output, "Third"));
            var linkedPath = Path.Combine(output, "Linked");
            await a.CreateWorktree("linked", linkedPath, true);
            var linked = await Repository.Open(linkedPath);
            await Open(c.Root, "work");
            await Open(linked.Root, "work");
            await Open(b.Root, "work");
            await Switch(c, true);
            await Switch(linked, true);
            await Switch(a, true);
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(
                    new RawKeyEvent(type, PhysicalKey.Tab, KeyModifiers.Control | KeyModifiers.Shift, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)),
                    "Tab"
                );
            await Wait(() => IsActiveTab(linked.Root) && tabRead == null, "反向循环到末尾");
            ToggleTabPin(c.Root);
            await Switch(c, true);
            await Switch(a, true);
            HostWindow!.Resize(new Size(1440, 900));
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var file = "background-stage.txt";
            File.WriteAllText(a.WorkPath(file), "only A");
            ChangeFiles("暂存文件", async source =>
            {
                await gate.Task;
                await source.Stage(null);
            });
            var staged = RunningTransfer(a.Root)!;
            check(staged.Running && busy == "", "暂存只锁定原仓库");
            await Switch(linked);
            check(WriteBlocked(linked.Root) && !WriteBlocked(b.Root), "关联工作树共享写保护，独立仓库仍可操作");
            await Switch(b);
            await capture("background-stage");
            gate.SetResult();
            await staged.Completion;
            check(
                IsActiveTab(b.Root) && commit == "B next" && await Git(a, "diff", "--cached", "--name-only") == file && await Git(b, "diff", "--cached", "--name-only") == "",
                "后台暂存只写入 A，不抢 B 焦点"
            );
            await Switch(a);
            var genGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            StartGeneration(a, async (job, ct) =>
            {
                await genGate.Task.WaitAsync(ct);
                SaveGeneratedDraft(job, "A generated", ("已生成提交草稿", null));
            });
            var generating = ActiveGeneration!;
            await Switch(b);
            genGate.SetResult();
            await generating.Completion;
            check(commit == "B next" && draftStore.Read(a.Root).Message == "A generated", "后台生成写入 A 的草稿，保留 B");
            await Switch(a);
            check(commit == "A generated", "切回恢复 AI 草稿");
            var editGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            StartGeneration(a, async (job, ct) =>
            {
                await editGate.Task.WaitAsync(ct);
                SaveGeneratedDraft(job, "stale", ("已生成提交草稿", null));
            });
            var editing = ActiveGeneration!;
            commit = "manual";
            editGate.SetResult();
            await editing.Completion;
            check(commit == "manual" && editing.Warning, "生成期间保留后输入的内容");
            var readGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            QueryRepository(async ct =>
            {
                try
                {
                    await readGate.Task.WaitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    cancelled.SetResult();
                    throw;
                }
            });
            await Switch(b);
            await Wait(() => cancelled.Task.IsCompleted && IsActiveTab(b.Root), "切换时取消旧仓库的查询");
        }
        finally
        {
            Release("pre-commit");
            Release("pre-push");
        }
    }
}
#endif
