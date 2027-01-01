#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckDiscard(string output, Func<Element, IEnumerable<Element>> walk, Func<string, Task> capture)
    {
        const string path = "Example.Admin.Service/Sys/Impl/AiTokenUsageLogService.cs";
        var source = repo!;
        var file = source.WorkPath(path);
        var log = Path.Combine(output, "test.log");
        File.WriteAllText(log, "");
        void Trace(string message) => File.AppendAllText(log, message + "\n");
        Element? Find(string cls, int n = 0) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ElementAtOrDefault(n);
        void Check(bool pass, string message)
        {
            if (!pass)
                throw new Exception($"{message}. Busy {busy}, dialog {title} {dialog != null}, error {error}");
            Trace(message);
        }
        var clock = 10000;
        void Hover(string cls, int n = 0) =>
            Root!.Input.DispatchPointer(
                new RawPointerEvent(
                    RawPointerEventType.Move,
                    PointerType.Mouse,
                    1,
                    Find(cls, n)!.BoundingRect.Center,
                    PointerButtons.None,
                    PointerButtons.None,
                    KeyModifiers.None,
                    TimeSpan.FromMilliseconds(clock += 600),
                    0,
                    0,
                    0,
                    false
                )
            );
        void Tap(string cls, int n = 0, PointerButtons button = PointerButtons.Left)
        {
            var pt = (Find(cls, n) ?? throw new Exception($"Missing {cls}")).BoundingRect.Center;
            foreach (var kind in new[] { RawPointerEventType.Move, RawPointerEventType.Down, RawPointerEventType.Up })
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        kind,
                        PointerType.Mouse,
                        1,
                        pt,
                        kind == RawPointerEventType.Move ? PointerButtons.None : button,
                        kind == RawPointerEventType.Down ? button : PointerButtons.None,
                        KeyModifiers.None,
                        TimeSpan.FromMilliseconds(clock += kind == RawPointerEventType.Move ? 600 : 50),
                        0,
                        0,
                        0,
                        false
                    )
                );
        }
        async Task Idle()
        {
            await Task.Delay(140);
            for (var i = 0; i < 1000 && (busy != "" || tabRead != null || Transferring(source.Root)); i++)
                await Task.Delay(40);
            await Task.Delay(190);
        }
        Check(source.Root == Path.Combine(output, "Sample") && data!.Changes is [{ Path: path, Index: ' ', Tree: 'M' }], "Isolated tracked fixture");
        for (var i = 0; i < 100 && Find("nav", 1) == null; i++)
            await Task.Delay(30);
        Root!.Input.DispatchClick(Find("nav", 1) ?? throw new Exception("Workspace tab not rendered"));
        await Idle();
        for (var i = 0; i < 70 && picked == null; i++)
            await Task.Delay(50);
        Check(page == "work" && picked?.Path == path, "Initial diff");
        var original = File.ReadAllText(Path.Combine(output, "..", "baseline.txt"));
        var edited = File.ReadAllText(file);
        async Task Escape()
        {
            Root!.Input.DispatchKey(new RawKeyEvent(RawKeyEventType.Down, PhysicalKey.Escape, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(clock += 50)), "Escape");
            await Idle();
        }

        async Task OpenReview()
        {
            Tap("groupDiscard");
            await Idle();
            Check(dialog != null && error == null && Find("applyDialog") != null, "Open discard group review");
        }
        async Task CheckSize(bool compact)
        {
            var rect = Find("modal")!.BoundingRect;
            var point = Find("applyDialog")!.BoundingRect.Center;
            void Stable(string state)
            {
                var box = Find("modal")!.BoundingRect;
                var btn = (Find("applyDialog") ?? Find("blockedAction"))!.BoundingRect;
                Check(
                    Math.Abs(box.Height - rect.Height) < 1
                        && Math.Abs(box.Top - rect.Top) < 1
                        && Math.Abs(btn.Center.Y - point.Y) < 1
                        && box.Top >= 0
                        && box.Bottom <= HostWindow!.ClientSize.Height + 1,
                    $"{state}: modal {box}, button {btn}"
                );
            }
            using (var handle = new FileStream(Path.Combine(source.Root, ".git", "index.lock"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                Tap("applyDialog");
                await Task.Delay(75);
                await Idle();
                Check(
                    dialog == null
                        && busy == ""
                        && toast?.Repository == source.Root
                        && toast.Details?.Contains("index.lock") == true
                        && Find("toastError")?.AriaLabel == "Git 无法锁定暂存区，请稍后重试。"
                        && Math.Abs(Find("toastError")!.BoundingRect.Top - Find("top")!.BoundingRect.Bottom - 7) < 1
                        && Find("toastError")!.BoundingRect.Bottom < rect.Top
                        && Find("alert") == null
                        && File.ReadAllText(file) == edited,
                    "Background failure releases the dialog and names the original repository without losing the edit"
                );
                await capture(compact ? "compact-error" : "error");
                Tap("closeToast");
                await Idle();
                Check(Find("toastError") == null && dialog == null, "Closing the failure does not repeat the discard");
            }
            await OpenReview();
            Stable("Retry");
        }

        await OpenReview();
        await capture("review");
        await CheckSize(false);
        await Escape();
        Check(dialog == null && File.ReadAllText(file) == edited, "Escape preserves changes");
        var bodyBefore = Find("body")!.BoundingRect;
        var footerBefore = Find("foot")!.BoundingRect;
        await OpenReview();
        File.AppendAllText(file, "// new edit");
        Tap("applyDialog");
        await Idle();
        Check(
            dialog == null
                && toast?.Message.Contains("变化") == true
                && toast.Repository == source.Root
                && patch.Contains("new edit")
                && File.ReadAllText(file) == edited + "// new edit",
            "Stale approval dismissed, latest diff visible with no overwritten content"
        );
        void CheckToast()
        {
            Check(
                Find("alert") == null
                    && Find("toast", 1) == null
                    && Find("toastError")?.AriaLabel == toast?.Message
                    && Math.Abs(Find("toastError")!.BoundingRect.Top - Find("top")!.BoundingRect.Bottom - 7) < 1,
                "One global error shows the exact reason without covering tabs"
            );
        }
        CheckToast();
        Check(Find("body")!.BoundingRect == bodyBefore && Find("foot")!.BoundingRect == footerBefore, "An error leaves the workspace and footer in place");
        await capture("updated");
        HostWindow!.Resize(new Size(1080, 660));
        await Idle();
        CheckToast();
        await capture("compact-updated");
        var compactBody = Find("body")!.BoundingRect;
        Tap("closeToast");
        await Idle();
        Check(Find("toast") == null && Find("body")!.BoundingRect == compactBody, "Closing the error does not move the workspace");
        edited = File.ReadAllText(file);
        await OpenReview();
        await CheckSize(true);
        Notify(ToastKind.Info, "已复制仓库路径");
        Tap("applyDialog");
        await Idle();
        Check(
            dialog == null
                && error == null
                && Find("toastError") == null
                && data!.Changes.Length == 0
                && picked == null
                && patch == ""
                && File.ReadAllText(file) == original
                && summaries[source.Root].Changes == 0,
            "Retry restores index bytes, clears diff, file count and badge"
        );
        Check(discardBackups.ContainsKey(source.Root), "Retry retains undo for the original repository");
        await capture("restored");

        File.WriteAllText(file, "// staged\r\n");
        var changes = await source.ReadChanges();
        await source.StageFiles(changes, false);
        File.AppendAllText(file, "// unstaged\r\n");
        await Refresh();
        Invalidate();
        await Idle();
        Tap("changeItem", 0, PointerButtons.Right);
        await Idle();
        Tap("cmd-discardFile");
        await Idle();
        Check(dialog != null && title == "丢弃未暂存的更改", "Open discard from file menu");
        await Escape();
        // Escape restores keyboard focus to the row. Move focus to the group
        // before testing hover-only visibility, preserving keyboard access.
        Find("groupStage")!.Focus();
        Hover("changeHead");
        await Idle();
        await capture("row-actions");
        Trace($"Row action bounds: {Find("discardFile")?.BoundingRect} / {Find("discardFile", 1)?.BoundingRect}");
        Check(Find("discardFile") is { BoundingRect.Width: 0 } && Find("discardFile", 1) == null, "Only the unstaged row has a hidden discard button");
        Check(Find("stageFile") is { BoundingRect.Width: 0 } && Find("groupStage") is { BoundingRect.Width: > 0 }, "Hide single-file staging but keep group staging visible");
        Check(
            Find("stageFile", 1) is { AriaLabel: "取消暂存", BoundingRect.Width: 0 } && Find("groupStage", 1) is { BoundingRect.Width: > 0 },
            "Hide single-file unstaging but keep group unstaging visible"
        );
        Hover("changeItem");
        await Idle();
        Check(Find("discardFile") is { BoundingRect.Width: > 0 } && Find("stageFile") is { BoundingRect.Width: > 0 }, "Hover reveals discard and stage together");
        Hover("changeItem", 1);
        await Idle();
        Check(
            Find("stageFile", 1) is { BoundingRect.Width: > 0 } && Find("stageFile") is { BoundingRect.Width: 0 } && Find("discardFile") is { BoundingRect.Width: 0 },
            "Hover switches to unstage on the staged row of the same file"
        );
        Hover("changeHead");
        await Idle();
        Check(Find("stageFile", 1) is { BoundingRect.Width: 0 }, "Leaving the staged row hides unstage again");
        Hover("changeItem");
        await Idle();
        Tap("discardFile");
        await Idle();
        Check(dialog != null && title == "丢弃未暂存的更改" && Find("workName") != null && Find("workName", 1) == null, "Review one file from its row");
        Tap("cancelDialog");
        await Idle();
        Hover("changeHead");
        await Idle();
        Check(dialog == null && Find("stageFile") is { BoundingRect.Width: 0 }, "Cancel by mouse does not pin the stage button");
        Hover("changeItem");
        await Idle();
        Tap("discardFile");
        await Idle();
        Tap("applyDialog");
        await Idle();
        Check(
            dialog == null
                && error == null
                && data!.Changes is [{ Staged: true, Unstaged: false }]
                && stagedSide
                && picked?.Path == path
                && File.ReadAllText(file) == "// staged\r\n",
            "Partial staging survives a file discard"
        );
        await source.StageFiles(data!.Changes, true);
        File.WriteAllText(file, original);
        await Refresh();
        Invalidate();
        await Idle();

        var expanded = false;
        Show(
            "新建分支",
            () => Box("form", T("输入名称", "wrap"), expanded ? ListBox("column", Enumerable.Range(0, 50).Select(i => T($"分支 {i}"))) : null),
            "保存",
            () => throw new InvalidOperationException("请输入分支名称。")
        );
        await Idle();
        var form = Find("modal")!.BoundingRect;
        Tap("applyDialog");
        await Idle();
        Check(error != null && Find("modal")!.BoundingRect == form && Find("toastError")?.AriaLabel == "请输入分支名称。", "Short validation message keeps height");
        Update(() =>
        {
            error = null;
            expanded = true;
        });
        await Idle();
        var body = Find("modalBody")!;
        var expandedForm = Find("modal")!.BoundingRect;
        Check(
            expandedForm.Height > form.Height
                && expandedForm.Height <= HostWindow.ClientSize.Height * .9 + 1
                && (body.ScrollController ?? body.GetScrollContainer())!.MaxOffset.Y > 0
                && Find("cancelDialog")!.BoundingRect.Top >= body.BoundingRect.Bottom,
            "Growing content fills the available space before scrolling"
        );
        Update(() => expanded = false);
        await Idle();
        Check(Find("modal")!.BoundingRect == form, "Collapsed form returns to its original height");
        Tap("cancelDialog");
        await Idle();
        Check(dialog == null, "Cancel expanded form");
        Show("新窗口", () => ListBox("form", Enumerable.Range(0, 20).Select(i => T(i.ToString()))));
        await Idle();
        Check(Find("modal")!.BoundingRect.Height > form.Height + 60 && Find("modal")!.BoundingRect.Bottom <= HostWindow.ClientSize.Height, "Next dialog is independently sized");
        await Escape();
    }
}
#endif
