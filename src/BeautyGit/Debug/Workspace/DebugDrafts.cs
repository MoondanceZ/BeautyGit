#if DEBUG
using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckDraftUi(string output, string phase, Func<Element, IEnumerable<Element>> walk)
    {
        var a = Path.Combine(output, "Client", "App");
        var b = Path.Combine(output, "Server", "App");
        var log = Path.Combine(output, phase + ".log");
        File.WriteAllText(log, "");
        void Check(bool ok, string text)
        {
            if (!ok || error != null)
                throw new Exception(text + " / " + repo?.Root + " / " + error);
            File.AppendAllText(log, text + "\n");
        }
        Check(tabs.SequenceEqual([a, b]) && IsActiveTab(a) && data != null, "Two repositories with the same name");
        async Task ClickTab(int index)
        {
            var target = walk(Root!.RootElement).Where(e => e.Classes.Contains("repoTab")).ElementAt(index);
            Root.Input.DispatchClick(target);
            while (busy != "" || tabRead != null || singleRequest != null)
                await Task.Delay(1);
            var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Root.RequestAfterLayout(() => frame.TrySetResult());
            Invalidate();
            await frame.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (!IsActiveTab(tabs[index]) || error != null)
                throw new Exception("Switch failed " + error);
        }
        if (phase.StartsWith("idle-"))
        {
            async Task Measure(int index, string label)
            {
                var start = commands.Count;
                var sw = Stopwatch.StartNew();
                var target = walk(Root!.RootElement).Where(e => e.Classes.Contains("repoTab")).ElementAt(index);
                Root.Input.DispatchClick(target);
                for (var i = 0; (!IsActiveTab(tabs[index]) || busy != "" || tabRead != null) && i < 3000; i++)
                    await Task.Delay(3);
                var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Root.RequestAfterLayout(() => frame.TrySetResult());
                Invalidate();
                await frame.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var history = sw.ElapsedMilliseconds;
                while (singleRequest != null)
                    await Task.Delay(2);
                Check(
                    IsActiveTab(tabs[index])
                        && data!.History.Length == 75
                        && details != null
                        && data.History[0].Subject.Contains(index == 0 ? "Client" : "Server", StringComparison.OrdinalIgnoreCase),
                    $"{label}: history {history}ms, details {sw.ElapsedMilliseconds}ms, {commands.Count - start} logged Git calls"
                );
                await Task.Delay(550);
            }
            await Measure(1, "First open");
            await Measure(0, "Return A");
            await Measure(1, "Return B");
            Check(true, "Waiting 122s at " + DateTime.Now.ToString("T"));
            await Task.Delay(122000);
            await Measure(0, "Idle A");
            await Measure(1, "Idle B");
            await Measure(0, "Return A");
            return;
        }
        if (phase.StartsWith("speed"))
        {
            List<long> samples = [];
            for (var i = 0; i < 12; i++)
            {
                var count = commands.Count;
                var timer = Stopwatch.StartNew();
                await ClickTab(1 - i % 2);
                var ms = timer.ElapsedMilliseconds;
                if (i >= 2)
                    samples.Add(ms);
                Check(
                    data!.History.Length == 75
                        && details != null
                        && data.History[0].Subject.Contains(i % 2 == 0 ? "Server" : "Client", StringComparison.OrdinalIgnoreCase)
                        && data.Upstream == "origin/main"
                        && data.Ahead >= 1,
                    $"Switch {i + 1}: {ms}ms, {commands.Count - count} logged Git calls"
                );
                await Task.Delay(550);
            }
            samples.Sort();
            Check(true, $"Median {(samples[4] + samples[5]) / 2.0}ms");
            return;
        }
        var titleA = "fix(client): 调整布局 " + new string('长', 100);
        const string titleB = "feat(server): 保存草稿";
        const string bodyB = "第一行\n\n  另一行";
        var disk = new CommitDraftStore(SettingsPath);
        async Task WaitIdle()
        {
            while (busy != "" || tabRead != null || singleRequest != null || Transferring(a) || ActiveSnapshot?.NetworkChanged == true)
                await Task.Delay(30);
            await Task.Delay(120);
        }
        void InputText(string css, string text)
        {
            var el = walk(Root!.RootElement).Single(x => x.Classes.Contains(css));
            el.Focus();
            Root.Input.DispatchTextInput(text);
        }
        async Task WorkTab()
        {
            Root!.Input.DispatchClick(walk(Root.RootElement).Where(e => e.Classes.Contains("nav")).ElementAt(1));
            await WaitIdle();
        }
        if (phase == "create")
        {
            commit = "";
            await WorkTab();
            InputText("commitInput", titleA + "\n初稿");
            await Task.Delay(600);
            Check(disk.Read(a).Message == titleA + "\n初稿", "Long message autosaves without inserting a blank line");
            await ClickTab(1);
            commit = titleB + "\n\n" + bodyB;
            await ClickTab(0);
            Check(disk.Read(b) == new CommitDraft(titleB, bodyB) && commit == titleA + "\n初稿", "Switch flushes generated multiline draft and restores typed draft");
            CloseTab(b);
            await WaitIdle();
            await Open(b);
            await WaitIdle();
            Check(commit == titleB + "\n\n" + bodyB, "Reopening a closed tab restores its draft");
            await ClickTab(0);
            await WorkTab();
            commit = titleA + "\n最后一次输入";
            // No delay before the real window closes.
            return;
        }
        if (phase == "restart")
        {
            Check(page == "work" && commit == titleA + "\n最后一次输入", "Close before the debounce expires still saves the last input");
            Check(disk.Read(b) == new CommitDraft(titleB, bodyB), "Other repository survives restart");
            if (data!.Changes.Length != 0 || data.Email != "local@example.invalid")
                throw new Exception("Unexpected test repository");
            var priorHistory = data.History;
            await ClickTab(1);
            Check(commit == titleB + "\n\n" + bodyB, "Separate draft after relaunch");
            var testFile = "draft-test-" + Guid.NewGuid().ToString("N") + ".cs";
            File.WriteAllText(Path.Combine(a, testFile), "// fixture\n");
            await Task.Delay(200);
            await ClickTab(0);
            Check(data!.Changes.Single().Path == testFile, "External changes invalidate a cached tab");
            Check(data.History == priorHistory, "Plain file edits reuse unchanged history");
            await WorkTab();
            await repo!.Stage(data.Changes.Single());
            await Refresh();
            await repo.Unstage(data.Changes.Single());
            Submit(false);
            Check(busy == "" && RunningTransfer(a)?.Submitting == SubmitAction.Commit, "Local commit marks only the submitting repository");
            await WaitIdle();
            if (toast is not { Kind: ToastKind.Error } || toast.Repository != a)
                throw new Exception("Expected git commit failure after external unstage");
            Check(!Transferring(a) && disk.Read(a).Message == commit && commit.StartsWith(titleA), "Rejected commit restores the button and preserves the draft");
            await repo.Stage(data.Changes.Single());
            await Refresh();
            Submit(false);
            await WaitIdle();
            Check(commit == "" && disk.Read(a) == CommitDraft.Empty && disk.Read(b).Title == titleB, "Successful commit clears only this draft");
            ToggleAmend();
            await WaitIdle();
            await Task.Delay(430);
            Check(amend && commit == titleA + "\n最后一次输入" && disk.Read(a) == CommitDraft.Empty, "Amend restores the exact commit without persisting it as a draft");
            ClearAmend();
            await ClickTab(1);
            commit = "";
            await ClickTab(0);
            Check(disk.Read(b) == CommitDraft.Empty, "Manual clear removes the persisted draft");
            return;
        }
        if (phase == "verify")
        {
            Check(commit == "" && disk.Read(b) == CommitDraft.Empty, "Cleared drafts stay gone on restart");
            await ClickTab(1);
            await ClickTab(0);
            if (!File.Exists(Path.Combine(b, ".git", "HEAD")))
                throw new Exception("Missing test fixture");
            var name = "draft-test-" + Guid.NewGuid().ToString("N");
            async Task Git(params string[] args) => (await Runner.Run(b, GitInstallation.Executable, args)).Require();
            await Git("switch", "-c", name);
            await Git("tag", name);
            await ClickTab(1);
            Check(data!.Branch == name && data.Tags.Contains(name), "External checkout and tag creation invalidate the hidden tab");
            await ClickTab(0);
            await Git("switch", "main");
            await ClickTab(1);
            Check(data!.Branch == "main", "Second external checkout is visible");
            await ClickTab(0);
            return;
        }
        throw new Exception("Unknown phase");
    }
}
#endif
