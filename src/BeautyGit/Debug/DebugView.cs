#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class TestDropFile(string path) : StorageFile
    {
        public override string Path => path;
        public override string Name => System.IO.Path.GetFileName(path);

        public override Task<Stream> OpenReadAsync() => throw new NotSupportedException();

        public override Task<Stream> OpenWriteAsync() => throw new NotSupportedException();
    }

    // Optional local smoke-test runner. Release builds never capture the window.
    async Task Preview()
    {
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_CAPTURE") is not { Length: > 0 } output)
            return;
        try
        {
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_WARM_TABS") is string warmTest
                && warmTest is "click" or "close" or "queue" or "many" or "memory" or "loading" or "after" or "profile" or "bad" or "interrupt" or "performance"
                && Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(".work/tabwarm22/lab"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckWarmTabs(output, warmTest, Walk, Capture);
                return;
            }
            await Task.Delay(1400);
            for (var i = 0; i < 120 && (busy != "" || tabRead != null || summaries.Count < prefs.Recent.Count); i++)
                await Task.Delay(75);
            async Task Capture(string name)
            {
                Invalidate();
                await Task.Delay(500);
                using var image = Root!.CaptureSnapshot()!;
                AwAUI.Imaging.PngCodec.Save(image, Path.Combine(output, name + ".png"));
            }
            IEnumerable<Element> Walk(Element el)
            {
                yield return el;
                foreach (var child in el.Children)
                foreach (var x in Walk(child))
                    yield return x;
            }
            async Task Click(string cls, int index = 0)
            {
                // An async operation can finish before its replacement dialog has rendered.
                Element? FindTarget() => Walk(Root!.RootElement).Where(e => e.Classes.Contains(cls)).ElementAtOrDefault(index);
                var target = FindTarget();
                for (var i = 0; target == null && i < 40; i++)
                {
                    await Task.Delay(50);
                    target = FindTarget();
                }
                if (target == null)
                    throw new InvalidOperationException($"Missing control {cls}[{index}] in {title}");
                Root!.Input.DispatchClick(target);
                await Task.Delay(120);
                while (
                    busy != ""
                    || tabRead != null
                    || repo != null && RunningTransfer(repo.Root) is { Cancellable: false }
                    || branchLookup != null
                    || singleRequest != null
                    || previewRead != null
                    || mainDiff.Full?.Request != null
                )
                    await Task.Delay(50);
                if (error != null)
                    throw new Exception(error);
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_THEMES") is "switch" or "restart" or "language" or "language-restart"
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/theme-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckThemes(output, Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_EDITOR") == "1"
                && repo == null
                && prefs.Recent.Count == 0
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/editor-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckLocalEditor(output, Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_RAIL") == "1"
                && repo == null
                && prefs.Recent.Count == 0
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/rail-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                IEnumerable<Element> All() => Walk(Root!.RootElement);
                IEnumerable<Element> RailControls() => Walk(All().Single(x => x.HasClass("rail")));
                Element? Toggle() => Walk(All().Single(x => x.HasClass("railTitle"))).SingleOrDefault(x => x.HasClass("tool"));
                void Check(string? label, int rows)
                {
                    if (Toggle()?.AriaLabel != label || All().Count(x => x.HasClass("repoRow")) != rows || All().Count(x => x.AriaLabel == "收起项目栏") != 1)
                        throw new Exception($"Unexpected project rail, expected {label} / {rows}");
                    File.AppendAllText(Path.Combine(output, "rail.log"), $"{label ?? "无分组"} / {rows} 个仓库\n");
                }
                var time = Environment.TickCount64;
                async Task Activate(string label)
                {
                    var center = All().Single(x => x.AriaLabel == label).BoundingRect.Center;
                    time += 700;
                    foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
                        Root!.Input.DispatchPointer(
                            new RawPointerEvent(
                                type,
                                PointerType.Mouse,
                                1,
                                center,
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
                    await Task.Delay(180);
                }
                Check(null, 0);
                foreach (var name in new[] { "Client", "Server" })
                {
                    var path = (await Repository.Init(Path.Combine(output, name))).Root;
                    projects.Register(path);
                    projects.Set(null, name, 0, prefs.Projects.Count, [path]);
                }
                await Refresh();
                foreach (var width in new[] { 1440, 1080 })
                {
                    if (width == 1080)
                        await Open(prefs.Recent[0], "history");
                    HostWindow!.Resize(new Size(width, width == 1440 ? 900 : 660));
                    await Capture("expanded-" + width);
                    Check("全部收起", 2);
                    await Activate("全部收起");
                    Check("全部展开", 0);
                    await Capture("collapsed-" + width);
                    if (Preferences.Load(SettingsPath).Projects.Count(g => g.Folded) != 2)
                        throw new Exception("Fold state not saved");
                    Update(() => filter = "Client");
                    await Task.Delay(180);
                    Check("全部收起", 1);
                    Root!.Input.DispatchClick(RailControls().Single(x => x.HasClass("clear")));
                    await Task.Delay(180);
                    Check("全部展开", 0);
                    Update(() => filter = "Server");
                    await Task.Delay(180);
                    await Activate("全部收起");
                    Check("全部展开", 0);
                    Root!.Input.DispatchClick(RailControls().First(x => x.AriaLabel == "展开"));
                    await Task.Delay(180);
                    Check("全部收起", 1);
                    await Activate("全部收起");
                    Check("全部展开", 0);
                    Toggle()!.Focus();
                    foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                        Root!.Input.DispatchKey(new RawKeyEvent(type, PhysicalKey.Enter, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), "Enter");
                    await Task.Delay(180);
                    Check("全部收起", 2);
                    await Activate("收起项目栏");
                    await Activate("显示项目栏");
                    Check("全部收起", 2);
                }
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_HISTORY_SPEED") is "before" or "after"
                && Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(".work/history-speed17"))
                && Projects.Paths.Equals(repo?.Root, Path.Combine(output, "Aurora", "App"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckHistorySpeed(output, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_CHANGE_NAVIGATION") == "1"
                && repo != null
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckChangeNavigation(Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_INSPECTOR") is "toggle" or "restore"
                && repo != null
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckInspector(Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_PATCH_READER") == "1"
                && repo != null
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckPatchReader(output, Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_HUNK_CONTEXT") == "1"
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/hunk-ui"))
                && Projects.Paths.Equals(repo?.Root, Path.Combine(output, "fixture"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckHunkContext(output, Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_DIFF_SCROLL") == "1"
                && repo != null
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckDiffScroll(Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_WINDOW_CHROME") == "1"
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckWindowChrome(Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_TAG_MENU") == "1"
                && repo != null
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckTagMenu(Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_HISTORY_BRANCH_MENU") == "1"
                && repo != null
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckHistoryBranchMenu(Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_COMMIT_FILE_MENU") == "1"
                && repo != null
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckCommitFileMenu(Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_COMMAND_LOG") == "1"
                && repo != null
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
                && !Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Preferences.DataPath)
            )
            {
                await CheckCommandLog(output, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_FULLFILE") == "1"
                && repo != null
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                Element Find(string name) => Walk(Root!.RootElement).First(x => x.Classes.Contains(name));
                void Check(bool ok, string message)
                {
                    if (!ok)
                        throw new Exception(message);
                }
                async Task SelectView(string mode, int index = 0)
                {
                    await Click(mode, index);
                    var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    Root!.RequestAfterLayout(() => frame.TrySetResult());
                    Invalidate();
                    await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    for (var i = 0; i < 100 && mainDiff.Full?.Request != null; i++)
                        await Task.Delay(50);
                }
                if (page != "history")
                    await Click("nav");
                await Click("inspect1");
                await Capture("diff");
                await Click("foldChunk", 1);
                mainDiff.Scroll.JumpTo(0, 160);
                await Task.Delay(200);
                var y = mainDiff.Scroll.OffsetY;
                Check(y > 0, "Expected a scrollable diff");
                await Click("fullMode");
                await Capture("full-file");
                Check(mainDiff.Full?.Lines is [.., "// end of committed file"] && Find("fullMode").Classes.Contains("modeOn"), "Full view did not read the selected revision");
                // The full-file view mounts only the lines around the viewport.
                var rowCount = 805 + mainDiff.Patch!.Deleted;
                Check(mainDiff.Layout!.Rows.All(row => !row.Header) && mainDiff.Layout.Rows.Count == rowCount, "Full diff must retain deletions and all context");
                for (var i = 0; i < 3 && mainDiff.Layout?.End != rowCount; i++)
                {
                    var el = Find("fullFileBody");
                    var scroll = el.ScrollController ?? el.GetScrollContainer()!;
                    scroll.JumpTo(0, scroll.MaxOffset.Y);
                    await Task.Delay(400);
                }
                var body = Find("fullFileBody");
                var lastLine = Walk(body).Last(e => e.HasClass("codeCell") && !e.HasClass("minusCell"));
                Check(
                    mainDiff.Layout!.End == rowCount && lastLine.TextContent.EndsWith("// end of committed file") && lastLine.BoundingRect.Top < body.BoundingRect.Bottom,
                    "Last lines were truncated"
                );
                await SelectView("inlineMode");
                Check(
                    mainDiff.Full == null && Math.Abs(mainDiff.Scroll.OffsetY - y) < 1 && mainDiff.Collapsed.Contains(1),
                    $"Lost original diff state at {y}, now {mainDiff.Scroll.OffsetY}"
                );
                await SelectView("parallelMode");
                await SelectView("fullMode");
                await SelectView("fullMode");
                Check(sideBySide && Find("parallelMode").Classes.Contains("modeOn"), "Did not return to parallel mode");
                await SelectView("deltaRow", 1);
                Check(Find("parallelMode").HasClass("modeOn"), "Parallel view lost across files");
                await Click("fullMode");
                await Capture("deleted");
                Check(mainDiff.Version!.Deleted && mainDiff.Full?.Lines is ["// before deletion"], "Missing deleted contents");
                HostWindow!.Resize(new Size(1080, 660));
                await Capture("compact-deleted");
                Check(Find("deletedOrigin").BoundingRect.Right <= Find("diffHeading").BoundingRect.Right, "Clipped deletion label");
                await SelectView("deltaRow", 2);
                Check(mainDiff.Full?.Message == "二进制文件", "Binary file not identified");
                await SelectView("deltaRow", 3);
                Check(mainDiff.Full?.Message == "空文件", $"Empty file not identified: {mainDiff.Version?.Path} {mainDiff.Full?.Message}");
                await SelectView("deltaRow", 0);
                Check(mainDiff.Full?.Lines.Length == 805 && Find("fullMode").HasClass("modeOn"), "Full mode lost across files");
                await Click("inlineMode");
                await Capture("compact-diff");
                await Click("fullMode");
                await Capture("compact-full");
                await Click("nav", 1);
                await SelectView("changeItem");
                Check(mainDiff.Full?.Lines is [.., "// working copy"], "Wrong working copy");
                await SelectView("changeItem", 1);
                await Capture("staged");
                Check(mainDiff.Full?.Lines is [.., "// in index"], "Wrong staged snapshot");
                if (!RailVisible)
                    ToggleRail();
                await Capture("compact-work");
                Check(Find("zoomDiff").BoundingRect.Right <= Find("compareHead").BoundingRect.Right, "Clipped toolbar");
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_NEXT") == "1"
                && repo == null
                && prefs.Recent.Count == 0
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/prefs-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckWorkspaceFlow(output, Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_EXPLORER_MENU") == "1"
                && repo == null
                && prefs.Recent.Count == 0
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/explorer-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckExplorerMenuUi(output, Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_PREFS") == "1"
                && repo == null
                && prefs.Recent.Count == 0
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/prefs-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckPreferences(output, Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_IMAGE_PREVIEW") == "1"
                && repo == null
                && prefs.Recent.Count == 0
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/image-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckImagePreviewUi(output, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_AI_DIFF") == "1"
                && repo == null
                && prefs.Recent.Count == 0
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/ai-diff-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckAiDiffFlow(output, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_DIALOGS") == "1"
                && repo == null
                && prefs.Recent.Count == 0
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/dialogs-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckDialogLayout(output, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_SYNC") == "1"
                && repo == null
                && prefs.Recent.Count == 0
                && Projects.Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.GetFullPath(".work/sync-ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckSyncUi(output, Click, Capture, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_DRAFTS") is { Length: > 0 } phase
                && Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(".work/drafts-ui-16"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckDraftUi(output, phase, Walk);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_DISCARD") == "1"
                && Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(".work/discard21/ui"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
                && Projects.Paths.Equals(repo?.Root, Path.Combine(output, "Sample"))
            )
            {
                await CheckDiscard(output, Walk, Capture);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_SESSION") is { Length: > 0 } step
                && Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(".work/session-ui-01"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
            )
            {
                await CheckTabSession(output, step, Walk, Capture);
                return;
            }
            var testRebase = Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_REBASE") == "1";
            var testOperations = Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_OPERATIONS") == "1";
            var testHistoryMenus = Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_COMMITMENU") == "1";
            var testCommitFlow =
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_COMMITFLOW") == "1" && Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(".work/commit-ui-01"));
            var testStash =
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_STASH") == "1" && Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(".work/stash-ui-01"));
            var testFiles =
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_WORKMENU") == "1"
                && new[] { ".work/workmenu-01", ".work/workmenu-02", ".work/workmenu-03" }.Any(d => Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(d)));
            var testWatch =
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_WATCH") == "1" && Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(".work/watch-ui-01"));
            var testTabs =
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_TABS") == "1" && Projects.Paths.Equals(Path.GetFullPath(output), Path.GetFullPath(".work/tabs-ui-01"));
            var testRemote =
                testTabs
                || testWatch
                || testFiles
                || testStash
                || testCommitFlow
                || testHistoryMenus
                || testOperations
                || Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_REMOTE") == "1";
            if (
                (testRemote || testRebase || Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_GESTURES") == "1")
                && Projects.Paths.Equals(repo?.Root, Path.Combine(output, "Aurora.UI"))
                && Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Path.Combine(output, "profile.json"))
                && !Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Preferences.DataPath)
                && data != null
                && (
                    (testTabs || testWatch || testFiles || testStash || testCommitFlow)
                        ? data.Branch == "admin" && data.Branches.Contains("topic/search") && data.Email == "local@example.invalid" && data.Remotes.Length == 0
                    : testRemote ? data.Branch == "admin" && data.Branches.Contains("MoondanceZ/customerservice")
                    : testRebase ? data.Branch == "select" && data.Branches.Contains("qyk/迁移招聘V2")
                    : data.Branch == "main" && data.Branches.Contains("develop")
                )
            )
            {
                Element Find(string cls, int n = 0) => Walk(Root!.RootElement).Where(e => e.Classes.Contains(cls)).ElementAt(n);
                var ms = 1000;
                void Tap(string cls, int n = 0, PointerButtons button = PointerButtons.Left, bool twice = false, KeyModifiers mods = KeyModifiers.None)
                {
                    var point = Find(cls, n).BoundingRect.Center;
                    void Send(RawPointerEventType type)
                    {
                        var evt = new RawPointerEvent(
                            type,
                            PointerType.Mouse,
                            1,
                            point,
                            button,
                            type == RawPointerEventType.Down ? button : PointerButtons.None,
                            mods,
                            TimeSpan.FromMilliseconds(ms += 45),
                            0,
                            0,
                            0,
                            false
                        );
                        Root!.Input.DispatchPointer(evt);
                    }
                    ms += 800;
                    Send(RawPointerEventType.Down);
                    Send(RawPointerEventType.Up);
                    if (twice)
                    {
                        Send(RawPointerEventType.Down);
                        Send(RawPointerEventType.Up);
                    }
                }
                async Task Idle()
                {
                    await Task.Delay(200);
                    for (
                        var i = 0;
                        i < 600
                            && (
                                busy != ""
                                || tabRead != null
                                || repo != null && RunningTransfer(repo.Root) is { Cancellable: false }
                                || branchLookup != null
                                || readingHistory
                                || singleRequest != null
                            );
                        i++
                    )
                        await Task.Delay(40);
                    await Task.Delay(120);
                    if (error != null)
                        throw new Exception(error);
                }
                void Check(bool ok, string msg)
                {
                    if (!ok)
                        throw new Exception(
                            $"{msg}. Branch {data.Branch}, selected {selected}, scroll {historyScroll.OffsetY} / {historyScroll.MaxOffset.Y}, count {data.History.Length}, offset {historyOffset}, menu {menuBranch}, dialog {dialog != null}."
                        );
                }
                if (testRemote)
                {
                    string[] Names(string cls) => Walk(Root!.RootElement).Where(e => e.Classes.Contains(cls)).Select(e => e.AriaLabel ?? "").ToArray();
                    async Task CheckMissingModel(string button)
                    {
                        Check(prefs.Provider == 0 && string.IsNullOrWhiteSpace(prefs.Model), "Offline AI fixture must have no model");
                        var before = commit;
                        Tap(button);
                        await Task.Delay(250);
                        Check(
                            InPreferences && Names("fetchModels").Length == 1 && error?.Contains("模型") == true && commit == before,
                            "Missing model opens AI settings without changing the draft"
                        );
                    }
                    async Task HitRef(string cls, string name, bool right = false, bool twice = false)
                    {
                        var index = Array.IndexOf(Names(cls), name);
                        Check(index >= 0, "Missing " + cls + " " + name);
                        var el = Find(cls, index);
                        var panel = Find("refTree");
                        if (el.BoundingRect.Bottom > panel.BoundingRect.Bottom || el.BoundingRect.Top < panel.BoundingRect.Top)
                        {
                            var scroller = panel.ScrollController ?? panel.GetScrollContainer()!;
                            scroller.JumpTo(0, scroller.OffsetY + el.BoundingRect.Center.Y - panel.BoundingRect.Center.Y);
                            await Idle();
                        }
                        Tap(cls, index, right ? PointerButtons.Right : PointerButtons.Left, twice);
                        await Idle();
                    }
                    const string name = "origin/deploy";
                    const string nested = "origin/qyk/重构招聘";
                    void Key(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
                    {
                        foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                        {
                            var ev = new RawKeyEvent(type, key, modifiers, false, 0, TimeSpan.FromMilliseconds(ms += 40));
                            Root!.Input.DispatchKey(ev, key.ToString().Replace("Key", ""));
                        }
                    }
                    if (testTabs)
                    {
                        async Task Menu(int index, string cls = "repoTab")
                        {
                            var expected = tabs[index];
                            var rect = Find(cls, index).BoundingRect;
                            Tap(cls, index, PointerButtons.Right);
                            await Idle();
                            Check(
                                MenuVisible
                                    && tabMenuPath == expected
                                    && Names("branchAction").Length == 8
                                    && Names("cmd-pinTab").Length == 1
                                    && Names("cmd-openRepoFolder").Length == 1
                                    && Names("cmd-copyRepoPath").Length == 1,
                                $"Right click {expected} @ {rect} got {tabMenuPath} / {Names("branchAction").Length} entries, busy {busy}"
                            );
                        }
                        var samples = prefs.Projects.Single().Members.ToArray();
                        Check(tabs.Count == 1 && samples.Length == 4 && tabs[0] == samples[0], "Isolated tab fixture");
                        string first = samples[0],
                            second = samples[1],
                            third = samples[2],
                            fourth = samples[3];
                        tabs.AddRange(samples.Skip(1));
                        Invalidate();
                        await Idle();
                        var current = data;
                        var draft = commit = "临时草稿";
                        await Menu(1);
                        Check(IsActiveTab(first) && data == current, "Opening context does not activate another repository");
                        await Capture("tab-menu");
                        var version = versions[second];
                        Key(PhysicalKey.F5);
                        await Idle();
                        Check(!MenuVisible && versions[second] > version && data == current && commit == draft, "F5 refreshes the targeted background tab");
                        await Menu(1);
                        Tap("cmd-editTab");
                        await Idle();
                        Check(title == "编辑仓库" && dialog != null && data == current, "Open background tab editor");
                        Tap("edit");
                        Root!.Input.DispatchTextInput("Aurora 核心库");
                        await Idle();
                        await Capture("edit-tab");
                        Tap("applyDialog");
                        await Idle();
                        Check(
                            Preferences.Load(SettingsPath).RepositoryNames.GetValueOrDefault(second) == "Aurora 核心库"
                                && projects.DisplayName(second) == "Aurora 核心库"
                                && prefs.Projects.Single().Members.SequenceEqual(samples)
                                && data == current
                                && commit == draft,
                            "Persist edit without switching or reordering"
                        );
                        await Menu(3, "tabClose");
                        Check(Find("cmd-closeRight").Classes.Contains("unavailable"), "Disable close right on last tab");
                        Tap("cmd-closeRight");
                        await Idle();
                        Check(MenuVisible && tabs.Count == 4, "Disabled close has no side effect");
                        Key(PhysicalKey.Escape);
                        await Idle();
                        Find("repoTab", 2).Focus();
                        Key(PhysicalKey.F10, KeyModifiers.Shift);
                        await Idle();
                        Check(tabMenuPath == third, "Shift+F10 targets focused tab");
                        Key(PhysicalKey.KeyW, KeyModifiers.Control);
                        await Idle();
                        Check(tabs.SequenceEqual(new[] { first, second, fourth }) && data == current, "Ctrl+W closes background target only");
                        await Menu(1);
                        Tap("cmd-closeRight");
                        await Idle();
                        Check(tabs.SequenceEqual(new[] { first, second }) && data == current && commit == draft, "Close right leaves current workspace unchanged");
                        tabs.AddRange([third, fourth]);
                        Invalidate();
                        await Idle();
                        Tap("repoTab", 3);
                        await Idle();
                        Check(IsActiveTab(fourth), "Left click still switches");
                        await Menu(1);
                        Tap("cmd-closeRight");
                        await Idle();
                        Check(tabs.SequenceEqual(new[] { first, second }) && IsActiveTab(second), "Close right including active tab");
                        tabs.Add(third);
                        Invalidate();
                        await Idle();
                        await Menu(0);
                        Tap("cmd-closeOthers");
                        await Idle();
                        Check(tabs.SequenceEqual(new[] { first }) && IsActiveTab(first) && commit == draft, "Close others activates target and restores its draft");
                        HostWindow!.Resize(new Size(1080, 660));
                        for (var i = 0; i < 50 && HostWindow.ClientSize.Width != 1080; i++)
                            await Task.Delay(50);
                        Invalidate();
                        await Idle();
                        Check(HostWindow.ClientSize.Width == 1080, "Narrow header layout");
                        await Menu(0);
                        Check(Find("cmd-closeOthers").Classes.Contains("unavailable") && Find("cmd-closeRight").Classes.Contains("unavailable"), "Single tab disabled commands");
                        await Capture("tab-single");
                        current = data;
                        Tap("cmd-refreshTab");
                        await Idle();
                        Check(!ReferenceEquals(data, current) && IsActiveTab(first) && commit == draft, "Menu refresh current tab");
                        tabs.AddRange([second, third]);
                        Invalidate();
                        await Idle();
                        await Menu(0);
                        Tap("cmd-closeTab");
                        await Idle();
                        Check(IsActiveTab(second) && tabs.Count == 2, "Close current picks right neighbor");
                        Tap("tabClose", 1);
                        await Idle();
                        Check(IsActiveTab(second) && tabs.Count == 1, "Click x on background tab");
                        tabs.Add(third);
                        Invalidate();
                        await Idle();
                        Tap("repoTab", 1);
                        await Idle();
                        await Menu(1);
                        Tap("cmd-closeTab");
                        await Idle();
                        Check(IsActiveTab(second) && tabs.Count == 1, "Close last visible tab picks left neighbor");
                        var missing = Path.Combine(output, "absent-repo");
                        tabs.Add(missing);
                        Invalidate();
                        await Idle();
                        await Menu(1);
                        Key(PhysicalKey.KeyE, KeyModifiers.Control);
                        await Task.Delay(250);
                        Check(
                            error?.Contains(missing) == true
                                && !MenuVisible
                                && IsActiveTab(second)
                                && toast?.Kind == ToastKind.Error
                                && toast.Message.StartsWith("找不到仓库目录")
                                && (toast.Details ?? toast.Message) == error
                                && Names("alert").Length == 0,
                            "Ctrl+E reports the missing folder at the top"
                        );
                        error = null;
                        Invalidate();
                        await Idle();
                        await Menu(1);
                        Tap("cmd-closeOthers");
                        await Task.Delay(250);
                        while (busy != "" || tabRead != null)
                            await Task.Delay(50);
                        Check(toast?.Kind == ToastKind.Error && IsActiveTab(second) && tabs.Count == 2, "Missing replacement keeps current tab open");
                        error = null;
                        tabs.Remove(missing);
                        Invalidate();
                        await Idle();
                        Find("repoTab").Focus();
                        Key(PhysicalKey.KeyW, KeyModifiers.Control);
                        await Idle();
                        Check(
                            home && tabs.Count == 0 && prefs.Recent.Count == 4 && prefs.Projects.Single().Members.Count == 4,
                            "Closing final tab returns home, keeps repositories"
                        );
                        tabs.AddRange([first, second]);
                        Invalidate();
                        await Idle();
                        await Menu(0);
                        Tap("cmd-closeOthers");
                        await Idle();
                        Check(home && tabs.Count == 1 && tabs[0] == first, "Home stays selected when closing background tabs");
                        File.WriteAllText(Path.Combine(output, "tabs-ok.txt"), "Passed");
                        return;
                    }
                    if (testWatch)
                    {
                        var client = repo!;
                        var homeFile = client.WorkPath("Home.cs");
                        var extra = client.WorkPath("Welcome.cs");
                        Check(data.Changes.Length == 0 && !File.Exists(extra), "Clean isolated watch fixture");
                        var original = File.ReadAllText(homeFile);
                        const string longRef = "feature/quick-navigation-and-keyboard-shortcuts";
                        async Task ExternalSwitch(string name) => (await Runner.Run(client.Root, "git", ["switch", name])).Require();
                        var timings = new List<string>();
                        async Task WaitFor(Func<bool> ready, string what)
                        {
                            var start = Environment.TickCount64;
                            while (!ready() && Environment.TickCount64 - start < 6500)
                                await Task.Delay(40);
                            timings.Add(what + " " + (Environment.TickCount64 - start) + " ms");
                            File.WriteAllLines(Path.Combine(output, "checks.txt"), timings);
                            Check(ready(), what);
                            await Task.Delay(100);
                        }
                        try
                        {
                            Tap("nav", 1);
                            await Idle();
                            Check(Names("unavailable").Length == 2 && Names("mutedTool").Length == 1, "Clean disabled actions");
                            Tap("commitInput");
                            await Idle();
                            await Capture("composer-empty");
                            Root!.Input.DispatchTextInput("feat(home): 添加欢迎标题");
                            await Idle();
                            Check(commit == "feat(home): 添加欢迎标题", "Type message");
                            await Capture("composer-title");
                            File.WriteAllText(homeFile, "public class Home {\n    public string Title => \"Aurora\";\n}\n");
                            await WaitFor(() => data.Changes.Length == 1 && picked?.Path == "Home.cs" && patch.Contains("+    public string Title"), "First external save");
                            Root.Input.DispatchTextInput("栏");
                            await Idle();
                            Check(commit.EndsWith("标题栏"), "Message focus survived refresh");
                            Key(PhysicalKey.Enter);
                            Root.Input.DispatchTextInput("显示项目名称");
                            await Idle();
                            File.WriteAllText(homeFile, "public class Home {\n    public string Title => \"Aurora UI\";\n}\n");
                            await WaitFor(() => patch.Contains("Aurora UI"), "Repeated edit refreshes same file diff");
                            Root.Input.DispatchTextInput("，方便区分当前仓库。");
                            await Idle();
                            Check(commit == "feat(home): 添加欢迎标题栏\n显示项目名称，方便区分当前仓库。", "Single newline and focus survive refresh");
                            var draft = commit;
                            await client.Stage(data.Changes.Single());
                            await WaitFor(() => stagedSide && data.Changes.Single().Staged && Names("unavailable").Length == 0, "External staging");
                            File.WriteAllText(extra, "public class Welcome {}\n");
                            await WaitFor(() => data.Changes.Length == 2, "New untracked file");
                            Check(stagedSide && picked?.Path == "Home.cs" && commit == draft, "Selection and draft stay put");
                            await Capture("composer-live");
                            await CheckMissingModel("aiDraft");
                            File.Delete(extra);
                            await Task.Delay(650);
                            Check(dialog != null && data.Changes.Length == 2, "Dialog remains stable");
                            Dismiss();
                            await WaitFor(() => data.Changes.Length == 1, "Deferred refresh after dialog");
                            await client.Unstage(data.Changes.Single());
                            await WaitFor(() => !stagedSide && data.Changes.Single().Unstaged, "External unstage");
                            Tap("nav");
                            await Idle();
                            var history = data.History;
                            File.WriteAllText(homeFile, original);
                            await WaitFor(() => data.Changes.Length == 0, "History badge on clean");
                            Check(data.History == history && commit == draft, "Do not replace history or draft");
                            File.WriteAllText(extra, "public class Welcome {}\n");
                            Tap("nav", 1);
                            await WaitFor(() => picked?.Name == "Welcome.cs" && patch.Contains("Welcome"), "Enter workspace after external save");
                            File.Delete(extra);
                            await WaitFor(() => picked == null && patch == "" && data.Changes.Length == 0, "Empty after external delete");
                            Check(commit == draft && Names("unavailable").Length == 2 && Find("composer").BoundingRect.Height < 240, "Compact composer and preserved draft");
                            await ExternalSwitch(longRef);
                            await WaitFor(() => data.Branch == longRef, "External checkout");
                            HostWindow!.Resize(new Size(1080, 660));
                            await Task.Delay(450);
                            await Task.Run(() =>
                            {
                                for (var i = 0; i < 80; i++)
                                    File.WriteAllText(homeFile, "public class Home {\n    public int Limit => " + i + ";\n}\n");
                            });
                            await WaitFor(() => patch.Contains("=> 79;"), "Last save of burst");
                            Tap("commitInput");
                            await Idle();
                            await Capture("composer-compact");
                            Check(
                                Find("currentRef").BoundingRect.Right <= Find("composer").BoundingRect.Right
                                    && Find("pushBtn").BoundingRect.Right <= Find("composer").BoundingRect.Right,
                                "Compact controls fit"
                            );
                            File.WriteAllText(homeFile, original);
                            await ExternalSwitch("admin");
                            await WaitFor(() => data.Branch == "admin" && data.Changes.Length == 0, "Branch restored");
                            var sandbox = Path.Combine(output, "Aurora.Sandbox");
                            await Open(sandbox);
                            await Idle();
                            File.WriteAllText(extra, "public class Welcome {}\n");
                            await Task.Delay(950);
                            Check(data.Changes.Length == 0 && repo!.Root == sandbox && commit == "", "Previous watcher detached");
                            await Open(client.Root);
                            await Idle();
                            Tap("nav", 1);
                            await Idle();
                            await WaitFor(() => picked?.Name == "Welcome.cs" && commit == draft, "Restore draft and reattach watcher");
                            File.Delete(extra);
                            await WaitFor(() => data.Changes.Length == 0, "Watcher active after reopening");
                            return;
                        }
                        finally
                        {
                            await client.Unstage(null);
                            await ExternalSwitch("admin");
                            File.WriteAllText(homeFile, original);
                            if (File.Exists(extra))
                                File.Delete(extra);
                        }
                    }
                    if (testFiles)
                    {
                        void WorkKey(PhysicalKey key, string name)
                        {
                            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                            {
                                var ev = new RawKeyEvent(type, key, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(ms += 40));
                                Root!.Input.DispatchKey(ev, name);
                            }
                        }
                        int FileIndex(string name) => Array.IndexOf(Names("changeItem"), name);
                        async Task Menu(string name)
                        {
                            if (dialog != null)
                                Dismiss();
                            if (MenuVisible)
                                CloseBranchMenu();
                            await Idle();
                            var i = FileIndex(name);
                            Check(i >= 0, "Missing file " + name);
                            Tap("changeItem", i, PointerButtons.Right);
                            await Idle();
                            Check(workMenu?.Files.Any(c => c.Path == name) == true && Find("refPopup").BoundingRect.Bottom <= HostWindow!.ClientSize.Height, "File menu " + name);
                        }
                        if (data.Merging)
                        {
                            await Menu("Search.cs");
                            Check(
                                Names("cmd-ours").Length == 1
                                    && Names("cmd-theirs").Length == 1
                                    && Names("cmd-resolved").Length == 1
                                    && Names("cmd-stageFile").Length == 0
                                    && Names("cmd-discardFile").Length == 0,
                                "Conflict choices"
                            );
                            await Capture("work-conflict");
                            Tap("cmd-theirs");
                            await Idle();
                            Check(title == SideCaption(false), "Confirm incoming resolution");
                            await Capture("choose-incoming");
                            Dismiss();
                            await Menu("Search.cs");
                            Tap("cmd-resolve");
                            await Idle();
                            Check(merge?.Pending > 0, "Open merge editor from working copy menu");
                            return;
                        }
                        if (data.Changes.Length == 0)
                        {
                            Tap("nav", 1);
                            await Idle();
                            Check(
                                Names("changeHead").Length == 2 && Names("groupDiscard").Length == 0 && Names("groupStash").Length == 0,
                                "No destructive actions on empty worktree"
                            );
                            Check(Find("fileGroup").BoundingRect.Height <= 34 && Find("fileGroup", 1).BoundingRect.Height <= 34, "Empty rows compact");
                            await Capture("work-empty");
                            return;
                        }
                        Check(data.Changes.Length == 5, "Workspace fixture");
                        var head = data.Head;
                        var initial = data.Changes;
                        Tap("commitRow", 3);
                        await Idle();
                        Tap("branchBtn");
                        await Idle();
                        Check(dialog == null && page == "history" && data.History[selected].Id == head, "Click current branch locates HEAD without popup");
                        await Capture("head-location");
                        Tap("nav", 1);
                        await Idle();
                        Check(
                            Find("changeHead").BoundingRect.Height <= 29 && Names("groupStash").Length == 2 && Names("groupDiscard").Length == 1 && Names("groupStage").Length == 2,
                            "Compact group actions"
                        );
                        await Capture("work-actions");
                        Tap("groupStash");
                        await Idle();
                        Check(title == "储藏更改" && Names("stashChoice").Length == 5, "Group stash selection");
                        Dismiss();
                        await Idle();
                        Tap("groupDiscard");
                        await Idle();
                        Check(title == "放弃所有未暂存更改" && Names("workName").Length == 3, "Review only unstaged files");
                        await Capture("discard-group");
                        Dismiss();
                        await Idle();
                        Check((await repo!.Load()).Changes.SequenceEqual(initial), "Dismissing discard leaves all changes");
                        await Menu("Search.cs");
                        Check(Names("cmd-fileHistory").Length == 1 && Names("cmd-assume").Length == 1 && Names("cmd-fileAI").Length == 0, "Unstaged actions");
                        await Capture("work-menu");
                        WorkKey(PhysicalKey.Delete, "Delete");
                        await Idle();
                        Check(title == "丢弃未暂存的更改" && dialog != null, "Delete opens discard confirmation");
                        await Capture("discard-review");
                        await Menu("Search.cs");
                        Tap("cmd-fileHistory");
                        await Idle();
                        Check(Names("historyChoice").Length >= 2, "File history");
                        await Capture("file-history");
                        var targetId = Names("historyChoice")[1];
                        Tap("historyChoice", 1);
                        await Idle();
                        Check(dialog == null && data.History[selected].Id == targetId, "File history locates graph target");
                        Tap("nav", 1);
                        await Idle();
                        await Menu("Search.cs");
                        Tap("cmd-fileBlame");
                        await Idle();
                        Check(Names("blameChoice").Length >= 5, "Blame rows");
                        await Capture("file-blame");
                        Tap("blameChoice");
                        await Idle();
                        Check(dialog == null && page == "history", "Blame navigation");
                        Tap("nav", 1);
                        await Idle();
                        await Menu("CommandPalette.cs");
                        Check(Names("cmd-fileHistory").Length == 0 && Names("cmd-ignoreFiles").Length == 1, "Untracked actions");
                        Tap("cmd-ignoreFiles");
                        await Idle();
                        Check(Names("cmd-ignoreExt").Length == 1, "Ignore submenu");
                        await Capture("ignore-choices");
                        Tap("cmd-ignoreExact");
                        await Idle();
                        Check(title == "添加到 .gitignore", "Review ignore");
                        Dismiss();
                        await Idle();
                        await Menu("Home.cs");
                        Check(Names("cmd-fileAI").Length == 1 && Names("cmd-discardFile").Length == 0, "Staged actions");
                        await Capture("index-menu");
                        await CheckMissingModel("cmd-fileAI");
                        Dismiss();
                        await Idle();
                        Tap("changeItem", FileIndex("Search.cs"));
                        await Idle();
                        Tap("changeItem", FileIndex("Theme.cs"), mods: KeyModifiers.Control);
                        await Idle();
                        await Menu("Search.cs");
                        Check(workMenu?.Files.Length == 2 && Names("cmd-stageFile").Length == 1, "Multiple unstaged files");
                        await Capture("multi-work");
                        WorkKey(PhysicalKey.Space, " ");
                        await Idle();
                        Check(data.Changes.Count(x => x.Staged) == 4, "Stage two paths");
                        Tap("changeItem", FileIndex("Search.cs"));
                        await Idle();
                        Tap("changeItem", FileIndex("Theme.cs"), mods: KeyModifiers.Shift);
                        await Idle();
                        await Menu("Theme.cs");
                        Check(workMenu?.Files.Length == 2, "Selected index range");
                        Tap("cmd-stageFile");
                        await Idle();
                        Check(data.Changes.SequenceEqual(initial), "Unstage selected paths only");
                        await Menu("Search.cs");
                        Tap("cmd-assume");
                        await Idle();
                        Tap("applyDialog");
                        await Idle();
                        Check(FileIndex("Search.cs") == -1, "Temporarily ignore file");
                        Tap("showAssumed");
                        await Idle();
                        Tap("restoreOne");
                        await Idle();
                        Check(data.Changes.SequenceEqual(initial), "Restore assumed file");
                        HostWindow!.Resize(new Size(1080, 660));
                        await Task.Delay(450);
                        await Menu("Search.cs");
                        await Capture("compact-work-menu");
                        Check(data.Head == head && data.Changes.SequenceEqual(initial), "Repository preserved");
                        return;
                    }
                    if (testStash)
                    {
                        async Task Ready(PreviewBrowser? browser)
                        {
                            for (var i = 0; i < 120 && browser?.Patch == null && browser?.Failure == null; i++)
                                await Task.Delay(70);
                            Check(browser?.Patch != null, browser?.Failure ?? "No preview");
                            await Idle();
                        }
                        var initial = data.Changes;
                        var original = data.Stashes.Length;
                        Check(original == 2 && initial.Length == 3 && data.History.Length >= 7, "Unexpected stash fixture");
                        Tap("commitRow", 5, mods: KeyModifiers.Control);
                        await Idle();
                        await Ready(revisionBrowser);
                        var pair = revisionBrowser!.Files!.Pair!;
                        Check(pair.Left.Id == data.History[5].Id && pair.Right.Id == data.History[0].Id && Names("activeRev").Length == 2, "Pair order");
                        var search = Array.IndexOf(Names("previewFile"), "Search.cs");
                        Check(search >= 0, "Missing Search diff");
                        Tap("previewFile", search);
                        await Ready(revisionBrowser);
                        Check(revisionBrowser.Patch!.Contains("+public const int Limit = 40;"), "Old to new");
                        await Capture("commit-pair");
                        var size = HostWindow!.ClientSize;
                        HostWindow.Resize(new Size(1080, 660));
                        await Task.Delay(500);
                        Check(Find("endPair").BoundingRect.Right <= Find("pairHeader").BoundingRect.Right, "Compact pair buttons clipped");
                        await Capture("pair-small");
                        HostWindow.Resize(size);
                        await Task.Delay(500);
                        Tap("parallelMode");
                        await Idle();
                        Tap("flipPair");
                        await Idle();
                        await Ready(revisionBrowser);
                        Check(revisionBrowser.Files!.Pair!.Right.Id == pair.Left.Id && revisionBrowser.Patch!.Contains("-public const int Limit = 40;"), "Reversed pair");
                        Tap("expandPair");
                        await Idle();
                        Check(Names("compareSheet").Length == 1, "Expanded comparison");
                        await Capture("pair-expanded");
                        Tap("closeComparison");
                        await Idle();
                        Tap("commitRow", 2, mods: KeyModifiers.Shift);
                        await Idle();
                        Check(selectedCommits.Count == 4 && Names("manyCommits").Length == 1, "Shift selection");
                        Tap("commitRow", 4, PointerButtons.Right);
                        await Idle();
                        Check(Names("cmd-endpoints").Length == 1 && selectedCommits.Count == 4, "Multi context");
                        Tap("cmd-endpoints");
                        await Idle();
                        await Ready(revisionBrowser);
                        Check(selectedCommits.Count == 2, "Compare endpoints");
                        Tap("commitRow", 5, mods: KeyModifiers.Control);
                        await Idle();
                        Check(selectedCommits.Count == 0 && data.History[selected].Id == data.History[2].Id && details != null, "Ctrl deselect");
                        Tap("commitRow", 4, mods: KeyModifiers.Control);
                        await Idle();
                        Tap("commitRow", 1);
                        await Idle();
                        Check(details != null && selected == 1 && selectedCommits.Count == 0 && revisionBrowser == null, "Plain click cancels pair");
                        Tap("searchInput");
                        Root!.Input.DispatchTextInput("search");
                        await Idle();
                        Check(Names("commitRow").Length >= 3, "History search");
                        Tap("commitRow", 0);
                        await Idle();
                        Tap("commitRow", 1, mods: KeyModifiers.Shift);
                        await Idle();
                        Check(selectedCommits.Count == 2 && SelectedRows().All(r => r.Subject.Contains("search")), "Visible range only");
                        await Ready(revisionBrowser);
                        Tap("clear", 1);
                        await Idle();
                        Check(selectedCommits.Count == 0 && historyFilter == "", "Clear search resets selection");
                        Tap("nav", 1);
                        await Idle();
                        Check(page == "work", "Workspace navigation");
                        Tap("changeItem", 0);
                        await Idle();
                        Tap("changeItem", 1, mods: KeyModifiers.Control);
                        await Idle();
                        Check(workSelection.Count == 2, "Worktree multi-selection");
                        Tap("changeItem", 1, PointerButtons.Right);
                        await Idle();
                        await Capture("stash-menu");
                        Tap("cmd-stashFiles");
                        await Idle();
                        Check(Names("stashChoice").Length == 3, "Stash file dialog");
                        Tap("edit");
                        Root!.Input.DispatchTextInput("命令面板与搜索阈值调整");
                        await Idle();
                        await Capture("stash-files");
                        Tap("applyDialog");
                        await Idle();
                        Check(data.Changes is [{ Path: "Home.cs", Staged: true }] && data.Stashes.Length == original + 1, "Save selection from context menu");
                        Tap("nav", 2);
                        await Idle();
                        await Ready(stashBrowser);
                        Check(stashBrowser!.Files!.Detail.Files.Length == 2, "Stash contains selected files only");
                        Tap("popStored");
                        await Idle();
                        Tap("applyDialog");
                        await Idle();
                        Check(InWork && data.Changes.SequenceEqual(initial) && data.Stashes.Length == original, "Restore files next to untouched staged file");
                        Tap("stashAction");
                        await Idle();
                        Check(Names("storeUntracked").Length == 1, "Global stash options");
                        Dismiss();
                        await Idle();
                        Tap("groupStash", 1);
                        await Idle();
                        Check(Names("storeUntracked").Length == 0 && Names("storeStaged").Length == 1, "Only staged dialog");
                        Dismiss();
                        await Idle();
                        Tap("stashAction");
                        await Idle();
                        Tap("edit");
                        Root!.Input.DispatchTextInput("命令面板与首页调整");
                        await Idle();
                        await Capture("stash-dialog");
                        Tap("applyDialog");
                        await Idle();
                        Check(data.Stashes.Length == original + 1 && data.Changes.Length == 0, "Create stash from work area");
                        Tap("nav", 2);
                        await Idle();
                        await Ready(stashBrowser);
                        Check(stashBrowser!.Files!.Detail.Files.Length == 3 && page == "stash", "Stash navigation");
                        Tap("inlineMode");
                        await Idle();
                        await Capture("stash-page");
                        HostWindow.Resize(new Size(1080, 660));
                        await Task.Delay(500);
                        Check(Find("applyStored").BoundingRect.Right <= Find("storageActions").BoundingRect.Right, "Compact stash actions clipped");
                        await Capture("stash-small");
                        HostWindow.Resize(size);
                        await Task.Delay(500);
                        Tap("showIndex");
                        await Idle();
                        await Ready(stashBrowser);
                        Check(stashBrowser.Files!.Detail.Files.Length == 1, "Stored index");
                        Tap("stashRow", 1, PointerButtons.Right);
                        await Idle();
                        await Ready(stashBrowser);
                        Check(Names("cmd-popStored").Length == 1 && selectedStash?.Index == 1, "Stash context menu");
                        await Capture("stash-actions");
                        CloseBranchMenu();
                        await Idle();
                        Tap("stashRow");
                        await Idle();
                        await Ready(stashBrowser);
                        Tap("popStored");
                        await Idle();
                        Tap("restoreIndex");
                        await Idle();
                        await Capture("pop-stash");
                        Tap("applyDialog");
                        await Idle();
                        Check(InWork && data.Stashes.Length == original && data.Changes.SequenceEqual(initial), "Pop restored staging");
                        await Capture("restored-stash");
                        return;
                    }
                    if (testCommitFlow)
                    {
                        var original = data.Head;
                        var chosenPath = Path.Combine(repo!.Root, "Search.cs");
                        var old = File.ReadAllText(chosenPath);
                        var topic = data.LocalRefs["topic/search"].Tip;
                        Tap("commitRow", Array.IndexOf(Names("commitRow"), topic), PointerButtons.Right);
                        await Idle();
                        Check(commitMenu?.Id == topic, "Pick from selected topic");
                        Tap("cmd-pick");
                        await Idle();
                        Tap("applyDialog");
                        await Idle();
                        await Capture("pick-conflict");
                        Check(InWork && data.Pending?.Id == topic && Names("pendingBanner").Length == 1, "Cherry-pick conflict banner");
                        Tap("abortPending");
                        await Idle();
                        Tap("applyDialog");
                        await Idle();
                        Check(data.Head == original && data.Pending == null && old == File.ReadAllText(chosenPath) && data.Changes.Length == 0, "Abort should restore files");
                        Tap("nav", 0);
                        await Idle();
                        Tap("commitRow", Array.IndexOf(Names("commitRow"), topic), PointerButtons.Right);
                        await Idle();
                        Tap("cmd-detach");
                        await Idle();
                        Tap("applyDialog");
                        await Idle();
                        Check(data.Head == topic && data.Branch == "HEAD" && data.History[selected].Id == topic, "Detached checkout and selection");
                        await Capture("detached-head");
                        await HitRef("localBranch", "admin", twice: true);
                        Check(data.Branch == "admin" && data.Head == original && data.Changes.Length == 0, "Return to original branch");
                        return;
                    }
                    if (testHistoryMenus)
                    {
                        var row = data.History.First(x => x.Labels.Length == 0 && x.Parents.Length == 1);
                        var fork = data.History.Single(x => x.Labels.Any(l => l.Name == "qyk/重构招聘"));
                        var tagged = data.History.Single(x => x.Labels.Any(l => l.Tag));
                        var tip = data.History.First(x => x.Id == data.Head);
                        async Task Context(Revision r)
                        {
                            if (dialog != null)
                                Dismiss();
                            if (MenuVisible)
                                CloseBranchMenu();
                            await Idle();
                            var index = Array.IndexOf(Names("commitRow"), r.Id);
                            var el = Find("commitRow", index);
                            var list = Find("historyRows");
                            if (el.BoundingRect.Bottom > list.BoundingRect.Bottom || el.BoundingRect.Top < list.BoundingRect.Top)
                            {
                                historyScroll.JumpTo(0, historyScroll.OffsetY + el.BoundingRect.Center.Y - list.BoundingRect.Center.Y);
                                await Idle();
                            }
                            Tap("commitRow", index, PointerButtons.Right);
                            await Idle();
                            Check(commitMenu?.Id == r.Id && data.History[selected].Id == r.Id, "Context target " + r.Short);
                            Check(Find("commitPopup").BoundingRect.Bottom <= HostWindow!.ClientSize.Height, "Root menu clipped");
                        }
                        await Context(row);
                        await Capture("revision-menu");
                        Check(inCurrent && Names("cmd-merge").Length == 0 && Names("cmd-interactive").Length == 1, "Ancestor menu");
                        var overCopy = new RawPointerEvent(
                            RawPointerEventType.Move,
                            PointerType.Mouse,
                            1,
                            Find("cmd-copy").BoundingRect.Center,
                            PointerButtons.None,
                            PointerButtons.None,
                            KeyModifiers.None,
                            TimeSpan.FromMilliseconds(ms += 400),
                            0,
                            0,
                            0,
                            false
                        );
                        Root!.Input.DispatchPointer(overCopy);
                        await Idle();
                        await Capture("revision-copy");
                        Check(Names("cmd-message").Length == 1 && Names("cmd-commitDate").Length == 1, "Copy choices");
                        Key(PhysicalKey.Escape);
                        await Idle();
                        Check(commitMenu != null && openChild == null, "Close flyout");
                        Tap("cmd-interactive");
                        await Idle();
                        await Capture("revision-interactive");
                        Tap("cmd-reword");
                        await Idle();
                        await Capture("revision-reword");
                        Check(title == "交互式变基" && Names("rewordBox").Length == 1, "Reword preset");
                        await Context(row);
                        Tap("cmd-reset");
                        await Idle();
                        await Capture("revision-reset");
                        Tap("resetHard");
                        await Idle();
                        await Capture("revision-hard");
                        Check(Names("applyDialog").Length == 1 && Names("edit").Length == 0, "Hard reset requires no typed confirmation");
                        await Context(fork);
                        await Capture("revision-branch");
                        Check(!inCurrent && Names("cmd-rebase").Length == 1 && Names("cmd-merge").Length == 1, "Unmerged menu");
                        Key(PhysicalKey.ArrowDown);
                        await Idle();
                        Key(PhysicalKey.ArrowRight);
                        await Idle();
                        Check(Names("flyout").Length == 1 && Names("cmd-switch").Length > 0, "Open branch menu from keyboard");
                        await Capture("revision-local");
                        Key(PhysicalKey.ArrowLeft);
                        await Idle();
                        Key(PhysicalKey.Escape);
                        await Idle();
                        Check(!MenuVisible, "Escape closes menu");
                        await Context(fork);
                        Tap("cmd-pick");
                        await Idle();
                        await Capture("revision-pick");
                        Check(title == "挑选提交", "Cherry-pick dialog");
                        await Context(row);
                        Tap("cmd-revert");
                        await Idle();
                        Check(title == "回滚提交", "Revert dialog");
                        await Context(fork);
                        Tap("cmd-detach");
                        await Idle();
                        Check(title == "检出此提交", "Detach dialog");
                        await Context(fork);
                        Tap("cmd-merge");
                        await Idle();
                        Check(title == "合并分支", "History merge dialog");
                        await Context(fork);
                        Tap("cmd-rebase");
                        await Idle();
                        Check(title.StartsWith("变基"), "History rebase dialog");
                        await Context(fork);
                        Tap("cmd-compare");
                        await Idle();
                        await Capture("revision-compare");
                        Check(Names("comparedFile").Length > 0, "History comparison");
                        await Context(tagged);
                        Tap("cmd-tag-v1.2.0");
                        await Idle();
                        Check(Names("cmd-deleteTag").Length == 1, "Tag submenu");
                        await Capture("revision-tag");
                        await Context(row);
                        Key(PhysicalKey.KeyB, KeyModifiers.Control | KeyModifiers.Shift);
                        await Idle();
                        Check(title == "新建分支" && dialog != null, "Branch shortcut");
                        await Context(row);
                        Key(PhysicalKey.KeyT, KeyModifiers.Control | KeyModifiers.Shift);
                        await Idle();
                        Check(title == "新建标签" && dialog != null, "Tag shortcut");
                        await Context(tip);
                        Check(Names("cmd-reset").Length == 0 && Names("cmd-detach").Length == 0, "No reset or detach at HEAD");
                        CloseBranchMenu();
                        HostWindow!.Resize(new Size(1080, 660));
                        await Task.Delay(450);
                        await Context(row);
                        Tap("cmd-interactive");
                        await Idle();
                        await Capture("revision-compact");
                        Check(Find("flyout").BoundingRect.Right <= 1080 && Find("flyout").BoundingRect.Bottom <= 660, "Compact flyout clipped");
                        var longest = data.History.FirstOrDefault(r => r.Labels.Any(l => l.Name.Contains("LongFeatureName")));
                        if (longest != null)
                        {
                            await Context(longest);
                            Tap("cmd-remote-" + longest.Labels.First(l => l.Remote).Name);
                            await Idle();
                            var box = Find("commitPopup").BoundingRect;
                            var child = Find("flyout").BoundingRect;
                            Check(child.Right <= box.Left || child.Left >= box.Right, "Long branch flyout overlaps primary menu");
                        }
                        CloseBranchMenu();
                        Update(() => historyFilter = fork.Short);
                        await Idle();
                        await Context(fork);
                        Check(Names("commitRow").Length == 1, "Filtered context menu");
                        Check(data.Branch == "admin" && data.Head == tip.Id && data.Pending == null, "Menu preview changed repository");
                        return;
                    }
                    if (testOperations)
                    {
                        const string topic = "qyk/重构招聘";
                        async Task Command(string cls, string branch, string action, string expected)
                        {
                            if (dialog != null)
                            {
                                Dismiss();
                                await Idle();
                            }
                            await HitRef(cls, branch, true);
                            Check(menuBranch == branch, "Missing menu " + branch);
                            Tap("cmd-" + action);
                            await Idle();
                            Check(dialog != null && title == expected, "Dialog " + expected + " for " + branch);
                        }
                        await Command("localBranch", "admin", "push", "推送分支");
                        await Capture("push");
                        Tap("pushForce");
                        await Idle();
                        Check(accept == "安全强推", "Force-with-lease labels the push action");
                        await Capture("lease");
                        Tap("pickDestination");
                        await Idle();
                        await Capture("targets");
                        Check(Names("remoteChoiceRow").Length > 1, "No destination picker");
                        Tap("remoteChoiceRow", 0);
                        await Idle();
                        Check(accept == "推送", "Changing destination clears force mode");
                        await Command("remoteBranch", name, "pull", "拉取分支");
                        Tap("pullRebase");
                        await Idle();
                        Tap("pullStash");
                        await Idle();
                        await Capture("pull");
                        await Command("localBranch", topic, "merge", "合并分支");
                        Tap("mergeNoFastForward");
                        await Idle();
                        Tap("mergeEdit");
                        await Idle();
                        Tap("testMerge");
                        await Idle();
                        await Capture("merge-options");
                        await Command("localBranch", topic, "interactive", "交互式变基");
                        Tap("replayReword");
                        await Idle();
                        await Capture("interactive-options");
                        await Command("localBranch", topic, "delete", "删除本地分支");
                        Check(
                            Names("applyDialog").Length == 0 && !Walk(Root!.RootElement).Any(e => e.HasClass("modal") && Walk(e).OfType<InputElement>().Any()),
                            "Protect unmerged branch without extra text prompt"
                        );
                        Tap("forceDelete");
                        await Idle();
                        await Capture("force-delete");
                        Check(
                            accept == "强制删除"
                                && Names("applyDialog").Length == 1
                                && !Walk(Root!.RootElement).Any(e => e.HasClass("modal") && Walk(e).OfType<InputElement>().Any()),
                            "Force delete enables directly without secondary branch-name input"
                        );
                        Tap("alsoRemote");
                        await Idle();
                        await Capture("delete-local-remote");
                        Check(
                            accept == "删除本地和远程分支"
                                && Names("applyDialog").Length == 1
                                && !Walk(Root!.RootElement).Any(e => e.HasClass("modal") && Walk(e).OfType<InputElement>().Any()),
                            "Deleting local and remote branch stays directly clickable without secondary confirmation"
                        );
                        Tap("forceDelete");
                        await Idle();
                        Check(Names("applyDialog").Length == 0, "Unchecking force delete keeps unmerged branch protected");
                        await Command("remoteRoot", "origin", "editRemote", "编辑远程仓库");
                        Tap("separatePush");
                        await Idle();
                        await Capture("edit-remote");
                        await Command("remoteRoot", "origin", "delete", "移除远程仓库");
                        await Capture("remove-remote");
                        Dismiss();
                        await Idle();
                        await Click("manageRemotes");
                        await Idle();
                        await Capture("manage");
                        await Click("addRemote");
                        await Idle();
                        Check(dialog != null && title == "添加远程仓库", "Manage remotes add action");
                        await Command("localBranch", topic, "compare", "比较分支");
                        Check(Names("comparedFile").Length > 1, "Empty comparison");
                        Tap("comparedFile", Array.IndexOf(Names("comparedFile"), "Recruitment.cs"));
                        await Idle();
                        await Capture("compare");
                        Tap("parallelMode");
                        await Idle();
                        await Capture("parallel");
                        Tap("searchInput", Names("searchInput").Length - 1);
                        Root!.Input.DispatchTextInput("Ho");
                        Root.Input.DispatchTextInput("me.cs");
                        await Idle();
                        for (var retry = 0; retry < 50 && Names("codeScroll").Length == 0; retry++)
                            await Task.Delay(60);
                        Check(Names("comparedFile").SequenceEqual(["Home.cs"]) && Names("codeScroll").Length > 0, "Searching comparison must select a matching file and load it");
                        Root.Input.DispatchTextInput("zzz");
                        await Idle();
                        Check(Names("comparedFile").Length == 0 && Names("codeScroll").Length == 0, "No stale diff for empty results");
                        Tap("clear", Names("clear").Length - 1);
                        await Idle();
                        Check(Names("comparedFile").Length > 1, "Clear file search");
                        Tap("comparedFile", Array.IndexOf(Names("comparedFile"), "Recruitment.cs"));
                        await Idle();
                        Tap("swapRefs");
                        await Idle();
                        Tap("zoomComparison");
                        await Idle();
                        Check(Names("comparedFile").Length == 0 && Names("codeScroll").Length > 0, "Zoom comparison");
                        Tap("zoomComparison");
                        await Idle();
                        HostWindow!.Resize(new Size(1080, 660));
                        await Task.Delay(450);
                        await Capture("compact-compare");
                        await Command("localBranch", topic, "interactive", "交互式变基");
                        await Capture("compact-replay");
                        Check(data.Branch == "admin" && data.Rebase == null, "Opening a dialog changed the branch");
                        await Command("localBranch", topic, "delete", "删除本地分支");
                        var forceBox = Walk(Root!.RootElement).First(e => e.HasClass("forceDelete"));
                        forceBox.Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
                        foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                            Root.Input.DispatchKey(
                                new RawKeyEvent(type, PhysicalKey.Enter, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)),
                                "Enter"
                            );
                        await Idle();
                        await Capture("compact-force-delete");
                        Check(accept == "强制删除" && Names("applyDialog").Length == 1, "Compact window keyboard toggle enables force delete directly");
                        foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                            Root.Input.DispatchKey(
                                new RawKeyEvent(type, PhysicalKey.Escape, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)),
                                "Escape"
                            );
                        await Idle();
                        Check(dialog == null && data.LocalRefs.ContainsKey(topic), "Escape cancels delete without removing branch");
                        await Command("localBranch", topic, "delete", "删除本地分支");
                        Tap("forceDelete");
                        await Idle();
                        Tap("applyDialog");
                        await Idle();
                        Check(dialog == null && !data.LocalRefs.ContainsKey(topic), "Force delete completes directly without secondary confirmation");
                        return;
                    }
                    await Capture("initial");
                    Check(Names("remoteBranch").First() == "origin/master" && !Names("remoteBranch").Contains(nested), "Initial remote order or collapsed folders");
                    Tap("refPill", Array.IndexOf(Names("refPill"), name), PointerButtons.Right);
                    await Idle();
                    Check(commitMenu?.Id == data.RemoteByName(name)?.Tip && Names("cmd-remote-" + name).Length == 1 && menuTarget == null, "Remote badge opens its commit menu");
                    await Capture("badge-menu");
                    CloseBranchMenu();
                    await Idle();
                    Tap("refPill", Array.IndexOf(Names("refPill"), "MoondanceZ/customerservice"), PointerButtons.Right);
                    await Idle();
                    Check(
                        commitMenu?.Id == data.LocalRefs["MoondanceZ/customerservice"].Tip && Names("cmd-local-MoondanceZ/customerservice").Length == 1 && menuTarget == null,
                        "Local badge opens its commit menu"
                    );
                    CloseBranchMenu();
                    await Idle();
                    await HitRef("remoteRoot", "origin");
                    Check(Names("remoteBranch").Length == 0, "Collapse origin");
                    await HitRef("remoteRoot", "origin", true);
                    Check(menuTarget?.IsRoot == true, "Remote root context menu");
                    await Capture("root-menu");
                    Tap("cmd-address");
                    await Idle();
                    Check(dialog != null && title == "远程仓库", "Remote address");
                    Dismiss();
                    await Idle();
                    await HitRef("remoteRoot", "origin");
                    await HitRef("remoteBranch", name);
                    var deployTip = data.RemoteTrees.Single(t => t.Name == "origin").Branches["deploy"].Tip;
                    Check(locatedRemote && locatedBranch == name && data.Branch == "admin" && data.History[selected].Id == deployTip, "Locate remote commit without checkout");
                    await Capture("tree");
                    await HitRef("remoteBranch", name, true);
                    await Capture("remote-menu");
                    Check(
                        menuTarget?.Remote?.FullName == name && Names("branchAction").All(n => !n.Contains('…')) && Names("branchAction").Any(n => n.Contains("admin 至 " + name)),
                        "Remote branch context commands"
                    );
                    Tap("cmd-compare");
                    await Idle();
                    Check(dialog != null && title == "比较分支", "Compare remote");
                    Dismiss();
                    await Idle();
                    await HitRef("remoteBranch", name, twice: true);
                    await Capture("checkout");
                    Check(dialog != null && title == "检出远程分支" && data.Branch == "admin", "Double click opens tracking checkout");
                    Dismiss();
                    await Idle();
                    await HitRef("branchFolder", "origin/qyk");
                    Check(Names("remoteBranch").Contains(nested) && Names("localBranch").Contains("qyk/重构招聘"), "Independent local and remote folders");
                    await HitRef("remoteBranch", nested, true);
                    Tap("cmd-interactive");
                    await Idle();
                    await Capture("rebase");
                    Check(dialog != null && title == "交互式变基", "Remote rebase preview");
                    Dismiss();
                    await Idle();
                    await HitRef("remoteBranch", nested, true);
                    Tap("cmd-delete");
                    await Idle();
                    await Capture("delete");
                    Check(dialog != null && title == "删除远程分支" && data.Branch == "admin", "Remote delete requires confirmation");
                    Dismiss();
                    await Idle();
                    await HitRef("localBranch", "qyk/重构招聘", true);
                    await Capture("local-menu");
                    Check(menuTarget?.Remote == null && Names("branchAction").All(n => !n.Contains('…')), "Local menu suffixes");
                    CloseBranchMenu();
                    await Idle();
                    Update(() => FilterRefs("customerservice"));
                    await Idle();
                    await HitRef("localBranch", "MoondanceZ/customerservice");
                    await Capture("search");
                    Check(
                        Names("remoteBranch").Length == 2
                            && Names("localBranch").Length == 1
                            && Walk(Root!.RootElement).Any(e => e.HasClass("refPill") && e.TextContent == "MoondanceZ/customerservice"),
                        "Search reveals nested matches and full history branch labels"
                    );
                    await HitRef("remoteBranch", "origin/feature/MoondanceZ/customerservice", true);
                    await Capture("long-menu");
                    CloseBranchMenu();
                    await Idle();
                    HostWindow!.Resize(new Size(1080, 660));
                    await Task.Delay(450);
                    await Capture("compact");
                    var badges = Walk(Root!.RootElement).Where(e => e.HasClass("refPill")).ToArray();
                    Check(badges.Length > 0 && badges.All(e => e.TextContent == e.AriaLabel), "Compact history keeps full ref names");
                    Update(() => FilterRefs("LongFeatureName"));
                    await Idle();
                    await HitRef("remoteBranch", Names("remoteBranch").Single(), true);
                    await Capture("wrap");
                    Check(Find("branchPopup").BoundingRect.Right < 1080 && Find("cmd-merge").BoundingRect.Height > 26, "Wrap long menu rows within window");
                    CloseBranchMenu();
                    await Idle();
                    Update(() => FilterRefs(""));
                    await Idle();
                    Check(Names("remoteBranch").Contains(nested) && !Names("remoteBranch").Contains("origin/feature/customerservice"), "Clear search restores folders");
                    await Capture("restored");
                    await HitRef("localBranch", "MoondanceZ/customerservice", twice: true);
                    Check(data.Branch == "MoondanceZ/customerservice", "Long local checkout");
                    await Capture("current-long");
                    await HitRef("localBranch", "admin", twice: true);
                    Check(data.Branch == "admin", "Return to initial test branch");
                    return;
                }
                if (testRebase)
                {
                    string[] Names(string cls) => Walk(Root!.RootElement).Where(e => e.Classes.Contains(cls)).Select(e => e.AriaLabel ?? "").ToArray();
                    void Branch(string name, bool right = false, bool twice = false) =>
                        Tap("localBranch", Array.IndexOf(Names("localBranch"), name), right ? PointerButtons.Right : PointerButtons.Left, twice);
                    const string target = "qyk/迁移招聘V2";
                    var all = Names("localBranch");
                    Check(all.First() == "master" && all.Contains("feature/orders/search"), "Master not first or nested path lost");
                    Tap("branchFolder", Array.IndexOf(Names("branchFolder"), "feature"));
                    await Idle();
                    var visible = Names("localBranch");
                    Check(!visible.Contains("feature/orders/search") && visible.Contains(target), "Folder toggle");
                    await Capture("stable");
                    Branch("master", twice: true);
                    await Idle();
                    Check(data.Branch == "master" && visible.SequenceEqual(Names("localBranch")), "Tree moved after checkout");
                    await Capture("master");
                    Branch(target, true);
                    await Capture("menu");
                    Check(menuBranch == target, "Nested ref right click");
                    Tap("cmd-interactive");
                    await Idle();
                    await Capture("interactive");
                    Check(title == "交互式变基" && dialog != null, "Missing interactive preview");
                    Dismiss();
                    await Idle();
                    HostWindow!.Resize(new Size(1080, 660));
                    await Task.Delay(400);
                    Branch(target, true);
                    await Capture("small-menu");
                    Tap("cmd-rebase");
                    await Idle();
                    await Capture("confirm");
                    Check(dialog != null && title == "变基 (rebase)", "Rebase direction dialog");
                    Apply();
                    await Idle();
                    await Capture("paused");
                    Check(data.Rebase != null && InWork && dialog == null && data.Changes.Any(c => c.Conflict), "Rebase did not pause in work area");
                    await Click("changeItem");
                    await Capture("resolve");
                    merge!.ChooseRest(false);
                    await Click("applyResolution");
                    await Capture("resolved");
                    await Click("continueRebase");
                    await Idle();
                    await Capture("done");
                    Check(data.Branch == "master" && data.Rebase == null && visible.SequenceEqual(Names("localBranch")) && page == "history", "Rebase did not resume");
                    return;
                }
                if (data.Changes.Length > 0)
                {
                    Tap("localBranch", 1, twice: true);
                    await Idle();
                    await Capture("dirty");
                    Check(dialog != null && data.Branch == "main" && title == "切换分支", "Dirty branch switched without confirmation");
                    Dismiss();
                    await Task.Delay(150);
                    Tap("localBranch", 0);
                    await Idle();
                    Check(details!.Files.Length > 100, "Expected the many-files fixture on HEAD");
                    await Click("inspect1");
                    await Capture("files");
                    async Task Scroll(string cls)
                    {
                        var scroll = Find(cls).ScrollController ?? Find(cls).GetScrollContainer();
                        if (scroll == null || scroll.MaxOffset.Y <= 0)
                            throw new Exception("Not scrollable: " + cls);
                        scroll.JumpTo(0, scroll.MaxOffset.Y);
                        await Idle();
                    }
                    await Scroll("deltaFiles");
                    Check(changeLimit > 100, "Files did not grow");
                    await Scroll("codeScroll");
                    Check(mainDiff.Limit > 400, "Diff did not grow");
                    await Click("inspect2");
                    await Scroll("treeEntries");
                    Check(treeLimit > 150, "Tree did not grow");
                    showTags = true;
                    Invalidate();
                    await Task.Delay(180);
                    await Scroll("refTree");
                    Check(tagLimit > 60, "Tag list did not grow");
                    return;
                }
                await Capture("start");
                Tap("localBranch", 2, PointerButtons.Right);
                await Capture("menu");
                Check(menuBranch == "feat/search" && selected == 0 && dialog == null, "Right click changed selection or failed to open");
                Tap("cmd-compare");
                await Idle();
                Check(dialog != null && menuBranch == null, "Compare did not open");
                Dismiss();
                await Task.Delay(150);
                Tap("localBranch", 0, PointerButtons.Right);
                await Capture("current");
                Check(
                    menuBranch == "main" && !Walk(Root!.RootElement).Any(e => e.Classes.Contains("cmd-delete") || e.Classes.Contains("cmd-switch")),
                    "Unsafe current branch menu"
                );
                Tap("listHead");
                await Idle();
                Check(menuBranch == null, "Outside click did not dismiss");
                Tap("localBranch", 1);
                await Idle();
                Check(data.Branch == "main" && locatedBranch == "develop" && selected >= 0 && historyOffset > 0, "Single click did not locate branch");
                await Click("inspect1");
                await Capture("located");
                var id = data.History[selected].Id;
                var file = detailPath;
                var offset = historyOffset;
                historyScroll.JumpTo(0, 20);
                await Idle();
                await Capture("newer");
                Check(
                    historyOffset < offset
                        && data.History[selected].Id == id
                        && detailTab == 1
                        && file == detailPath
                        && Math.Abs(historyScroll.OffsetY - 20 - (offset - historyOffset) * RowHeight) < 2,
                    "Prepend lost scroll anchor or selection"
                );
                var length = data.History.Length;
                historyScroll.JumpTo(0, historyScroll.MaxOffset.Y);
                await Idle();
                await Capture("older");
                Check(data.History.Length > length && data.History[selected].Id == id && detailPath == file, "Append lost selection");
                for (var n = 0; n < 6 && hasOlder; n++)
                {
                    historyScroll.JumpTo(0, historyScroll.MaxOffset.Y);
                    await Idle();
                }
                Check(!hasOlder && data.History.DistinctBy(x => x.Id).Count() == data.History.Length, "History end or duplicates");
                Tap("localBranch", 1, twice: true);
                await Idle();
                await Capture("switched");
                Check(data.Branch == "develop" && data.Head == id && selected >= 0 && data.History[selected].Id == id && dialog == null, "Double-click checkout failed");
                Tap("localBranch", 1, twice: true);
                await Idle();
                Check(data.Branch == "develop" && dialog == null, "Current branch double-click opened a dialog");
                return;
            }
            if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_INPUTS") == "1" && !Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Preferences.DataPath))
            {
                var accent = Color.Parse(palette.Accent);
                async Task FocusInput(string cls, string name, int index = 0, FocusOrigin origin = FocusOrigin.Pointer)
                {
                    var control = Walk(Root!.RootElement).Where(e => e.HasClass(cls)).ElementAt(index);
                    var input = Walk(control).First(e => e.Tag is "input" or "textarea");
                    var field = control == input || control.HasClass("editorScroll") ? control : input.Parent!;
                    var size = field.BoundingRect.Size;
                    input.Focus(new FocusOptions { Origin = origin });
                    await Capture(name);
                    var style = input.ComputedStyle!;
                    var border = field.ComputedStyle!;
                    var colors = new[] { border.BorderTopColor, border.BorderRightColor, border.BorderBottomColor, border.BorderLeftColor };
                    var widths = new[] { border.BorderTopWidth, border.BorderRightWidth, border.BorderBottomWidth, border.BorderLeftWidth };
                    if (
                        !input.IsFocused
                        || !field.BoundingRect.Size.Equals(size)
                        || style.OutlineStyle != AwAUI.Css.Values.CssLineStyle.None
                        || !style.BoxShadow.IsNone
                        || !border.BoxShadow.IsNone
                        || widths.Any(w => w != 1)
                        || colors.Any(c => !c.Value.Equals(accent))
                        || field != input && style.BorderTopWidth != 0
                    )
                        throw new Exception($"Expected a single theme border without resizing for {name}");
                }
                if (repo != null)
                {
                    if (data!.Changes.FirstOrDefault(c => c.Conflict) is { } conflict)
                    {
                        merge = await MergeSession.Open(repo, conflict);
                        Invalidate();
                        await Task.Delay(200);
                        await FocusInput("result", "conflict");
                        merge = null;
                    }
                    RepoEditor(repo.Root, true);
                    await Task.Delay(200);
                    await FocusInput("edit", "alias");
                    if (data.History.FirstOrDefault() is { } revision)
                    {
                        NewAt(new HistoryTarget(revision, data.Branch, data.Head), true);
                        await Task.Delay(200);
                        await Click("annotate");
                        await FocusInput("edit", "tag");
                        await FocusInput("multi", "annotation");
                    }
                }
                PreferencesPage(2);
                await Task.Delay(200);
                await FocusInput("edit", "service");
                if (prefs.Provider == 0)
                    await FocusInput("edit", "key", 1, FocusOrigin.Keyboard);
                await FocusInput("modelPicker", "model");
                PreferencesPage(3);
                await Task.Delay(200);
                await FocusInput("promptEditor", "template", origin: FocusOrigin.Keyboard);
                Home();
                await Task.Delay(200);
                await FocusInput("find", "search");
                if (!prefs.HideProjects)
                    await FocusInput("find", "rail", 1, FocusOrigin.Keyboard);
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_TEMPLATES") == "1"
                && repo != null
                && !Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Preferences.DataPath)
            )
            {
                Settings();
                await Capture("appearance");
                await Click("prefsTab2");
                await Capture("templates");
                await CheckTemplatePicker(output, Walk, Capture);
                await Click("promptPreview");
                await Capture("preview");
                await Click("promptPreview");
                await Click("newTemplate");
                await Click("removeTemplate");
                await Click("copyTemplate");
                await Click("variable", 1);
                await Click("defaultCheck");
                await Click("savePrefs");
                var saved = Preferences.Load(SettingsPath);
                if (saved.Template != 3 || saved.Templates.Count != 4 || saved.Templates[3].Prompt == saved.Templates[0].DisplayPrompt)
                    throw new Exception("Template creation, variable insertion or save failed");
                PreferencesPage(3);
                HostWindow!.Resize(new Size(1080, 660));
                await Capture("compact");
                await CheckTemplatePicker(output, Walk, Capture, true);
                return;
            }
            if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_CHANGES") == "1" && repo != null && !Projects.Paths.Equals(Path.GetFullPath(SettingsPath), Preferences.DataPath))
            {
                await Click("nav", 1);
                if (picked == null || mainDiff.Patch == null || mainDiff.Patch.Added == 0)
                    throw new Exception("No diff loaded");
                await Capture("inline");
                await Click("parallelMode");
                await Capture("side");
                await Click("zoomDiff");
                await Capture("zoom");
                await Click("zoomDiff");
                await Click("changeToggle");
                await Capture("collapsed");
                await Click("changeToggle");
                await Click("changeItem", 4);
                await Capture("staged");
                await Click("changeItem", 0);
                HostWindow!.Resize(new Size(1080, 660));
                await Capture("compact");
                await Click("amendBox");
                if (!amend || commit.Length == 0)
                    throw new Exception("Previous message not loaded");
                await Click("amendBox");
                if (amend || commit.Length > 0)
                    throw new Exception("Amend was not reset");
                await Click("amendBox");
                const string draft = "feat: 保存草稿\n\n第一行\n\n第三行";
                commit = draft;
                await Click("amendBox");
                if (amend || commit != draft)
                    throw new Exception("Cancelling amend discarded edits");
                await Click("localBranch", 1);
                await Capture("from-work");
                if (selected < 0 || data!.History[selected].Id == data.Head || dialog != null)
                    throw new Exception("Navigation failed");
                await Click("nav", 1);
                if (commit != draft || picked == null)
                    throw new Exception("Workspace state lost during navigation");
                return;
            }
            if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_BRANCH") == "1" && repo != null)
            {
                await Capture("compact-graph");
                var head = data!.Head;
                var status = await repo.StagedPatch();
                historyFilter = "filter-with-no-hits";
                Invalidate();
                await Task.Delay(150);
                await Click("localBranch", 1);
                await Capture("located");
                if (
                    dialog != null
                    || historyFilter != ""
                    || selected < 0
                    || !data.History[selected].Refs.Contains("develop")
                    || historyOffset == 0
                    || historyScroll.OffsetY <= 0
                    || Math.Abs(historyScroll.OffsetY + historyScroll.ViewportSize.Height / 2 - (selected + .5) * RowHeight) > 6
                )
                    throw new Exception(
                        $"Branch not centered, selected {selected}, offset {historyOffset}, scroll {historyScroll.OffsetY} view {historyScroll.ViewportSize.Height}"
                    );
                await Click("localBranch", 0);
                await Capture("returned");
                if (data.History[selected].Id != head || dialog != null || historyScroll.OffsetY != 0 || (await repo.Load()).Head != head || await repo.StagedPatch() != status)
                    throw new Exception("Returning to current branch failed");
                await Click("branchBtn");
                await Capture("head-location");
                if (dialog != null || selected < 0 || data.History[selected].Id != head)
                    throw new Exception("Current branch must locate HEAD");
                return;
            }
            if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_HISTORY") == "1" && repo != null)
            {
                if (error != null || details == null)
                    throw new Exception(error ?? "No commit detail");
                await Capture("history");
                showTags = true;
                await Capture("tags");
                if (!Walk(Root!.RootElement).Any(e => e.Classes.Contains("tagRow")))
                    throw new Exception("No tags");
                showTags = false;
                await Click("inspect1");
                await Capture("changes");
                await Click("inspect2");
                await Capture("tree");
                await Click("treeEntry");
                if (treeDir.Length > 0)
                    await Click("treeEntry");
                await Capture("blob");
                await Click("inspect0");
                await Click("rev", 2);
                if (selected != 1 || details?.Files.Length < 10)
                    throw new Exception("Long message fixture not selected");
                await Capture("long");
                HostWindow!.Resize(new Size(1080, 660));
                await Capture("narrow");
                return;
            }
            if (
                Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_FOLDER") is { Length: > 0 } folder
                && Environment.GetEnvironmentVariable("BEAUTYGIT_SETTINGS") is { Length: > 0 } profile
                && !Projects.Paths.Equals(Path.GetFullPath(profile), Preferences.DataPath)
            )
            {
                if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_DROP") == "1")
                {
                    var host = (IWindowDragDropEvents)HostWindow!.Host!;
                    RawDragEvent Drag(params string[] paths) =>
                        new(
                            new DataTransfer { Files = paths.Select(p => new TestDropFile(p)).ToArray() },
                            new Point(490, 315),
                            DragDropEffects.Copy | DragDropEffects.Move,
                            KeyModifiers.None
                        );
                    async Task Drop(RawDragEvent input)
                    {
                        if (host.OnDragEnter(input) != DragDropEffects.Copy || host.OnDragOver(input) != DragDropEffects.Copy)
                            throw new Exception("Folder drag not accepted");
                        await Task.Delay(150);
                        if (host.OnDrop(input) != DragDropEffects.Copy || draggingFolders)
                            throw new Exception("Drop not accepted");
                        while (busy != "" || tabRead != null)
                            await Task.Delay(50);
                        if (error != null)
                            throw new Exception(error);
                    }
                    await Capture("empty");
                    if (Walk(Root!.RootElement).Any(x => x.Classes.Contains("groupHead")))
                        throw new Exception("Empty rail has a placeholder group");
                    var drag = Drag(folder);
                    var moveOnly = new RawDragEvent(drag.Data, drag.Position, DragDropEffects.Move, KeyModifiers.None);
                    if (host.OnDragEnter(moveOnly) != DragDropEffects.None || draggingFolders)
                        throw new Exception("Move must never be accepted");
                    host.OnDragLeave();
                    var web = new RawDragEvent(new DataTransfer { Uris = [new Uri("https://example.invalid")] }, drag.Position, DragDropEffects.Copy, KeyModifiers.None);
                    if (host.OnDragEnter(web) != DragDropEffects.None || draggingFolders)
                        throw new Exception("Non-file URL accepted");
                    host.OnDragLeave();
                    host.OnDragEnter(drag);
                    host.OnDragOver(drag);
                    await Capture("dragging");
                    if (!draggingFolders)
                        throw new Exception("Missing drop indicator");
                    host.OnDragLeave();
                    await Task.Delay(150);
                    if (draggingFolders || prefs.Projects.Count != 0)
                        throw new Exception("Drag leave did not cancel");
                    await Drop(drag);
                    if (selectedGroup?.Members.Count < 2 || selectedGroup == null)
                        throw new Exception("Project drop failed");
                    var group = selectedGroup;
                    for (var i = 0; i < 120 && summaries.Count < group.Members.Count; i++)
                        await Task.Delay(75);
                    await Capture("dropped");
                    await Drop(drag);
                    if (prefs.Projects.Count != 1 || selectedGroup != group)
                        throw new Exception("Duplicate group");
                    await Drop(Drag(group.Members[0]));
                    if (home || tabs.Count != 1 || repo!.Root != group.Members[0])
                        throw new Exception("Single repository drop failed");
                    await Drop(Drag(group.Members[0], group.Members[1], group.Members[1]));
                    if (home || tabs.Count != 2 || prefs.Projects.Count != 1)
                        throw new Exception("Multiple repository drop failed");
                    async Task VerifyPreload()
                    {
                        for (var i = 0; i < 300 && snapshots.Count != tabs.Count; i++)
                            await Task.Delay(40);
                        if (tabs.Count < 2 || tabs.Any(path => !snapshots.Any(t => Projects.Paths.Equals(t.Source.Root, path))))
                            throw new Exception("Not all opened tabs preloaded");
                    }
                    await VerifyPreload();
                    await Capture("tabs");
                    await Drop(Drag(folder, group.Members[1]));
                    if (!home || selectedGroup != group || tabs.Count != 2)
                        throw new Exception("Mixed folder and repository drop failed");
                    await Drop(Drag(folder, Path.Combine(group.Members[0], ".git")));
                    if (toast?.Kind != ToastKind.Warning || !toast.Message.Contains("已跳过 1 项") || notice != "")
                        throw new Exception("Partial import should warn at the top only");
                    GroupEditor(group);
                    await Task.Delay(120);
                    if (host.OnDragEnter(drag) != DragDropEffects.None || draggingFolders)
                        throw new Exception("Drop during modal");
                    host.OnDragLeave();
                    Dismiss();
                    CloseTab(group.Members[1]);
                    Home(group);
                    await Task.Delay(220);
                    await Click("primary");
                    await VerifyPreload();
                    projects.Move(group.Members[0], null);
                    Home();
                    await Capture("recent");
                    if (Walk(Root!.RootElement).Count(x => x.Classes.Contains("groupHead")) != 1 || Walk(Root.RootElement).Count(x => x.Classes.Contains("repoLine")) != 2)
                        throw new Exception("Ungrouped repositories should remain in recent history only");
                    return;
                }
                Home(null, true);
                await Capture("ungrouped");
                foreach (var scale in new[] { 1f, 1.25f, 1.5f, 3f })
                {
                    foreach (var cls in new[] { "title", "headline" })
                    {
                        var el = Walk(Root!.RootElement).Last(e => e.Classes.Contains(cls));
                        using var image = Root!.CaptureElementSnapshot(el, scale)!;
                        AwAUI.Imaging.PngCodec.Save(image, Path.Combine(output, $"{cls}-{scale:0.##}.png"));
                    }
                }
                Run("选择项目文件夹", () => ImportFolder(folder));
                while (busy != "")
                    await Task.Delay(50);
                if (error != null || selectedGroup?.Folder == null || !selectedGroup.Members.Any())
                    throw new Exception(error ?? "Folder import failed");
                var imported = selectedGroup;
                for (var i = 0; i < 120 && imported.Members.Any(p => !summaries.ContainsKey(p)); i++)
                    await Task.Delay(75);
                if (imported.Members.Any(p => !summaries.TryGetValue(p, out var s) || s.Error != null))
                    throw new Exception("Could not analyze imported repositories");
                await Capture("folder-project");
                var count = imported.Members.Count;
                await Click("rescan");
                if (selectedGroup != imported || count != imported.Members.Count)
                    throw new Exception("Duplicate import");
                GroupEditor(imported);
                await Capture("folder-settings");
                HostWindow!.Resize(new Size(1080, 660));
                await Capture("folder-settings-narrow");
                var editor = Walk(Root!.RootElement).Single(e => e.HasClass("projectDialog"));
                Element InEditor(string cls) => Walk(editor).Single(e => e.HasClass(cls));
                var body = InEditor("modalBody");
                var list = InEditor("projectRepos");
                var scroll = list.ScrollController ?? list.GetScrollContainer();
                if ((body.ScrollController ?? body.GetScrollContainer())?.MaxOffset.Y > 0.5 || list.BoundingRect.Bottom > InEditor("applyDialog").BoundingRect.Top)
                    throw new Exception("Project editor must scroll only the repository list");
                scroll?.JumpTo(0, scroll.MaxOffset.Y);
                await Task.Delay(150);
                var last = Walk(list).Last(e => e.HasClass("choice"));
                if (last.BoundingRect.Bottom > list.BoundingRect.Bottom + 1)
                    throw new Exception("Last repository is clipped");
                Root.Input.DispatchClick(last);
                await Task.Delay(120);
                var selectedCount = Walk(editor).Count(e => e.HasClass("choice") && e.HasClass("chosen"));
                InEditor("searchInput").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
                Root.Input.DispatchTextInput(Guid.NewGuid().ToString("N"));
                await Task.Delay(120);
                if (Walk(editor).Any(e => e.HasClass("choice")))
                    throw new Exception("Project repository search");
                Root.Input.DispatchClick(InEditor("clear"));
                await Task.Delay(120);
                if (Walk(editor).Count(e => e.HasClass("choice") && e.HasClass("chosen")) != selectedCount)
                    throw new Exception("Project selection lost while filtering");
                Dismiss();
                var original = imported.Name;
                imported.Name = "测试较长的中文项目名称和 English Project 组合显示";
                await Capture("folder-narrow");
                imported.Name = original;
                await Task.Delay(150);
                await Click("repoRow");
                if (home || projects.For(repo!.Root) != imported)
                    throw new Exception("Could not open imported repository");
                return;
            }
            await Capture("home");
            if (prefs.Recent.Count > 0)
            {
                RepoEditor(prefs.Recent[0]);
                await Capture("analysis");
                Dismiss();
                await Task.Delay(150);
                await Click("repoRow");
                if (home)
                    throw new Exception("Project tree navigation failed");
                await Capture("history");
                await Click("nav", 1);
                if (page != "work")
                    throw new Exception("Workspace navigation failed");
                await Capture("work");
                if (data!.Changes.FirstOrDefault(c => c.Conflict) is { } file)
                {
                    merge = await MergeSession.Open(repo!, file);
                    await Capture("merge");
                    merge = null;
                }
                await Click("word");
                if (!home)
                    throw new Exception("Return to home failed");
                GroupEditor(prefs.Projects.FirstOrDefault());
                await Capture("project");
                PreferencesPage(3);
                await Capture("settings");
            }
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(output, "capture-error.txt"), e.ToString());
        }
        finally
        {
            // Unattended capture teardown must also work after an assertion with a dirty form.
            editor?.Close();
            editor = null;
            preferencesGuard = null;
            preferencesPrompt = null;
            HostWindow!.Close();
        }
    }
}
#endif
