#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckDialogLayout(string output, Func<Element, IEnumerable<Element>> walk)
    {
        const string topic = "feat/customer-service";
        var path = Path.Combine(output, "Demo");
        if (Directory.Exists(path))
            throw new IOException("请使用新的弹窗测试目录。");
        var source = await Repository.Init(path);
        async Task<string> Git(params string[] args) => (await Runner.Run(path, GitInstallation.Executable, args)).Require().Trim();
        await Git("config", "commit.gpgsign", "false");
        await Git("config", "core.hooksPath", Path.Combine(output, "nohooks"));
        await source.SetIdentity("林雨", "demo@example.invalid");
        var file = Path.Combine(path, "file.txt");
        File.WriteAllText(file, "Initial\n");
        await Git("add", "file.txt");
        await Git("commit", "-m", "初始化项目");
        await Git("branch", topic, await Git("commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", "更新客户服务入口"));
        File.AppendAllText(file, "Other edit\n");
        await Git("add", "file.txt");
        await Git("branch", "feat/conflict", await Git("commit-tree", await Git("write-tree"), "-p", "HEAD", "-m", "其他修改"));
        File.WriteAllText(file, "Initial\n");
        for (var i = 1; i <= 6; i++)
        {
            File.AppendAllText(file, $"Line {i}\n");
            if (i == 6)
            {
                File.WriteAllLines(Path.Combine(path, "notes.txt"), Enumerable.Range(1, 90).Select(i => $"Note {i}"));
                await Git("add", "notes.txt");
            }
            await Git("commit", "-am", $"调整启动页内容 {i}");
        }
        await Git("remote", "add", "origin", Path.Combine(output, "local.git"));
        await Git("update-ref", "refs/remotes/origin/main", "HEAD");
        await Git("update-ref", "refs/remotes/origin/" + topic, topic);
        await Git("branch", "--set-upstream-to=origin/" + topic, topic);
        await Git("branch", "--set-upstream-to=origin/main", "main");
        File.AppendAllText(file, "Local draft\n");
        prefs.Avatars = prefs.DetailAvatars = false;
        await Open(path, "history");
        StopWorkspaceWatch();
        var commit = new HistoryTarget(data!.History[1], data.Branch, data.Head);
        var remote = data.RemoteByName("origin/" + topic)!;
        var comparison = await source.CompareBranches(topic, topic, "main", "main");
        var stash = new StashEntry(0, data.Head!, [commit.Id], DateTimeOffset.Now, "On main: 测试储藏");
        var size = "normal";
        var time = Environment.TickCount64;
        Element Find(string name)
        {
            var overlay = walk(Root!.RootElement).First(e => e.HasClass("veil"));
            return walk(overlay).First(e => e.HasClass(name));
        }
        async Task Idle()
        {
            for (var i = 0; i < 400 && busy != ""; i++)
                await Task.Delay(30);
            if (busy != "" || error != null)
                throw new Exception(title + " " + busy + " " + error);
            var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Root!.RequestAfterLayout(() => frame.TrySetResult());
            for (var i = 0; i < 20 && !frame.Task.IsCompleted; i++)
            {
                Invalidate();
                await Task.WhenAny(frame.Task, Task.Delay(250));
            }
            if (!frame.Task.IsCompleted)
                throw new TimeoutException("Layout " + title);
        }
        void Tap(string key) => Click(Find(key));
        void Hover(Element target) =>
            Root!.Input.DispatchPointer(
                new RawPointerEvent(
                    RawPointerEventType.Move,
                    PointerType.Mouse,
                    1,
                    target.BoundingRect.Center,
                    PointerButtons.None,
                    PointerButtons.None,
                    KeyModifiers.None,
                    TimeSpan.FromMilliseconds(time += 700),
                    0,
                    0,
                    0,
                    false
                )
            );
        void Click(Element target)
        {
            var point = target.BoundingRect.Center;
            time += 700;
            foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        type,
                        PointerType.Mouse,
                        1,
                        point,
                        PointerButtons.Left,
                        type == RawPointerEventType.Down ? PointerButtons.Left : PointerButtons.None,
                        KeyModifiers.None,
                        TimeSpan.FromMilliseconds(time += 45),
                        0,
                        0,
                        0,
                        false
                    )
                );
        }
        async Task InspectDialog(string key, string? longArea = null)
        {
            await Idle();
            var panel = Find("modal");
            var body = Find("modalBody");
            var scroll = body.ScrollController ?? body.GetScrollContainer();
            var offset = scroll?.MaxOffset ?? default;
            var label = $"{size}/{key} {title}";
            using var image = Root!.CaptureElementSnapshot(panel, 1.25f)!;
            AwAUI.Imaging.PngCodec.Save(image, Path.Combine(output, size + "-" + key + ".png"));
            var child = body.Children.First().BoundingRect;
            if (key == "shortText" && child.Height > 80)
                throw new Exception("Short document reserved unused space");
            if (key == "conflict-testMerge" && (Find("conflictPaths").BoundingRect.Height < 21 || Find("multi").BoundingRect.Height < 61))
                throw new Exception("Conflict file or merge message was clipped");
            if (key == "delete" && (walk(panel).Any(e => e.HasClass("applyDialog")) || walk(body).OfType<InputElement>().Any()))
                throw new Exception("Unmerged local delete should start disabled without an extra text input");
            if (key == "delete-forceDelete" && (!walk(panel).Any(e => e.HasClass("applyDialog")) || walk(body).OfType<InputElement>().Any()))
                throw new Exception("Force delete should enable directly without a secondary branch-name input");
            if (key == "delete-alsoRemote")
            {
                var option = Find("alsoRemote");
                var caption = walk(option).Single(e => e.HasClass("optionLabel"));
                if (caption.BoundingRect.Right < option.BoundingRect.Right - 1 || !caption.TextContent.Contains(remote.FullName))
                    throw new Exception("Remote deletion label and warning should share the full row");
                var single = Find("forceDelete");
                var firstLine = single.Children.First().BoundingRect.Center.Y - single.BoundingRect.Top;
                if (Math.Abs(option.Children.First().BoundingRect.Center.Y - option.BoundingRect.Top - firstLine) > 1)
                    throw new Exception("Wrapping should keep the checkbox aligned to the first line");
            }
            // Subtracting two fractional device coordinates can leave a float rounding residue.
            const double epsilon = .001;
            if (
                offset.X > epsilon
                || offset.Y > epsilon
                || child.Right > body.BoundingRect.Right + 1
                || child.Bottom > body.BoundingRect.Bottom + 1
                || panel.BoundingRect.Top < 0
                || panel.BoundingRect.Height > HostWindow!.ClientSize.Height * .9 + 1
                || Find("modalFooter").BoundingRect.Top < body.BoundingRect.Bottom - epsilon
            )
                throw new Exception($"{label} overflow {offset}, content {child}, viewport {body.BoundingRect}");
            foreach (var item in walk(body).Skip(1))
            {
                var area = item.ScrollController ?? item.GetScrollContainer();
                if (area == null)
                    continue;
                var longList =
                    longArea != null && item.HasClass(longArea)
                    || item.HasClass("logList") && key == "commands"
                    || item.HasClass("replayList") && key == "interactive-replayReword" && size == "compact";
                if (area.MaxOffset.X > epsilon || area.MaxOffset.Y > epsilon && !longList)
                    throw new Exception($"{label} {string.Join('.', item.Classes)} overflow {area.MaxOffset}");
            }
            if (longArea != null)
            {
                var list = Find(longArea);
                var area = list.ScrollController ?? list.GetScrollContainer();
                if (area == null || area.MaxOffset.Y < 1 || list.BoundingRect.Height < 60 || list.BoundingRect.Bottom > body.BoundingRect.Bottom + 1)
                    throw new Exception($"{label} missing scroll area {longArea} {list.BoundingRect}");
            }
            File.AppendAllText(Path.Combine(output, "dialogs.log"), $"{label} {offset.X:F2} {offset.Y:F2}\n");
        }
        async Task FilterList(string key, string list, string search)
        {
            await InspectDialog(key, list);
            var height = Find("modal").BoundingRect.Height;
            var input = walk(Find("modal")).OfType<InputElement>().Single(e => e.HasClass("searchInput"));
            input.Focus();
            Root!.Input.DispatchTextInput(search);
            await InspectDialog(key + "-filtered");
            if (Find("modal").BoundingRect.Height >= height - 10)
                throw new Exception(key + " did not shrink");
            Tap("clear");
            await InspectDialog(key + "-cleared", list);
            if (Math.Abs(Find("modal").BoundingRect.Height - height) > 1)
                throw new Exception(key + " did not grow back");
            Tap("cancelDialog");
            await Idle();
        }
        async Task CheckReferenceSearch(string key, bool track, string prefix, string suffix)
        {
            ChooseReference("main", track);
            await InspectDialog(key, "branchResults");
            var bounds = Find("modal").BoundingRect;
            if (bounds.Height > 540)
                throw new Exception(key + " dialog is too tall");
            Tap("searchInput");
            foreach (var (query, count) in new[] { (prefix, 2), (suffix, 1), ("x", 0) })
            {
                Root!.Input.DispatchTextInput(query);
                await InspectDialog(key + "-" + count);
                if (Find("modal").BoundingRect != bounds || walk(Find("branchResults")).Count(e => e.HasClass("branchResult")) != count)
                    throw new Exception($"Expected {count} results without moving or resizing {key}");
                if (canConfirm?.Invoke() != (count > 0))
                    throw new Exception("Confirm should require a matching choice");
            }
            Tap("clear");
            await InspectDialog(key + "-cleared", "branchResults");
            if (Find("modal").BoundingRect != bounds)
                throw new Exception("Clearing search moved " + key);
            await Key(PhysicalKey.Escape);
            if (dialog != null)
                throw new Exception("Escape did not close " + key);
        }
        async Task CheckPickerActions()
        {
            var snapshot = data!;
            var upstream = await Git("rev-parse", "--symbolic-full-name", "@{upstream}");
            ChooseReference("main", true);
            await Idle();
            var rows = walk(Find("branchResults")).Where(e => e.HasClass("branchResult")).ToArray();
            if (Find("branchQuery").IsFocused || rows.Length != 2 || rows.Any(e => !e.TextContent.StartsWith("origin/")))
                throw new Exception("Upstream choices should only include remote branches");
            Click(rows.Single(e => e.TextContent == remote.FullName));
            await Idle();
            if (title != "选择上游分支" || Find("branchActive").TextContent != remote.FullName)
                throw new Exception("Click should only select the upstream");
            Tap("applyDialog");
            await Idle();
            if (title != "设置上游" || !Find("modalBody").TextContent.Contains(remote.FullName))
                throw new Exception("Confirm should preview the selected upstream");
            await Key(PhysicalKey.Escape);
            if (await Git("rev-parse", "--symbolic-full-name", "@{upstream}") != upstream)
                throw new Exception("Cancelling changed the upstream");

            await Git("update-ref", "refs/tags/main", commit.Id);
            data = snapshot with { Tags = ["main"], Remotes = ["origin", "mirror"] };
            ChooseReference("main", false);
            await Idle();
            Tap("branchQuery");
            Root!.Input.DispatchTextInput("main");
            await Idle();
            await Key(PhysicalKey.ArrowDown);
            if (Find("branchActive").AriaLabel != "refs/tags/main")
                throw new Exception("Comparing main should keep the tag of the same name");
            await Key(PhysicalKey.Enter);
            if (title != "比较分支" || !Find("compareDirection").TextContent.Contains(commit.Id[..8]))
                throw new Exception("Expected comparison against the selected tag");
            await Key(PhysicalKey.Escape);
            await Git("update-ref", "-d", "refs/tags/main");

            PushTagDialog("v1");
            await InspectDialog("tagRemotes");
            await Key(PhysicalKey.ArrowDown);
            await Key(PhysicalKey.Enter);
            if (title != "推送标签" || !Find("modalBody").TextContent.Contains("mirror"))
                throw new Exception("Enter should preview only the selected remote");
            await Key(PhysicalKey.Escape);
            PushTagDialog("v1");
            await Idle();
            Tap("branchQuery");
            Root.Input.DispatchTextInput("missing");
            await Key(PhysicalKey.Enter);
            Tap("blockedAction");
            await Idle();
            if (title != "推送标签 v1")
                throw new Exception("An empty search must not choose any remote");
            Tap("pushAllRemotes");
            await Idle();
            if (title != "推送标签" || !Find("modalBody").TextContent.Contains("全部 2 个远程仓库"))
                throw new Exception("The explicit all-remotes action should preview every target");
            await Key(PhysicalKey.Escape);
            data = snapshot;
        }
        async Task CheckOuterScroll()
        {
            var subject = string.Concat(Enumerable.Repeat("调整工作区文件列表与提交历史的显示，补充不同窗口尺寸下的布局测试。", 24));
            ResetDialog(commit with { Commit = commit.Commit with { Subject = subject } });
            await Idle();
            var body = Find("modalBody");
            var scroll = body.ScrollController ?? throw new Exception("Missing dialog scroller");
            var footer = Find("modalFooter").BoundingRect;
            // Allow at least 8px of clear space beside the 8px scrollbar.
            if (scroll.MaxOffset.Y < 1 || scroll.MaxOffset.X > .001 || body.BoundingRect.Right - Find("commitCard").BoundingRect.Right < 16)
                throw new Exception("Long reset dialog needs space between the commit card and scrollbar");
            using var image = Root!.CaptureElementSnapshot(Find("modal"), 1.25f)!;
            AwAUI.Imaging.PngCodec.Save(image, Path.Combine(output, size + "-longReset.png"));
            scroll.JumpTo(0, scroll.MaxOffset.Y);
            await Idle();
            if (scroll.OffsetY < 1 || Math.Abs(Find("modalFooter").BoundingRect.Top - footer.Top) > 1 || Find("resetHard").BoundingRect.Bottom > body.BoundingRect.Bottom + 1)
                throw new Exception("Reset options must scroll into view above the fixed footer");
            await Key(PhysicalKey.Escape);
            if (dialog != null)
                throw new Exception("Escape did not cancel the reset dialog");
            File.AppendAllText(Path.Combine(output, "dialogs.log"), size + "/longReset 重置分支外层滚动与取消\n");
        }
        async Task CheckMergeScroll(string branch)
        {
            PreviewMerge(branch);
            await Idle();
            Tap("mergeEdit");
            await Idle();
            Tap("testMerge");
            await Idle();
            var input = walk(Find("multi")).OfType<InputElement>().Single();
            input.Focus();
            input.SelectAll();
            Root!.Input.DispatchTextInput(string.Concat(Enumerable.Repeat("此段用于验证自动换行后的滚动范围。", 35)));
            await Idle();
            ScrollController Scroll(string css) => Find(css).ScrollController ?? throw new Exception("Missing scroller " + css);
            var pasted = Scroll("multi");
            for (var i = 0; i < 25 && pasted.OffsetY < 1; i++)
                await Task.Delay(40);
            if (pasted.MaxOffset.Y < 100 || pasted.OffsetY < pasted.MaxOffset.Y - 24)
                throw new Exception($"Pasted text did not reveal the caret: {pasted.OffsetY}/{pasted.MaxOffset.Y}");
            // Reopening a prefilled editor used to make its full text scroll the dialog.
            Tap("mergeEdit");
            await Idle();
            Tap("mergeEdit");
            await Idle();
            var list = Find("conflictPaths");
            var editor = Find("multi");
            var paths = Scroll("conflictPaths");
            var text = Scroll("multi");
            var body = Find("modalBody").ScrollController;
            if (
                body?.MaxOffset.Y > .001
                || paths.MaxOffset.Y < 1
                || text.MaxOffset.Y < 1
                || Math.Abs(list.BoundingRect.Right - Find("conflictForecast").BoundingRect.Right) > 1
                || Math.Abs(list.BoundingRect.Right - editor.BoundingRect.Right) > 1
            )
                throw new Exception("Merge scroll areas overflowed or moved away from their edges");
            async Task Wheel(Element area)
            {
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        RawPointerEventType.Wheel,
                        PointerType.Mouse,
                        1,
                        area.BoundingRect.Center,
                        PointerButtons.None,
                        PointerButtons.None,
                        KeyModifiers.None,
                        TimeSpan.FromMilliseconds(time += 330),
                        0,
                        0,
                        -60,
                        false
                    )
                );
                await Task.Delay(300);
            }
            await Wheel(list);
            var offset = paths.OffsetY;
            if (offset < 1 || text.OffsetY != 0)
                throw new Exception("Scrolling conflict paths moved the editor");
            await Wheel(editor);
            if (text.OffsetY < 1 || Math.Abs(paths.OffsetY - offset) > 1 || body?.OffsetY > .001)
                throw new Exception("Scrolling the message moved the conflict list or dialog");
            using var image = Root!.CaptureElementSnapshot(Find("modal"), 1.25f)!;
            AwAUI.Imaging.PngCodec.Save(image, Path.Combine(output, size + "-mergeScroll.png"));
            File.AppendAllText(Path.Combine(output, "dialogs.log"), $"{size}/mergeScroll {title} 文件 {offset:F1} 说明 {text.OffsetY:F1}\n");
            Tap("cancelDialog");
            await Idle();
            if (!askDiscard || !Find("cancelDialog").IsFocused)
                throw new Exception("Edited merge message should default to keeping changes");
            Tap("discardDialog");
            await Idle();
        }
        async Task Compare(string key, string? path, bool zoom = false)
        {
            ShowComparison(path == null ? comparison with { Changes = new("", []) } : comparison, "比较分支", path);
            await Idle();
            for (var i = 0; path != null && i < 100 && !walk(Find("compareSheet")).Any(e => e.HasClass("codeScroll")); i++)
                await Task.Delay(40);
            if (zoom)
            {
                Tap("zoomComparison");
                await Idle();
            }
            var panel = Find("compareSheet");
            if (Root!.FocusManager.FocusedElement is InputElement)
                throw new Exception("Comparison focused an input on open");
            using var image = Root!.CaptureElementSnapshot(panel, 1.25f)!;
            AwAUI.Imaging.PngCodec.Save(image, Path.Combine(output, size + "-" + key + ".png"));
            if (panel.BoundingRect.Height > HostWindow!.ClientSize.Height * .9 + 1 || panel.BoundingRect.Top < 0)
                throw new Exception(key + " outside window");
            if (path != null)
            {
                var code = Find("codeScroll");
                var scroll = code.ScrollController ?? code.GetScrollContainer();
                if (
                    code.BoundingRect.Height < 80
                    || code.BoundingRect.Bottom > panel.BoundingRect.Bottom + 1
                    || scroll == null
                    || scroll.MaxOffset.X > .001
                    || (scroll.MaxOffset.Y > .001) != (path == "notes.txt")
                )
                    throw new Exception($"{key} code {code.BoundingRect} in {panel.BoundingRect}, offset {scroll?.MaxOffset}");
            }
            if (zoom && panel.BoundingRect.Height < HostWindow.ClientSize.Height * .9 - 1)
                throw new Exception("Zoom did not use the available height");
            File.AppendAllText(Path.Combine(output, "dialogs.log"), $"{size}/{key} {title} {panel.BoundingRect.Height:F2}px\n");
            Tap("closeComparison");
            await Idle();
            if (dialog != null)
                throw new Exception("Close " + key);
        }
        async Task Key(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, modifiers, false, 0, TimeSpan.FromMilliseconds(time += 45)), key.ToString().Replace("Key", ""));
            await Idle();
        }
        async Task CheckBranchDialog()
        {
            var trigger = walk(Root!.RootElement).First(e => e.AriaLabel == "新建分支");
            bool HintOpen() => !string.IsNullOrEmpty(trigger.GetAttribute("aria-describedby"));
            async Task HoverHint()
            {
                Hover(trigger);
                for (var i = 0; i < 40 && !HintOpen(); i++)
                    await Task.Delay(40);
                if (!HintOpen())
                    throw new Exception("Hover should still show the branch tooltip after Escape");
            }
            async Task CheckReturn()
            {
                await Idle();
                if (dialog != null || !trigger.IsFocused || HintOpen())
                    throw new Exception("Expected focus back on New Branch without reopening its tooltip");
            }
            // The preceding dialog may have already returned focus to this button.
            Root!.FocusManager.ClearFocus();
            trigger.Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Idle();
            if (!HintOpen())
                throw new Exception("Keyboard focus should show the branch tooltip");
            await Key(PhysicalKey.Enter);
            if (!Find("modal").IsFocused || canConfirm?.Invoke() != false)
                throw new Exception("Expected focus on the branch dialog");
            await Key(PhysicalKey.Tab);
            if (!Find("modalClose").IsFocused)
                throw new Exception("Tab should start inside the dialog");
            await Key(PhysicalKey.Tab);
            if (!Find("edit").IsFocused)
                throw new Exception("Tab should reach the branch name");
            await Key(PhysicalKey.Tab);
            if (!Find("cancelDialog").IsFocused)
                throw new Exception("Disabled submit is in the tab order");
            await Key(PhysicalKey.Tab);
            if (!Find("modalClose").IsFocused)
                throw new Exception("Tab escaped into the background");
            await Key(PhysicalKey.Tab, KeyModifiers.Shift);
            await Key(PhysicalKey.Tab, KeyModifiers.Shift);
            Root.Input.DispatchTextInput("test/preview");
            await Idle();
            if (!Find("edit").IsFocused || canConfirm?.Invoke() != true)
                throw new Exception("Branch name input");
            await Key(PhysicalKey.Escape);
            await CheckReturn();

            await HoverHint();
            await Key(PhysicalKey.KeyP, KeyModifiers.Control);
            await Task.Delay(250);
            if (Find("quickInput").IsFocused || HintOpen())
                throw new Exception("Quick open should hide the tooltip without focusing the search field");
            await Key(PhysicalKey.Escape);
            await CheckReturn();
            await HoverHint();
            Click(trigger);
            await Idle();
            var cancel = Find("cancelDialog");
            Hover(cancel);
            Click(cancel);
            await Idle();
            await CheckReturn();
            File.AppendAllText(Path.Combine(output, "dialogs.log"), size + "/keyboard 分支输入、取消与悬停提示\n");
        }
        async Task CheckMenus()
        {
            Element First(string cls) => walk(Root!.RootElement).First(e => e.HasClass(cls));
            var branch = First("localBranch");
            branch.Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.F10, KeyModifiers.Shift);
            await Task.Delay(250);
            if (!First("branchMenuLayer").IsFocused || !string.IsNullOrEmpty(branch.GetAttribute("aria-describedby")))
                throw new Exception("Keyboard menu left focus or a tooltip on the branch");
            await Key(PhysicalKey.Escape);
            if (!branch.IsFocused || MenuVisible)
                throw new Exception("Menu did not return focus to the branch");

            First("commitRow").Focus();
            await Key(PhysicalKey.F10, KeyModifiers.Shift);
            Hover(First("cmd-copy"));
            Hover(First("nav"));
            await Task.Delay(250);
            if (openChild != null)
                throw new Exception("Flyout opened after leaving its row");
            Hover(First("cmd-copy"));
            await Task.Delay(250);
            if (openChild != "copy")
                throw new Exception("Flyout did not reopen on hover");
            await Key(PhysicalKey.Escape);
            if (!MenuVisible || openChild != null)
                throw new Exception("Escape should only close the flyout");
            await Key(PhysicalKey.Escape);
            File.AppendAllText(Path.Combine(output, "dialogs.log"), size + "/menus 右键菜单焦点、悬停和逐层关闭\n");
        }
        async Task Check(string key, Action show, params string[] steps)
        {
            show();
            await InspectDialog(key);
            if (Root!.FocusManager.FocusedElement is InputElement)
                throw new Exception(key + " focused an input on open");
            if ((key is "clone" or "init" or "rename" or "project" or "newRemote") && canConfirm?.Invoke() != false)
                throw new Exception("Invalid initial form enabled: " + key);
            if (key == "discard" && (!Find("cancelDialog").IsFocused || Find("modal").Role != Role.AlertDialog))
                throw new Exception("Discard must initially focus Cancel");
            foreach (var step in steps)
            {
                Tap(step);
                await InspectDialog(key + "-" + step);
            }
            if (dialogNext != null)
                Tap("modalClose");
            else if (key == "rebase")
                await Key(PhysicalKey.Escape);
            else
                Tap("cancelDialog");
            await Idle();
            if (key == "interactive" && askDiscard)
            {
                Tap("discardDialog");
                await Idle();
            }
            if (dialog != null)
                throw new Exception("Cancel " + key);
        }
        async Task CheckFormInteractions()
        {
            ManageRemotes();
            await Idle();
            Tap("addRemote");
            await Idle();
            var height = Find("modal").BoundingRect.Height;
            var fields = walk(Find("modal")).OfType<InputElement>().ToArray();
            fields[0].Focus();
            Root!.Input.DispatchTextInput("origin");
            await Idle();
            if (canConfirm?.Invoke() != false || !walk(Find("modal")).Any(e => e.HasClass("error")))
                throw new Exception("Expected inline duplicate remote name error");
            fields[0].SelectAll();
            Root!.Input.DispatchTextInput("mirror");
            fields[1].Focus();
            Root.Input.DispatchTextInput(path);
            await Idle();
            if (canConfirm?.Invoke() != true)
                throw new Exception("Valid remote not enabled");
            Tap("separatePush");
            await InspectDialog("pushAddress");
            if (canConfirm?.Invoke() != false || Math.Abs(Find("modal").BoundingRect.Height - height) > 1)
                throw new Exception("Missing push address or unstable remote form");
            await Key(PhysicalKey.Escape);
            if (title != "远程仓库" || dialog == null)
                throw new Exception("Escape should return to the remote list");
            Tap("editRemote");
            await Idle();
            Tap("cancelDialog");
            await Idle();
            if (title != "远程仓库" || dialog == null)
                throw new Exception("Cancel should return to the remote list");
            await Key(PhysicalKey.Escape);

            SelectMergeBranch();
            await Idle();
            Find("branchQuery").Focus();
            Root.Input.DispatchTextInput("customer");
            await Idle();
            var matches = walk(Find("branchResults")).Where(e => e.HasClass("branchResult")).Select(e => e.TextContent);
            if (!matches.SequenceEqual([topic, remote.FullName]))
                throw new Exception("Branch filter");
            await Key(PhysicalKey.Enter);
            await Idle();
            if (title != "合并分支")
                throw new Exception("Enter should only open a merge preview");
            await Key(PhysicalKey.Escape);

            SelectMergeBranch();
            await Idle();
            var choices = walk(Find("branchResults")).Where(e => e.HasClass("branchResult")).ToArray();
            if (!choices.Any(e => e.TextContent == topic) || choices.Any(e => e.TextContent == data!.Branch))
                throw new Exception("Merge sources must include other local branches and exclude the current one");
            Click(choices.Single(e => e.TextContent == remote.FullName));
            await Idle();
            if (Find("branchActive").TextContent != remote.FullName || Find("applyDialog").AriaLabel != "确定")
                throw new Exception("Click should leave the merge picker open for confirmation");
            Tap("applyDialog");
            await InspectDialog("mergeRemote");
            if (title != "合并分支" || !Find("planRefs").TextContent.Contains(remote.Tip[..8]))
                throw new Exception("Expected a merge preview using the remote tip");
            await Key(PhysicalKey.Escape);

            ChooseRebaseTarget();
            await Idle();
            Click(walk(Find("branchResults")).Single(e => e.HasClass("branchResult") && e.TextContent == topic));
            await InspectDialog("rebaseSelected");
            if (Find("branchActive").TextContent != topic)
                throw new Exception("Rebase target should stay selected until confirmed");
            var cancel = Find("cancelDialog");
            if (cancel.TextContent != "取消" || cancel.BoundingRect.Right >= Find("applyDialog").BoundingRect.Left)
                throw new Exception("Cancel should appear to the left of Confirm");
            Click(cancel);
            await Idle();
            if (dialog != null)
                throw new Exception("Cancel should close the picker without opening a rebase preview");
            ChooseRebaseTarget();
            await Idle();
            Find("branchQuery").Focus();
            Root.Input.DispatchTextInput(remote.FullName);
            await Idle();
            if (Find("branchActive").TextContent != remote.FullName)
                throw new Exception("Remote branch search");
            await Key(PhysicalKey.Enter);
            await InspectDialog("rebaseRemote");
            if (title != "变基 (rebase)" || !Find("planRefs").TextContent.Contains(remote.Tip[..8]))
                throw new Exception("Expected a rebase preview using the remote tip");
            await Key(PhysicalKey.Escape);
            if (dialog != null || await Git("rev-parse", "HEAD") != commit.Head)
                throw new Exception("Cancelling remote previews must keep HEAD unchanged");

            CreateTagFromHead();
            await Idle();
            var initialHeight = Find("multi").BoundingRect.Height;
            walk(Find("multi")).OfType<InputElement>().Single().Focus();
            var draft = string.Join('\n', Enumerable.Repeat("保留标签说明", 5));
            Root.Input.DispatchTextInput(draft);
            await InspectDialog("tagDraft");
            if (Find("multi").BoundingRect.Height <= initialHeight)
                throw new Exception("Tag description should grow with the draft");
            await Key(PhysicalKey.Escape);
            if (!askDiscard || !Find("cancelDialog").IsFocused)
                throw new Exception("Discard draft should default to continuing");
            await Key(PhysicalKey.Escape);
            if (walk(Find("multi")).OfType<InputElement>().Single().Value != draft)
                throw new Exception("Lost the tag draft");
            Tap("modalClose");
            await Idle();
            Tap("discardDialog");
            await Idle();
            if (dialog != null)
                throw new Exception("Discard should close the tag dialog");
            ResetDialog(commit);
            await Idle();
            Find("resetHard").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Enter);
            await InspectDialog("hardReady");
            if (accept != "硬重置" || !Find("applyDialog").HasClass("destructive") || walk(Find("modal")).OfType<InputElement>().Any())
                throw new Exception("Hard reset should be ready without a confirmation field");
            await Key(PhysicalKey.Escape);
            if (dialog != null || await Git("rev-parse", "HEAD") != commit.Head)
                throw new Exception("Cancelling a hard reset must keep HEAD unchanged");
            ChooseRebaseTarget();
            await Idle();
            var first = Find("branchActive").AriaLabel;
            await Key(PhysicalKey.ArrowDown);
            if (Find("branchActive").AriaLabel == first)
                throw new Exception("Branch picker should navigate before focusing the query");
            await Key(PhysicalKey.Escape);
            var names = Enumerable.Range(0, 30).Select(i => $"feature/customer-service-update-and-improve-new-status-bar-for-many-branches-{i:00}").ToArray();
            names[0] = "master";
            names[1] = "qyk/迁移招聘V2";
            string? selectedBranch = null;
            BranchPicker("选择变基目标", names.Select(name => new BranchTarget(name)).ToArray(), target => selectedBranch = target.Name);
            await InspectDialog("manyBranches", "branchResults");
            var rows = walk(Find("branchResults")).Where(e => e.HasClass("branchResult")).ToArray();
            if (rows.Any(row => Math.Abs(row.BoundingRect.Height - rows[0].BoundingRect.Height) > 1) || rows[1].TextContent != names[1] || !rows[^1].TextContent.Contains('…'))
                throw new Exception("Expected single-line, equal-height branches with long names abbreviated");
            await Key(PhysicalKey.ArrowUp);
            if (Find("branchActive").AriaLabel != names[^1])
                throw new Exception("Expected last matching branch");
            // The scroll offset changes after layout. Wait for the row's new hit bounds.
            await Idle();
            Tap("branchActive");
            await Idle();
            if (selectedBranch != null)
                throw new Exception("Clicking an active row must not confirm it");
            Tap("applyDialog");
            if (selectedBranch != names[^1])
                throw new Exception("Confirming a shortened name must select the full branch");
            await Key(PhysicalKey.Escape);
            DescribeBranch(topic);
            await Idle();
            var editor = walk(Find("multi")).OfType<InputElement>().Single();
            editor.Focus();
            editor.SelectAll();
            Root.Input.DispatchTextInput("测试说明 " + size);
            await Key(PhysicalKey.Enter, KeyModifiers.Control);
            if (dialog != null || (await source.BranchDescription(topic, false)).Trim() != "测试说明 " + size)
                throw new Exception("Ctrl+Enter should save the description");
        }
        async Task CheckReferenceDialogs()
        {
            var bare = Path.Combine(output, "local.git");
            await Git("init", "--bare", bare);
            // Keep the local push in flight long enough to exercise the modal and its log.
            var hooks = Directory.CreateDirectory(Path.Combine(output, "nohooks"));
            var hook = Path.Combine(hooks.FullName, "pre-push");
            File.WriteAllText(hook, "#!/bin/sh\nsleep 2\n");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            async Task<Element> PushStatus()
            {
                for (var i = 0; i < 150 && busy != ""; i++)
                {
                    var live = walk(Root!.RootElement).FirstOrDefault(x => x.HasClass("liveToggle") && x.TextContent.Contains("git push"));
                    if (live != null)
                        return live;
                    await Task.Delay(30);
                }
                throw new Exception("Missing active tag push");
            }
            foreach (var compact in new[] { false, true })
            {
                var tag = compact ? "preview/customer-service/2026.12/long-tag-for-a-small-window" : "preview/2026.12";
                size = compact ? "compact" : "normal";
                HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                await Task.Delay(200);
                await Check("remoteOverview", ManageRemotes);
                ShowReflog();
                await InspectDialog("refLog", "refLogRows");
                var height = Find("modal").BoundingRect.Height;
                Tap("searchInput");
                Root!.Input.DispatchTextInput("not-a-match-12345");
                await InspectDialog("refLogEmpty");
                if (Math.Abs(Find("modal").BoundingRect.Height - height) > 1 || !Find("refLogRows").TextContent.Contains("没有匹配"))
                    throw new Exception("Filtering should keep the reflog in place");
                await Key(PhysicalKey.Escape);
                await source.CreateTag("HEAD", tag, true, "发布说明\n\n更新客户服务入口，修复分支切换问题。");
                await Check("tagOverview", () => ShowTagInfo(tag));
                PushTagDialog(tag);
                await InspectDialog("tagPush");
                var original = Find("applyDialog").BoundingRect;
                Tap("applyDialog");
                var live = await PushStatus();
                using (var snap = Root!.CaptureSnapshot()!)
                    AwAUI.Imaging.PngCodec.Save(snap, Path.Combine(output, size + "-tag-progress.png"));
                if (
                    !Find("modalFooter").IsInclusiveAncestorOf(live)
                    || live.BoundingRect.Right > Find("cancelDialog").BoundingRect.Left
                    || Find("pendingAction").BoundingRect != original
                )
                    throw new Exception("Push progress must stay inside the modal without moving its actions");
                Click(live);
                await Task.Delay(120);
                if (!walk(Root.RootElement).Any(x => x.HasClass("liveLines") && x.TextContent.Contains("git push")))
                    throw new Exception("Cannot inspect live tag push");
                await Key(PhysicalKey.Escape);
                if (expandedTrace != null)
                    throw new Exception("Escape should close the tag push log");
                void CheckRecent(string command)
                {
                    var recent = walk(Root!.RootElement).Single(x => x.HasClass("recentCommand"));
                    if (!recent.TextContent.Contains(command) || walk(recent).Any(x => x.HasClass("actionRing")))
                        throw new Exception("Missing recent tag command " + command);
                }
                CheckRecent(":refs/tags/" + tag);
                ConfirmDeleteTag(tag);
                await InspectDialog("tagDelete");
                Tap("deleteRemoteTag");
                await InspectDialog("tagDeleteBoth");
                Tap("applyDialog");
                await Idle();
                CheckRecent("git push origin :refs/tags/" + tag);
                Click(walk(Root!.RootElement).Single(x => x.HasClass("recentCommand")));
                await Idle();
                var log = walk(Root.RootElement).Single(x => x.HasClass("liveLines")).TextContent;
                if (!log.Contains("update-ref --no-deref -d refs/tags/" + tag) || !log.Contains("origin :refs/tags/" + tag))
                    throw new Exception("Tag deletion should keep both commands");
                await Key(PhysicalKey.Escape);
                await source.CreateTag("HEAD", tag, false);
                await Check("tagLight", () => ShowTagInfo(tag));
                ConfirmDeleteTag(tag);
                await Idle();
                Tap("applyDialog");
                await Idle();
                CheckRecent("git update-ref -d refs/tags/" + tag);
                if ((await Git("--git-dir=" + bare, "tag", "--list", tag)).Length > 0 || (await Git("tag", "--list", tag)).Length > 0)
                    throw new Exception("Expected temporary tags to be removed");
            }
            CreateTagFromHead();
            await Idle();
            Click(walk(Find("modalBody")).OfType<InputElement>().First());
            Root!.Input.DispatchTextInput("preview/create-and-push");
            await Idle();
            Tap("pushTagAll");
            await Idle();
            Tap("applyDialog");
            var status = await PushStatus();
            if (dialog != null || !walk(Root.RootElement).Single(x => x.HasClass("foot")).IsInclusiveAncestorOf(status))
                throw new Exception("After the create dialog closes, push progress should return to the page footer");
            await Idle();
            PreviewRebase(topic, false);
            await Idle();
            if (!prefs.Sync.AutoStash)
                Tap("rebaseStash");
            await Idle();
            Tap("applyDialog");
            for (var i = 0; i < 400 && busy.Length > 0; i++)
            {
                await Task.Delay(30);
                var live = walk(Root!.RootElement).FirstOrDefault(x => x.HasClass("liveToggle") && x.TextContent.Contains("变基第"));
                if (live == null)
                    continue;
                using var snap = Root.CaptureSnapshot()!;
                AwAUI.Imaging.PngCodec.Save(snap, Path.Combine(output, "compact-rebase-progress.png"));
                Click(live);
                await Task.Delay(120);
                if (busy != "" && !walk(Root.RootElement).Any(x => x.HasClass("liveLines") && x.TextContent.Contains("git rebase")))
                    throw new Exception("Cannot inspect rebase commands while the form is busy");
                await Key(PhysicalKey.Escape);
                break;
            }
            await Idle();
            if (dialog != null || !walk(Root!.RootElement).Any(x => x.HasClass("recentCommand") && x.TextContent.Contains("git rebase")))
                throw new Exception("Rebase progress should settle on the actual command");
        }
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_REF_DIALOGS") == "1")
        {
            await CheckReferenceDialogs();
            return;
        }
        foreach (var compact in new[] { false, true })
        {
            size = compact ? "compact" : "normal";
            HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
            await Task.Delay(200);
            await CheckBranchDialog();
            await CheckFormInteractions();
            await CheckPickerActions();
            await CheckMenus();
            await Check("merge", () => PreviewMerge(topic), "mergeFastForward", "mergeNoFastForward", "mergeEdit", "testMerge", "mergeSquash", "mergeNoCommit");
            await Check("conflict", () => PreviewMerge("feat/conflict"), "mergeEdit", "testMerge");
            await Check("mergePicker", SelectMergeBranch);
            await Check("rebasePicker", ChooseRebaseTarget);
            await Check("rebase", () => PreviewRebase(topic, false), "rebaseStash");
            await Check("interactive", () => PreviewRebase(topic, true), "replayReword");
            await Check("delete", () => ConfirmDeleteLocal(topic), "forceDelete", "alsoRemote");
            await Check("rename", () => EditBranch(topic, "rename", "重命名分支"));
            await Check("longName", () => EditBranch("feat/" + new string('a', 140), "new", "新建分支"));
            await Check("description", () => DescribeBranch(topic));
            await Check("track", () => ChooseReference(topic, true));
            await Check("compare", () => ChooseReference(topic, false));
            await Check("pull", () => PullDialog(), "pickDestination");
            await Check("push", PushCurrent, "pushForce", "pickDestination");
            await Check("remotes", ManageRemotes);
            await Check("editRemote", () => RemoteEditor("origin"), "separatePush");
            await Check("newRemote", () => RemoteEditor(null));
            await Check("removeRemote", () => RemoveRemote("origin"));
            await Check("trackRemote", () => NewTrackingBranch(remote));
            await Check("deleteRemote", () => DeleteRemote(remote));
            await Check("newBranch", () => NewAt(commit, false), "switchAfter");
            await Check("newTag", () => NewAt(commit, true), "tagLightweight", "tagAnnotated");
            await Check("reset", () => ResetDialog(commit), "resetHard");
            await CheckOuterScroll();
            await Check("detach", () => DetachDialog(commit));
            await Check("cherry", () => ApplyDialog(commit, CommitAction.CherryPick));
            await Check("revert", () => ApplyDialog(commit, CommitAction.Revert));
            await Check("stash", () => StashDialog(), "storeCustom");
            await Check("discard", () => ReviewFiles(data.Changes, WorkAction.Discard));
            await Check("ignore", () => AssumeFiles(data.Changes));
            await Check("assumed", ManageAssumed);
            await Check("external", () => ExternalWork(data.Changes.First(), false, "test"));
            await Check("timeline", () => FileHistory("file.txt"));
            await Check("blame", () => BlameView(data.Head!, "file.txt"));
            await Check("commands", ShowCommandLog);
            await Check("project", () => GroupEditor(null));
            await Check("repo", () => RepoEditor(repo!.Root));
            await Check("editRepo", () => RepoEditor(repo!.Root, true));
            await Check("init", () => LocationDialog(false));
            await Check("clone", () => LocationDialog(true));
            await Check("branchInput", () => GitInput("新建并切换", "branch", "新分支名"));
            await Check("applyStash", () => ApplyStored(stash, false), "restoreIndex");
            await Check("popStash", () => ApplyStored(stash, true));
            await Check("branchStash", () => BranchStored(stash));
            await Check("deleteStash", () => RemoveStored(stash));
            await Check("shortText", () => Show("子模块", () => Document("暂无子模块", false)));
            Show("文件变更", () => Document(string.Join('\n', Enumerable.Range(1, 80).Select(i => "+ 第 " + i + " 行"))));
            await InspectDialog("longText", "doc");
            Tap("cancelDialog");
            await Idle();
            var files = Enumerable.Range(1, 40).Select(i => new Change($"src/Page{i}.cs", ' ', 'M')).ToArray();
            await Check("eightFiles", () => AssumeFiles(files[..8]));
            AssumeFiles(files);
            await InspectDialog("manyFiles", "workNames");
            Tap("cancelDialog");
            await Idle();
            var current = data;
            data = current with { Changes = files, Tags = ["release-01", "release-02"] };
            await Check("sixRefs", () => ChooseReference(topic, false));
            data = data with { Tags = Enumerable.Range(1, 31).Select(i => $"release-{i:00}").ToArray() };
            await CheckReferenceSearch("manyRefs", false, "release-3", "1");
            StashDialog(files);
            await InspectDialog("stashFiles", "stashChoices");
            Tap("storeAll");
            await InspectDialog("stashAll");
            Tap("cancelDialog");
            await Idle();
            data = current;
            var summary = summaries[path];
            summaries[path] = summary with { Technology = Technology.Empty with { Languages = TechnologyCatalog.All.Take(30).ToDictionary(t => t.Name, t => 1) } };
            RepoEditor(path);
            await InspectDialog("manyLanguages", "stackSummary");
            Tap("cancelDialog");
            await Idle();
            summaries[path] = summary;
            BlameView(data.Head!, "notes.txt");
            await FilterList("manyLines", "fileLogList", "Note 85");
            var recent = prefs.Recent;
            prefs.Recent = [.. recent, .. Enumerable.Range(1, 30).Select(i => Path.Combine(output, $"Repo{i:00}"))];
            GroupEditor(new() { Name = "示例项目", Folder = output });
            await FilterList("manyRepos", "projectRepos", "Repo18");
            prefs.Recent = recent;
            ShowCommandLog();
            await FilterList("manyLogs", "logList", "no-such-log");
            await Compare("equal", null);
            await Compare("shortComparison", "file.txt");
            await Compare("longComparison", "notes.txt");
            await Compare("expandedComparison", "file.txt", true);
        }
        BlameView(data.Head!, "notes.txt");
        await InspectDialog("beforeResize", "fileLogList");
        var before = Find("fileLogList").BoundingRect.Height;
        HostWindow!.Resize(new Size(1440, 900));
        await Task.Delay(200);
        await InspectDialog("afterResize", "fileLogList");
        if (Find("fileLogList").BoundingRect.Height <= before + 100)
            throw new Exception("List did not grow with its window");
        Tap("cancelDialog");
        await Idle();

        const string longBranch = "feature/merge-with-a-long-branch-name-and-several-conflicting-files-in-the-working-tree";
        var paths = Enumerable.Range(1, 12).Select(i => $"page-{i:00}.txt").ToArray();
        foreach (var name in paths)
            File.WriteAllText(Path.Combine(path, name), "incoming\n");
        await Git(["add", "--", .. paths]);
        await Git("branch", longBranch, await Git("commit-tree", await Git("write-tree"), "-p", "HEAD", "-m", "传入修改"));
        foreach (var name in paths)
            File.WriteAllText(Path.Combine(path, name), "local\n");
        await Git(["commit", "-m", "本地修改", "--", .. paths]);
        await Refresh();
        size = "normal";
        await CheckMergeScroll(longBranch);
        size = "compact";
        HostWindow!.Resize(new Size(1080, 660));
        await Task.Delay(200);
        await CheckMergeScroll(longBranch);

        ConfirmDeleteLocal(topic);
        await Idle();
        Find("forceDelete").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
        await Key(PhysicalKey.Enter);
        if (accept != "强制删除" || !walk(Find("modal")).Any(e => e.HasClass("applyDialog")))
            throw new Exception("Keyboard toggle should enable force delete directly");
        await Key(PhysicalKey.Escape);
        if (dialog != null || !data!.LocalRefs.ContainsKey(topic))
            throw new Exception("Escape should cancel delete without removing branch");
        ConfirmDeleteLocal(topic);
        await Idle();
        Tap("forceDelete");
        await Idle();
        Tap("applyDialog");
        await Idle();
        if (dialog != null || data!.LocalRefs.ContainsKey(topic))
            throw new Exception("Force delete should remove branch directly without secondary confirmation");

        ResetDialog(commit with { Head = data.Head });
        await Idle();
        Tap("resetHard");
        await Idle();
        Tap("applyDialog");
        await Idle();
        if (dialog != null || await Git("rev-parse", "HEAD") != commit.Id || await Git("status", "--porcelain") != "")
            throw new Exception("One click should reset the temporary branch, index and working tree");

        for (var i = 1; i <= 12; i++)
            await Git("update-ref", $"refs/remotes/origin/{(i <= 2 ? "demo" : "feature")}-{i}", "HEAD");
        await CheckReferenceSearch("upstream", true, "origin/demo-", "1");
        size = "normal";
        HostWindow!.Resize(new Size(1440, 900));
        await Task.Delay(200);
        await CheckReferenceSearch("upstream", true, "origin/demo-", "1");
    }
}
#endif
