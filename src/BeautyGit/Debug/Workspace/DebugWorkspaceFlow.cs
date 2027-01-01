#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    Action<string>? testClipboard;

    async Task CheckWorkspaceFlow(string output, Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        var log = Path.Combine(output, "next.log");
        void Check(bool ok, string name)
        {
            if (!ok)
                throw new Exception($"{name} / {page} / {title} / {error} / {toast?.Message}");
            File.AppendAllText(log, name + "\n");
        }
        Element[] All(string cls) => walk(Root!.RootElement).Where(x => x.HasClass(cls)).ToArray();
        Element Find(string cls, int n = 0) => All(cls).ElementAtOrDefault(n) ?? throw new Exception($"Missing {cls}[{n}] / {title} / {page}");
        async Task Wait(Func<bool> ready)
        {
            for (var i = 0; i < 240 && !ready(); i++)
                await Task.Delay(40);
            if (!ready())
                throw new Exception($"Timeout {page} / {title} / {busy} / {error} / {toast?.Message}");
            await Task.Delay(140);
        }
        Task Idle() =>
            Wait(() =>
                tabRead == null
                && busy == ""
                && (repo == null || RunningTransfer(repo.Root) is not { Cancellable: false })
                && previewRead == null
                && historySearch == null
                && branchLookup == null
                && singleRequest == null
            );
        async Task Key(PhysicalKey key, KeyModifiers mods = KeyModifiers.None)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, mods, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), key.ToString().Replace("Key", ""));
            await Idle();
        }
        var clock = Environment.TickCount64;
        async Task Mouse(Element target, PointerButtons button = PointerButtons.Left, KeyModifiers mods = KeyModifiers.None, bool twice = false)
        {
            var bounds = target.BoundingRect;
            var point = twice ? new Point(bounds.Left + Math.Min(8, bounds.Width / 2), bounds.Center.Y) : bounds.Center;
            clock += 650;
            RawPointerEventType[] events = twice
                ? [RawPointerEventType.Move, RawPointerEventType.Down, RawPointerEventType.Up, RawPointerEventType.Down, RawPointerEventType.Up]
                : [RawPointerEventType.Move, RawPointerEventType.Down, RawPointerEventType.Up];
            foreach (var type in events)
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        type,
                        PointerType.Mouse,
                        1,
                        point,
                        type == RawPointerEventType.Move ? PointerButtons.None : button,
                        type == RawPointerEventType.Down ? button : PointerButtons.None,
                        mods,
                        TimeSpan.FromMilliseconds(clock += 24),
                        0,
                        0,
                        0,
                        false
                    )
                );
            await Idle();
        }
        async Task<Repository> NewRepo(string name)
        {
            var path = Path.Combine(output, name);
            if (Directory.Exists(path))
                throw new Exception("Use a fresh isolated test directory");
            var source = await Repository.Init(path);
            await source.SetIdentity("BeautyGit Tests", "workspace@example.invalid");
            File.WriteAllText(source.WorkPath("Example.cs"), "// before\nclass A {}\n");
            await source.Stage(null);
            await source.Commit("first marker");
            return source;
        }
        prefs.Avatars = prefs.DetailAvatars = false;
        prefs.HideProjects = true;
        var first = await NewRepo("Library");
        var source = await NewRepo("App");
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_PREVIEW_LINE") == "1")
        {
            var path = source.WorkPath("Example.cs");
            var baseLines = Enumerable.Range(1, 1000).Select(i => $"// line {i}").ToArray();
            File.WriteAllLines(path, baseLines);
            await source.Stage(null);
            await source.Commit("base");
            File.WriteAllLines(path, baseLines.Take(4).Concat(Enumerable.Repeat("// inserted", 150)).Concat(baseLines.Skip(4)));
            await source.Stage(null);
            await source.Commit("insert");
            await Open(source.Root);
            await Idle();
            async Task EnterLine(int number)
            {
                await Key(PhysicalKey.KeyG, KeyModifiers.Control);
                Check(Find("codeFindInput").IsFocused, "Ctrl+G focuses the line field");
                Root!.Input.DispatchTextInput(number.ToString());
                await Idle();
            }
            void CheckLine(int line)
            {
                var layout = visibleDiff!.Layout!;
                var row = layout.Rows[layout.TargetRow];
                var rect = Find("lineTarget").BoundingRect;
                var pane = Find("codeScroll").BoundingRect;
                Check(
                    (row.File == null ? (row.Right ?? row.Left)?.After : layout.TargetRow + 1) == line
                        && rect.Top >= pane.Top - 1
                        && rect.Top < pane.Bottom
                        && !visibleDiff.FindOpen,
                    $"Visible source line {line}"
                );
            }
            foreach (var compact in new[] { false, true })
            {
                HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                await Idle();
                await Mouse(Find("inspect1"));
                await Wait(() => All("codeClip").Length > 0);
                await Mouse(Find("parallelMode"));
                mainDiff.Scroll.JumpTo(0, 0);
                await Idle();
                await click("foldChunk", 0);
                Check(mainDiff.Collapsed.Count == 1, "Fold before opening Ctrl+G");
                await EnterLine(145);
                await Key(PhysicalKey.Escape);
                Check(mainDiff.Collapsed.Count == 1 && !mainDiff.FindOpen, "Escape preserves the folded patch");
                await Key(PhysicalKey.KeyF, KeyModifiers.Control);
                Root!.Input.DispatchTextInput("inserted");
                await Idle();
                await EnterLine(145);
                await Key(PhysicalKey.Enter);
                CheckLine(145);
                Check(mainDiff.Layout!.Split, "Keep parallel layout");
                await Mouse(Find("inlineMode"));
                mainDiff.Scroll.JumpTo(0, 0);
                await Idle();
                await click("foldChunk", 0);
                await EnterLine(154);
                await Mouse(Find("goToLine"));
                CheckLine(154);
                await EnterLine(1151);
                await Key(PhysicalKey.Enter);
                Check(mainDiff.Full == null && mainDiff.GoTo?.Count == 1150, "Invalid line preserves the diff");
                await EnterLine(920);
                await Key(PhysicalKey.Enter);
                CheckLine(920);
                Check(mainDiff.Full!.Lines[919] == "// line 770", "Outside the patch opens the committed snapshot");
                await Mouse(Find("inspect2"));
                await EnterLine(1100);
                await capture(compact ? "compact-line" : "line");
                await Mouse(Find("goToLine"));
                CheckLine(1100);
                await EnterLine(0);
                await Key(PhysicalKey.Enter);
                Check(treeDiff!.FindOpen && All("goToLine").Length == 0, "Reject zero");
                await Mouse(Find("closeLine"));
                CheckLine(1100);
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_CODE_SELECTION") == "1")
        {
            const string name = "20261229_RecruitLegacyDropTables_with_a_long_name.sql";
            var path = source.WorkPath("sql/" + name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string Code(string side) => string.Join(Environment.NewLine, Enumerable.Range(1, 160).Select(i => $"\tSELECT '{side}', {i};"));
            foreach (var side in new[] { "before", "after" })
            {
                File.WriteAllText(path, Code(side) + Environment.NewLine);
                await source.Stage(null);
                await source.Commit(side);
            }
            await Open(source.Root);
            await Idle();
            await Mouse(Find("inspect1"));
            await Wait(() => All("codeClip").Length > 0);
            string? clipboard = null;
            testClipboard = value => clipboard = value;
            try
            {
                foreach (var compact in new[] { false, true })
                {
                    HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                    await Idle();
                    await Mouse(Find("diffName"));
                    Check(clipboard == name, "title copies the full filename without the directory");
                    clipboard = null;
                    Find("diffName").Focus();
                    await Key(PhysicalKey.KeyC, KeyModifiers.Control);
                    Check(clipboard == name, "Ctrl+C on the filename copies its full name");
                    async Task SelectCode(string mode, string expected, string? side = null)
                    {
                        await Mouse(Find(mode));
                        await Wait(() => All("codeClip").Length > 0);
                        var pane = Find("codeScroll");
                        var cell = side == null ? Find("codeClip") : walk(Find(side)).First(el => el.HasClass("codeClip"));
                        await Mouse(cell, twice: mode == "inlineMode");
                        await Key(PhysicalKey.KeyA, KeyModifiers.Control);
                        Check(All("hash").Length > 0 && !Root!.Selection.HasSelection && mainDiff.Layout!.AllSelected, mode + " excludes history hashes");
                        clipboard = null;
                        await Key(PhysicalKey.KeyC, KeyModifiers.Control);
                        Check(clipboard == expected && All("codeClip").Length < 160, mode + " copies offscreen code with original tabs");
                        if (side == "rightCell" || mode == "inlineMode")
                            await capture((compact ? "compact-" : "normal-") + mode);
                        await Key(PhysicalKey.Escape);
                        Check(!mainDiff.Layout!.AllSelected && pane.IsFocused, "Escape cancels code selection");
                    }
                    await SelectCode("inlineMode", Code("before") + Environment.NewLine + Code("after"));
                    await SelectCode("parallelMode", Code("before"), "leftCell");
                    await SelectCode("parallelMode", Code("after"), "rightCell");
                    await SelectCode("fullMode", Code("after"));
                    await Key(PhysicalKey.KeyF, KeyModifiers.Control);
                    Root!.Input.DispatchTextInput("SELECT");
                    await Key(PhysicalKey.KeyA, KeyModifiers.Control);
                    Root.Input.DispatchTextInput("after");
                    await Idle();
                    Check(mainDiff.Query == "after" && !mainDiff.Layout!.AllSelected, "Ctrl+A in search stays in the input");
                    await Key(PhysicalKey.Escape);
                }
            }
            finally
            {
                testClipboard = null;
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_MODULES") == "1")
        {
            await Open(source.Root);
            await Idle();
            async Task ScrollDown()
            {
                var scroll = panelScrolls["refs"].Scroll;
                scroll.JumpTo(0, scroll.MaxOffset.Y);
                await Idle();
            }
            await ScrollDown();
            await Mouse(Find("toggleModules"));
            Check(dialog == null && showModules && All("emptyModules").Length == 1, "empty submodule group expands inline");
            await Mouse(Find("addModule"));
            var input = walk(Find("modalBody")).OfType<InputElement>().First();
            input.Focus();
            Root!.Input.DispatchTextInput(first.Root);
            await Idle();
            await capture("add");
            await Mouse(Find("applyDialog"));
            Check(dialog == null && data!.Submodules?.Single().Path == "Library", "add suggests path and refreshes sidebar");
            await source.AddSubmodule(first.Root, "libs/共享组件");
            await source.Commit("two modules");
            var nested = (await source.Submodules()).Single(m => m.Path.Contains('/'));
            await source.ManageSubmodule(nested, ModuleAction.Deinit);
            await Refresh();
            Invalidate();
            await Idle();
            Element Row(string name) => All("moduleRow").Single(r => r.AriaLabel!.StartsWith(name + "\n", StringComparison.Ordinal));
            foreach (var compact in new[] { false, true })
            {
                HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                await Task.Delay(300);
                await ScrollDown();
                await capture(compact ? "compact-list" : "normal-list");
                Check(Find("addModule").BoundingRect.Right <= Find("refTree").BoundingRect.Right + 1, "module tools fit");
                await Mouse(Find("toggleModules"));
                Check(!showModules && All("moduleRow").Length == 0, "mouse collapses inline");
                Find("toggleModules").Focus();
                await Key(PhysicalKey.Enter);
                Check(showModules && All("moduleRow").Length == 2, "Enter expands without a dialog");
                await Mouse(Find("addModule"));
                await Key(PhysicalKey.Escape);
                Check(dialog == null && showModules, "cancel keeps modules expanded");
                await Mouse(Find("moduleLayout"));
                await ScrollDown();
                Check(moduleTree && All("moduleFolder").Length == 1, "directory mode");
                await capture(compact ? "compact-tree" : "normal-tree");
                await Mouse(Find("moduleFolder"));
                Check(All("moduleRow").Length == 1, "collapse directory");
                Find("moduleFolder").Focus();
                await Key(PhysicalKey.Enter);
                await ScrollDown();
                Find("moduleFolder").Focus();
                await Key(PhysicalKey.ArrowDown);
                await Key(PhysicalKey.Enter);
                Check(dialog != null && title == "初始化子模块", "keyboard navigation from a directory to its first child");
                await Key(PhysicalKey.Escape);
                await Mouse(Row(nested.Path), twice: true);
                Check(title == "初始化子模块" && dialog != null, "double click uninitialized module asks first");
                await Key(PhysicalKey.Escape);
                await Mouse(Find("updateModules"));
                await capture(compact ? "compact-batch" : "normal-batch");
                Check(All("moduleChoice").Length == 2, "choose batch targets");
                await Mouse(Find("moduleChoice"));
                await Mouse(Find("moduleChoice", 1));
                Check(All("applyDialog").Length == 0, "empty selection disables update");
                await Key(PhysicalKey.Escape);
                await Mouse(Row("Library"), PointerButtons.Right);
                await capture(compact ? "compact-menu" : "normal-menu");
                await Mouse(Find("cmd-deinitModule"));
                Check(title == "取消初始化", "context action uses explicit confirmation");
                await Key(PhysicalKey.Escape);
                await Mouse(Find("moduleLayout"));
                Check(!moduleTree && data!.Submodules!.Count(m => m.Head != null) == 1, "cancel preserves checkout");
                await Mouse(Find("toggleModules"), PointerButtons.Right);
                await Mouse(Find("cmd-syncModules"));
                Check(title == "同步仓库地址" && All("remoteModules").Length == 0, "group menu syncs only initialized modules");
                await Key(PhysicalKey.Escape);
                await Mouse(Find("moduleLayout"));
                var originalPanel = prefs.SidebarWidth;
                prefs.SidebarWidth = MinSidebar;
                Invalidate();
                await Idle();
                await ScrollDown();
                await Mouse(Find("moduleMore"));
                Check(All("cmd-updateModules").Length == 1, "compact header keeps actions accessible");
                await Mouse(Find("cmd-moduleLayout"));
                prefs.SidebarWidth = originalPanel;
                Invalidate();
                await Idle();
            }
            FilterRefs("共享");
            Invalidate();
            await Idle();
            Check(All("moduleRow").Length == 1 && All("toggleTrees").Length == 0, "filter by module path");
            FilterRefs("");
            Invalidate();
            await Idle();
            await ScrollDown();
            Row("Library").Focus();
            await Key(PhysicalKey.ArrowDown);
            await Key(PhysicalKey.Enter);
            Check(title == "初始化子模块", "arrow navigation and enter");
            await Mouse(Find("applyDialog"));
            Check(dialog == null && data!.Submodules!.All(m => m.Head == m.Target), "initialize from the sidebar");
            var localFile = source.WorkPath("Library/new.txt");
            File.WriteAllText(localFile, "local change");
            checkWorkspace = true;
            await Wait(() => data!.Submodules!.Any(m => m.Dirty));
            Check(Row("Library").AriaLabel!.Contains("有本地修改"), "external change refreshes module status");
            File.Delete(localFile);
            checkWorkspace = true;
            await Wait(() => !data!.Submodules!.Any(m => m.Dirty));
            await ScrollDown();
            await Mouse(Row("Library"), twice: true);
            Check(IsActiveTab(source.WorkPath("Library")), "double click opens child");
            SelectTab(source.Root);
            await Idle();
            Check(showModules && All("moduleRow").Length == 2, "return to parent restores expanded group");
            await ScrollDown();
            await Mouse(Row("Library"), PointerButtons.Right);
            await Mouse(Find("cmd-delete"));
            Check(dialog == null && Directory.Exists(source.WorkPath("Library")), "open tab protected");
            return;
        }
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_WORKTREES") == "1")
        {
            async Task Git(params string[] args) => (await Runner.Run(source.Root, "git", args)).Require();
            await Git("branch", "feature/existing");
            await Git("remote", "add", "origin", first.Root);
            await Git("update-ref", "refs/remotes/origin/team", "HEAD");
            await Open(source.Root);
            await Idle();
            var defaults = Path.Combine(source.Root, ".worktrees");
            var custom = Path.Combine(output, "custom checkout");
            InputElement FolderInput() => walk(Find("modalBody")).OfType<InputElement>().Last();
            async Task ScrollDown()
            {
                var scroll = panelScrolls["refs"].Scroll;
                scroll.JumpTo(0, scroll.MaxOffset.Y);
                await Idle();
            }
            foreach (var compact in new[] { false, true })
            {
                HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                await Task.Delay(300);
                PreferencesPage(1);
                await Idle();
                InputElement Location() => walk(Find("worktreeConfig")).OfType<InputElement>().Single();
                Check(
                    Location().Value == ".worktrees" && Find("resetWorktrees").BoundingRect.Right <= Find("gitSettings").BoundingRect.Right,
                    "worktree directory and controls fit Git settings"
                );
                await capture(compact ? "compact-worktree-settings" : "normal-worktree-settings");
                async Task EditLocation(string value)
                {
                    await Mouse(Location());
                    Location().SelectAll();
                    Root!.Input.DispatchTextInput(value);
                    await Idle();
                }
                await EditLocation(".git/worktrees");
                await Mouse(Find("savePrefs"));
                Check(error?.Contains(".git") == true && prefs.WorktreeDirectory == ".worktrees", "reject Git metadata paths without saving");
                await Mouse(Find("resetWorktrees"));
                Check(Location().Value == ".worktrees", "restore the default directory");
                await EditLocation("local trees");
                if (compact)
                {
                    await Key(PhysicalKey.KeyS, KeyModifiers.Control);
                    Check(Preferences.Load(SettingsPath).WorktreeDirectory == "local trees", "save worktree location with Ctrl+S");
                    defaults = Path.Combine(source.Root, "local trees");
                }
                await Mouse(Find("cancelPrefs"));
                if (!compact)
                    await Mouse(Find("discardPrefs"));
                Check(!InPreferences && Path.Combine(source.Root, prefs.WorktreeDirectory) == defaults, "only a saved worktree directory takes effect");
                await ScrollDown();
                await Mouse(Find("toggleTrees"));
                Check(dialog == null && showWorktrees && All("worktreeRow").Length == 0, "main worktree hidden in inline list");
                Check(Find("emptyTrees").BoundingRect.Bottom <= Find("refTree").BoundingRect.Bottom + 1, "expanded group is visible");
                await Mouse(Find("addTree"));
                Check(title == "新建工作树" && All("applyDialog").Length == 0, "blank form disabled");
                await Mouse(Find("treeLocal"));
                Check(FolderInput().Value == Path.Combine(defaults, "feature-existing"), "local branch uses configured checkout directory");
                await Mouse(Find("treeSource"));
                Check(All("treeSourceOption").Length == 1, "occupied branches excluded");
                await Key(PhysicalKey.Escape);
                Check(dialog != null && dropdown == Dropdown.None, "escape closes only the picker");
                await Mouse(Find("treeRemote"));
                Check(FolderInput().Value == Path.Combine(defaults, "team"), "remote branch uses the local tracking name in configured directory");
                await capture(compact ? "compact-new" : "normal-new");
                FolderInput().Focus();
                FolderInput().SelectAll();
                Root!.Input.DispatchTextInput(custom);
                await Idle();
                await Mouse(Find("treeLocal"));
                Check(FolderInput().Value == custom, "manually entered worktree folder survives branch selection");
                await Key(PhysicalKey.Escape);
                Check(dialog == null && showWorktrees && data!.Worktrees.Length == 1, "cancel preserves expansion");
                Check(!Directory.Exists(defaults) && !Directory.Exists(custom), "cancel creates no worktree directories");
                Find("toggleTrees").Focus();
                await Key(PhysicalKey.Enter);
                Check(!showWorktrees && All("worktreeRow").Length == 0, "keyboard collapse");
            }
            await Mouse(Find("addTree"));
            var input = walk(Find("modalBody")).OfType<InputElement>().First();
            input.Focus();
            Root!.Input.DispatchTextInput("feature/login");
            await Idle();
            await capture("create");
            await Mouse(Find("applyDialog"));
            Check(data!.Worktrees.Length == 2 && showWorktrees && dialog == null && data.Branch == "main", "create expands without switching the original checkout");
            var linked = data.Worktrees.Single(t => !t.Main);
            Check(
                linked.Branch == "feature/login" && linked.Folder == Path.Combine(defaults, "feature-login") && Directory.Exists(linked.Folder),
                "new branch and suggested directory"
            );
            Check(data.Changes.Length == 0, "nested checkout leaves the parent workspace clean");
            Element FeatureGroup() => All("branchFolder").Single(e => e.AriaLabel == "feature");
            void CheckMarker(bool collapsed)
            {
                var target = collapsed ? FeatureGroup() : All("localBranch").Single(e => e.AriaLabel == linked.Branch);
                var marker = All("worktreeMarker").Single();
                Check(target.IsInclusiveAncestorOf(marker) && !target.TextContent.Contains("工作树"), "only the linked branch or its folded folder has an icon without text");
                var name = walk(target).Single(e => e.HasClass("branchName"));
                Check(
                    marker.BoundingRect.Width > 0 && name.BoundingRect.Right <= marker.BoundingRect.Left && marker.BoundingRect.Right <= target.BoundingRect.Right,
                    "worktree icon fits without covering branch name"
                );
            }
            foreach (var compact in new[] { false, true })
            {
                HostWindow!.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                await Task.Delay(300);
                panelScrolls["refs"].Scroll.JumpTo(0, 0);
                await Idle();
                CheckMarker(false);
                await Mouse(All("localBranch").Single(e => e.AriaLabel == linked.Branch));
                Check(locatedBranch == linked.Branch && data.Branch == "main", "locating a worktree branch keeps the current checkout");
                var badges = walk(Find("activeRev")).Where(e => e.HasClass("refPill")).ToArray();
                Check(badges.Length >= 2 && badges[0].HasClass("headBadge") && badges[0].AriaLabel == data.Branch, "current branch stays first when another branch points to HEAD");
                Check(badges[1].AriaLabel == linked.Branch, "located branch follows the current branch");
                await capture(compact ? "compact-expanded" : "normal-expanded");
                await Mouse(FeatureGroup());
                CheckMarker(true);
                await capture(compact ? "compact-folded" : "normal-folded");
                FeatureGroup().Focus();
                await Key(PhysicalKey.Enter);
                CheckMarker(false);
            }
            Update(() => FilterRefs("existing"));
            await Idle();
            await Mouse(FeatureGroup());
            Check(All("worktreeMarker").Length == 0, "filtered folders do not inherit icons from hidden branches");
            Update(() => FilterRefs(""));
            await Idle();
            await ScrollDown();
            await Mouse(Find("worktreeRow"));
            Check(IsActiveTab(source.Root) && dialog == null, "single click does not switch tabs");
            await Mouse(Find("worktreeRow"), PointerButtons.Right);
            await capture("menu");
            await Mouse(Find("cmd-lockTree"));
            await Mouse(Find("applyDialog"));
            Check(data.Worktrees.Single(t => !t.Main).Locked && All("treeLock").Length == 1, "lock refreshes the list");
            await capture("compact-trees");
            Find("worktreeRow").Focus();
            await Key(PhysicalKey.F10, KeyModifiers.Shift);
            Check(Find("cmd-delete").HasClass("unavailable"), "locked row cannot be removed");
            await Mouse(Find("cmd-lockTree"));
            await Mouse(Find("applyDialog"));
            await Mouse(Find("worktreeRow"), PointerButtons.Right);
            await Mouse(Find("cmd-delete"));
            await Key(PhysicalKey.Escape);
            Check(dialog == null && Directory.Exists(linked.Folder), "cancel removal");
            HostWindow!.Resize(new Size(1440, 900));
            await Task.Delay(300);
            await capture("normal-trees");
            File.WriteAllText(source.WorkPath("MainOnly.cs"), "// main");
            await source.Stage(null);
            await source.Commit("main only");
            var linkedExample = Path.Combine(linked.Folder, "Example.cs");
            File.WriteAllText(linkedExample, "// linked\n");
            File.WriteAllText(Path.Combine(linked.Folder, "LinkedOnly.cs"), "// untracked");
            async Task CheckFiles(string root, string own, string other, bool edit = false)
            {
                if (!ExplorerVisible)
                    await Mouse(Find("nav-files"));
                await Wait(() => explorers.GetValueOrDefault(root) is { Loading: null });
                var files = All("explorerFile");
                Check(files.Any(f => f.AriaLabel == own) && !files.Any(f => f.AriaLabel == other), "file tree scoped to " + own);
                await Mouse(files.Single(f => f.AriaLabel == "Example.cs"));
                Check(editor?.Document?.Text == File.ReadAllText(Path.Combine(root, "Example.cs")), "editor scoped to " + root);
                if (edit)
                {
                    var original = File.ReadAllText(source.WorkPath("Example.cs"));
                    editor!.View!.FocusEditor();
                    Root!.Input.DispatchTextInput("// edited");
                    await Key(PhysicalKey.KeyS, KeyModifiers.Control);
                    Check(File.ReadAllText(linkedExample).Contains("// edited") && File.ReadAllText(source.WorkPath("Example.cs")) == original, "save only in linked checkout");
                }
                await Mouse(Find("nav-history"));
            }
            await Mouse(Find("nav-files"));
            await Wait(() => All("explorerFile").Any(f => f.AriaLabel == "MainOnly.cs"));
            await ScrollDown();
            await Mouse(Find("worktreeRow"), twice: true);
            Check(IsActiveTab(linked.Folder) && data.Branch == "feature/login", "double click opens linked checkout");
            Check(ExplorerVisible, "file tree follows the linked checkout");
            CheckMarker(false);
            Element LinkedTab() => All("repoTab").Single(t => t.AriaLabel == linked.Folder);
            void CheckBadge()
            {
                var badge = Find("worktreeBadge");
                var name = walk(LinkedTab()).Single(e => e.HasClass("tabCaption"));
                Check(All("worktreeBadge").Length == 1 && LinkedTab().IsInclusiveAncestorOf(badge), "only the linked tab has a worktree badge");
                Check(badge.BoundingRect.Width > 0 && badge.BoundingRect.Right + 4 <= name.BoundingRect.Left, "badge clears the tab name");
                Check(walk(LinkedTab()).Any(e => e.HasClass("tabDirty")), "worktree and change indicators coexist");
            }
            CheckBadge();
            await capture("worktree-active");
            var initialCommit = ViewedCommit;
            await CheckFiles(linked.Folder, "LinkedOnly.cs", "MainOnly.cs", edit: true);
            Check(initialCommit == data.Head, "linked history tree starts at its own HEAD when main has newer commits");
            CreateWorktreeDialog(local: "feature/existing");
            await Idle();
            Check(FolderInput().Value == Path.Combine(defaults, "feature-existing"), "relative location still uses main root from a linked tab");
            await Key(PhysicalKey.Escape);
            await ScrollDown();
            await Mouse(Find("toggleTrees"));
            Check(Find("worktreeRow").HasClass("currentTree"), "linked tab identifies its own row");
            Find("worktreeRow").Focus();
            await Key(PhysicalKey.F10, KeyModifiers.Shift);
            await Mouse(Find("cmd-openMainTree"));
            Check(IsActiveTab(source.Root) && showWorktrees && tabs.Count == 2, "return to main reuses its tab and restores expansion");
            HostWindow!.Resize(new Size(1080, 660));
            await Task.Delay(300);
            await Mouse(LinkedTab(), PointerButtons.Right);
            await Key(PhysicalKey.Escape);
            CheckBadge();
            await Mouse(LinkedTab(), PointerButtons.Right);
            await Mouse(Find("cmd-pinTab"));
            Check(LinkedTab().HasClass("pinnedTab") && IsActiveTab(source.Root), "pin a background worktree tab");
            CheckBadge();
            await capture("worktree-pinned");
            await Mouse(Find("tabPin"));
            HostWindow.Resize(new Size(1440, 900));
            await Task.Delay(300);
            await CheckFiles(source.Root, "MainOnly.cs", "LinkedOnly.cs");
            Element Branch(string name) => All("localBranch").Single(b => b.AriaLabel == name);
            await Mouse(Find("nav-files"));
            await Mouse(Branch(linked.Branch), twice: true);
            Check(IsActiveTab(linked.Folder) && tabs.Count == 2, "double clicking an occupied local branch reuses its worktree");
            Check(ExplorerVisible, "branch double click follows the checkout in the file tree");
            await CheckFiles(linked.Folder, "LinkedOnly.cs", "MainOnly.cs");
            SelectTab(source.Root);
            await Idle();
            await Mouse(Branch("feature/existing"), PointerButtons.Right);
            await Mouse(Find("cmd-worktree"));
            Check(Find("treeLocal").HasClass("modeOn"), "local worktree menu preselects branch");
            await Mouse(Find("applyDialog"));
            Check(data.Worktrees.Any(t => t.Branch == "feature/existing") && data.Branch == "main", "local branch checkout preserves main");
            await Mouse(Find("remoteBranch"), PointerButtons.Right);
            await Mouse(Find("cmd-worktree"));
            Check(Find("treeRemote").HasClass("modeOn"), "remote worktree menu preselects branch");
            await Mouse(Find("applyDialog"));
            Check(data.Worktrees.Any(t => t.Branch == "team") && data.LocalRefs["team"].TrackingName == "origin/team", "remote worktree tracks remote branch");
            Check(
                data.Changes.Length == 0 && data.Worktrees.Where(t => !t.Main).All(t => Path.GetDirectoryName(t.Folder) == defaults),
                "all creation modes use the default folder without adding untracked files"
            );
            FilterRefs("feature-existing");
            Invalidate();
            await Idle();
            Check(All("worktreeRow").Length == 1 && Find("worktreeRow").AriaLabel!.Contains("feature/existing"), "filter worktrees by directory");
            FilterRefs("");
            Invalidate();
            await Idle();
            await ScrollDown();
            await capture("multiple");
            Element Tree(string branch) => All("worktreeRow").Single(row => row.AriaLabel!.StartsWith(branch + "\n", StringComparison.Ordinal));
            await Mouse(Tree(linked.Branch), PointerButtons.Right);
            await Mouse(Find("cmd-delete"));
            Check(
                title == "删除工作树" && All("treeDeleteRemote").Length == 0 && All("applyDialog").Length == 0,
                "open dirty tree requires confirmation and hides missing upstream"
            );
            await Key(PhysicalKey.Escape);
            Check(dialog == null && Directory.Exists(linked.Folder) && tabs.Contains(linked.Folder, Projects.Paths), "cancel keeps the open worktree tab");
            await Mouse(Tree("team"), PointerButtons.Right);
            await Mouse(Find("cmd-delete"));
            Check(All("treeForceChanges").Length == 0 && All("treeDeleteRemote").Length == 1 && All("applyDialog").Length == 1, "clean tracked checkout needs no force");
            Check(All("treeRemoteStatus").Length == 0, "opening removal does not query the remote");
            await capture("remove-clean");
            Root!.Input.DispatchClick(Find("treeDeleteRemote"));
            Check(tabRead != null && canConfirm?.Invoke() == false, "pending remote check blocks confirmation");
            await Key(PhysicalKey.Escape);
            Check(dialog == null && tabRead == null && data.LocalRefs["team"].Worktree.Length > 0, "escape cancels an outstanding remote check");
            await Mouse(Tree("team"), PointerButtons.Right);
            await Mouse(Find("cmd-delete"));
            Root.Input.DispatchClick(Find("treeDeleteRemote"));
            Root.Input.DispatchClick(Find("treeDeleteRemote"));
            await Idle();
            Check(All("treeRemoteStatus").Length == 0 && All("applyDialog").Length == 1, "unchecking cancels the query and reenables local cleanup");
            Find("treeDeleteRemote").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Enter);
            Check(
                Find("treeRemoteStatus").TextContent.Contains("不存在") && Find("treeDeleteRemote").HasClass("unavailable") && All("applyDialog").Length == 1,
                "missing branch disables only remote deletion"
            );
            await capture("remote-missing");
            await Git("push", first.Root, "team:team");
            await Mouse(Find("treeRemoteRetry"));
            Check(!Find("treeDeleteRemote").HasClass("unavailable") && All("treeRemoteStatus").Length == 0, "retry restores the option when the remote is in sync");
            await Mouse(Find("treeDeleteRemote"));
            await capture("remote-match");
            await Mouse(Find("cancelDialog"));
            await Git("push", first.Root, "main:team");
            await Mouse(Tree("team"), PointerButtons.Right);
            await Mouse(Find("cmd-delete"));
            await Mouse(Find("treeDeleteRemote"));
            Check(Find("treeRemoteStatus").TextContent.Contains("1 个提交") && Find("treeDeleteRemote").HasClass("unavailable"), "new check detects one new server commit");
            await Mouse(Find("treeDeleteRemote"));
            Check(Find("treeDeleteRemote").HasClass("unavailable") && All("applyDialog").Length == 1, "blocked remote action cannot be reselected");
            await capture("remote-ahead");
            HostWindow.Resize(new Size(1080, 660));
            await Task.Delay(300);
            Check(Find("treeRemoteRetry").BoundingRect.Right <= Find("modalBody").BoundingRect.Right + 1, "remote status and retry fit small window");
            await capture("remote-ahead-compact");
            HostWindow.Resize(new Size(1440, 900));
            await Task.Delay(300);
            await Mouse(Find("applyDialog"));
            Check(data.Worktrees.Length == 3 && data.LocalRefs["team"].Worktree.Length == 0 && data.RemoteByName("origin/team") != null, "default removal keeps both branches");
            Check((await Runner.Run(first.Root, "git", ["show-ref", "--verify", "--quiet", "refs/heads/team"])).Code == 0, "local-only removal leaves server branch untouched");
            var moved = Path.Combine(output, "moved-checkout");
            Directory.Move(data.Worktrees.Single(t => t.Branch == "feature/existing").Folder, moved);
            await Refresh();
            Invalidate();
            await Idle();
            await ScrollDown();
            await Mouse(Tree("feature/existing"), PointerButtons.Right);
            await Mouse(Find("cmd-delete"));
            Check(title == "清理失效记录", "missing directory has a separate cleanup confirmation");
            await Mouse(Find("applyDialog"));
            Check(data.Worktrees.Length == 2 && Directory.Exists(moved) && data.LocalRefs.ContainsKey("feature/existing"), "cleanup only removes the selected missing record");
            await Git("-C", linked.Folder, "commit", "--allow-empty", "-m", "unmerged");
            await Git("push", "-u", "origin", linked.Branch + ":review/login");
            await Refresh();
            Invalidate();
            await Idle();
            async Task OpenRemoval()
            {
                await ScrollDown();
                await Mouse(Tree(linked.Branch), PointerButtons.Right);
                await Mouse(Find("cmd-delete"));
                Check(title == "删除工作树" && All("treeForceBranch").Length == 0 && All("applyDialog").Length == 0, "no destructive options selected by default");
                Check(Find("treeDeleteRemote").TextContent.Contains("origin/review/login"), "shows the actual tracked remote name");
            }
            foreach (var compact in new[] { false, true })
            {
                HostWindow.Resize(compact ? new Size(1080, 660) : new Size(1440, 900));
                await Task.Delay(300);
                await OpenRemoval();
                await Mouse(Find("treeDeleteRemote"));
                var remoteChoice = Find("treeDeleteRemote");
                Check(
                    remoteChoice.TextContent.Contains("远程分支与本地分支一致")
                        && !remoteChoice.HasClass("unavailable")
                        && All("treeRemoteStatus").Length == 0
                        && remoteChoice.BoundingRect.Height <= Find("treeDeleteLocal").BoundingRect.Height + 1,
                    "matching status follows the remote branch on the same line"
                );
                Find("treeForceChanges").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
                await Key(PhysicalKey.Enter);
                Check(All("applyDialog").Length == 1 && All("treeForceBranch").Length == 0, "remote-only cleanup works with keyboard consent for dirty files");
                await Mouse(Find("treeDeleteLocal"));
                Check(All("applyDialog").Length == 0 && All("treeForceBranch").Length == 1, "unmerged local branch requires separate consent");
                await Mouse(Find("treeForceBranch"));
                Check(
                    Find("applyDialog").BoundingRect.Bottom <= Root!.RootElement.BoundingRect.Bottom
                        && Find("treeForceChanges").BoundingRect.Bottom <= Find("modalBody").BoundingRect.Bottom + 1,
                    "expanded removal dialog fits window"
                );
                await capture(compact ? "remove-compact" : "remove-normal");
                await Mouse(Find("treeDeleteLocal"));
                Check(All("treeForceBranch").Length == 0 && All("applyDialog").Length == 1, "deselecting local cleanup hides its force control");
                await Mouse(Find("treeDeleteLocal"));
                Check(All("applyDialog").Length == 0, "deselecting local cleanup clears force consent");
                await Key(PhysicalKey.Escape);
                Check(dialog == null && File.Exists(linkedExample) && tabs.Contains(linked.Folder, Projects.Paths), "escape cancels cleanup without closing the linked tab");
            }
            await OpenRemoval();
            await Mouse(Find("treeDeleteLocal"));
            await Mouse(Find("treeForceBranch"));
            await Mouse(Find("treeDeleteRemote"));
            await Mouse(Find("treeForceChanges"));
            Root!.Input.DispatchClick(Find("applyDialog"));
            await Wait(() => dialog == null && Transferring(source.Root));
            Check(WriteBlocked(linked.Folder) && !WriteBlocked(first.Root), "worktree remains write-protected after eviction");
            SelectTab(first.Root);
            await Wait(() => IsActiveTab(first.Root) && tabRead == null);
            await Wait(() => !Transferring(source.Root));
            Check(IsActiveTab(first.Root) && !tabs.Contains(linked.Folder, Projects.Paths), "background removal does not switch back or close the independent repository");
            SelectTab(source.Root);
            await Idle();
            Check(
                IsActiveTab(source.Root) && !Directory.Exists(linked.Folder) && !tabs.Contains(linked.Folder, Projects.Paths) && data!.Worktrees.Length == 1,
                "deleting an open tree closes only its own tab"
            );
            Check(!data.LocalRefs.ContainsKey(linked.Branch) && data.RemoteByName("origin/review/login") == null, "confirmed local and remote branches removed");
            return;
        }
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_REVIEW") == "1")
        {
            var target = source.WorkPath("Example.cs");
            File.WriteAllText(target, "//before\nclass B {}\n");
            await Open(first.Root);
            await Idle();
            await Open(source.Root);
            await Idle();
            FilterHistory("first marker");
            await Idle();
            var result = searchHits;
            FilterHistory("");
            FilterHistory("first marker");
            Check(result is { Length: 1 } && ReferenceEquals(result, searchHits), "instant repeat search");
            FilterHistory("");
            await Idle();
            await Mouse(Find("openReflog"));
            await capture("reflog");
            await click("recoverRef", 0);
            await Key(PhysicalKey.Escape);
            Check((await source.ReadWorkspace()).Branch == "main", "escape recovery does not switch branches");
            if (dialog != null)
                Dismiss();
            PreferencesPage(6);
            await Idle();
            await capture("keys");
            await Mouse(Find("bindKey", 1));
            await Key(PhysicalKey.KeyJ, KeyModifiers.Alt);
            await click("savePrefs", 0);
            await click("closePrefs", 0);
            await Key(PhysicalKey.KeyJ, KeyModifiers.Alt);
            await Wait(() => picked != null && All("whitespaceMode").Length > 0);
            Check(InWork && Preferences.Load(SettingsPath).Shortcuts["work"] == "Alt+J", "custom shortcut persisted");
            await capture("changed");
            await Mouse(Find("whitespaceMode"));
            Check(mainDiff.Patch!.Added == 1 && mainDiff.Original!.Added == 2 && All("stageChunk").Length == 0, "whitespace mode is read-only");
            await click("parallelMode", 0);
            await capture("filtered");
            await Mouse(Find("restoreSpace"));
            Check(!mainDiff.IgnoreSpace && All("stageChunk").Length == 1, "restore actions from the read-only hunk");
            await click("inlineMode", 0);
            commit = "Keep my draft";
            await Mouse(Find("recentDrafts"));
            await click("priorItem", 0);
            await Key(PhysicalKey.Escape);
            Check(commit == "Keep my draft", "cancel draft replacement");
            await click("recentDrafts", 0);
            await click("priorItem", 0);
            await click("applyDialog", 0);
            Check(commit == "first marker", "replace draft");
            await click("groupDiscard", 0);
            await click("applyDialog", 0);
            await Wait(() => All("undoDiscard").Length == 1);
            await Mouse(Find("toastUndo"));
            await Key(PhysicalKey.Escape);
            Check(data!.Changes.Length == 0 && All("undoDiscard").Length == 1, "cancel toast undo keeps the toolbar action");
            await click("undoDiscard", 0);
            await click("applyDialog", 0);
            Check(File.ReadAllText(target).Contains("class B") && data.Changes.Length == 1, "discard and undo");
            File.WriteAllText(source.WorkPath(".env.local"), "TOKEN=dummy-test-only\n");
            await source.Stage(null);
            await Refresh();
            Invalidate();
            await Idle();
            FilterFiles("Example.cs", false);
            await Idle();
            Check(workList is { StagedCount: 2, HiddenStaged: 1 }, "one staged path hidden by the filter");
            await Mouse(Find("commitScope"));
            Check(All("workName").Length == 2 && Find("workName").TextContent.Contains(".env.local"), "commit scope lists hidden paths first");
            await Key(PhysicalKey.Escape);
            Check(commit == "first marker" && fileQuery == "Example.cs", "cancel commit scope keeps draft and filter");
            FilterFiles("", false);
            await Idle();
            Check(All("commitScope").Length == 0, "unfiltered composer stays compact");
            prefs.Provider = 0;
            prefs.ApiBase = "http://127.0.0.1:1/v1";
            prefs.Model = "local-only";
            await click("aiDraft", 0);
            await capture("privacy");
            Check(All("includeSensitive").Length == 1, "AI local review before service call");
            await Key(PhysicalKey.Escape);
            await Task.Run(() =>
            {
                for (var i = 0; i < 740; i++)
                {
                    var path = source.WorkPath($"src/sub{i / 100}/View{i:D4}.cs");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, "// test\n");
                }
            });
            await Refresh();
            Invalidate();
            await Idle();
            Check(data!.Changes.Length == 742 && All("changeItem").Length < 120, "large list bounded");
            var panel = panelScrolls["workFiles"].Scroll;
            panel.JumpTo(0, panel.MaxOffset.Y);
            await Idle();
            Check(All("changeItem").Any(e => e.AriaLabel?.EndsWith("View0739.cs") == true), "virtual list reaches last file");
            await Mouse(Find("fileTree"));
            await capture("tree");
            await Mouse(Find("dirEntry"));
            Check(All("dirEntry").Length == 1, "folder collapse");
            await Mouse(Find("dirEntry"));
            await Mouse(Find("workToolbar").Children.SelectMany(walk).First(x => x.HasClass("searchInput")));
            Root!.Input.DispatchTextInput("sub7/View073");
            await Idle();
            Check(All("changeItem").Length == 10, $"filter matches file path {fileQuery} ({All("changeItem").Length})");
            await Mouse(Find("repoTab", 0));
            await Mouse(Find("repoTab", 1));
            await Idle();
            Check(fileTree && All("changeItem").Length == 10 && commit == "first marker", "per-tab filter and draft");
            HostWindow!.Resize(new Size(1080, 660));
            await Task.Delay(300);
            await capture("small-files");
            await Mouse(Find("recentDrafts"));
            await capture("small-recent");
            await Key(PhysicalKey.Escape);
            var tries = 0;
            StartTransfer(source.Root, "推送", async (_, ct) =>
            {
                if (++tries == 1)
                {
                    await source.ReadChanges();
                    await Task.Delay(Timeout.Infinite, ct);
                }
                return "推送成功";
            });
            await Wait(() => transfers[0].Trace is { Revision: > 0, Current.Command: "" } && All("openTransfers").Any(e => e.TextContent == "正在推送"));
            Check(
                Find("openTransfers").TextContent == "正在推送" && walk(Find("openTransfers")).Any(x => x.HasClass("actionRing")),
                "push shows the active operation with a spinner"
            );
            Check(Find("openTransfers").BoundingRect.Right < Find("foot").BoundingRect.Center.X, "push uses the left status area");
            await capture("small-pushing");
            await Mouse(Find("repoTab", 0));
            Check(IsActiveTab(first.Root) && Transferring(source.Root) && busy == "", "switch while another tab synchronizes");
            Check(Find("openTransfers").TextContent.Contains(projects.DisplayName(source.Root)), "background push identifies its repository");
            await Mouse(Find("openTransfers"));
            Check(All("liveLines").Length == 0, "synchronization logs start collapsed");
            await Mouse(Find("syncToggle"));
            Check(Find("liveLines").TextContent.Contains("git status"), "running transfer shows its own command history");
            await capture("small-tasks");
            await Mouse(Find("stopTransfer"));
            await Wait(() => All("retryTransfer").Length == 1);
            Check(transfers.First().Failed && !Transferring(source.Root), "stop only the selected job");
            await click("retryTransfer", 0);
            await Key(PhysicalKey.Escape);
            Check(tries == 1 && All("retryTransfer").Length == 1, "cancel retry returns to the sync list");
            await click("retryTransfer", 0);
            await click("applyDialog", 0);
            await Idle();
            Check(tries == 2 && !transfers[0].Failed && IsActiveTab(first.Root), "retry preserves focus and repository");
            Check(dialog == null && All("openTransfers").Length == 0, "completed retry leaves no modal or footer task");
            var bare = Path.Combine(output, "local.git");
            (await Runner.Run(output, "git", ["init", "--bare", bare])).Require();
            await first.SaveRemote(null, "origin", bare);
            await source.SaveRemote(null, "origin", Path.Combine(output, "missing.git"));
            var group = new ProjectGroup { Name = "Workspace", Members = [first.Root, source.Root] };
            FetchProject(group);
            await Wait(() => !transfers.Any(x => x.Running));
            Check(transfers.Count == 2 && transfers.Count(x => x.Failed) == 1, "batch fetch collects independent outcomes");
            Check(dialog == null && All("openTransfers").Length == 0, "batch fetch finishes without a modal or stale progress");
            await Mouse(Find("openCommandLog"));
            await capture("small-sync-log");
            await Mouse(Find("transferHistory"));
            Check(Find("syncList").TextContent.Contains("无法访问远程仓库") && !Find("syncList").TextContent.Contains("missing.git"), "batch error has a short explanation");
            Check(All("retryTransfer").Length == 1, "failed sync can be retried from the log");
            await capture("small-results");
            await Mouse(Find("syncToggle"));
            Check(Find("syncMessage").TextContent.Contains("missing.git") && Find("liveLines").TextContent.Contains("git fetch"), "expanded failure includes error and commands");
            await capture("small-sync-detail");
            Find("syncToggle").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Enter);
            Check(All("liveLines").Length == 0, "collapse sync details by keyboard");
            HostWindow!.Resize(new Size(1440, 900));
            await Task.Delay(300);
            await capture("normal-results");
            await Mouse(Find("syncToggle", 1));
            Check(Find("liveLines").TextContent.Contains("git fetch") && !Find("syncList").TextContent.Contains("missing.git"), "independent successful fetch log");
            await capture("normal-sync-detail");
            await Key(PhysicalKey.Escape);
            HostWindow!.Resize(new Size(1080, 660));
            await Task.Delay(300);
            PreferencesPage(6);
            await Idle();
            await capture("small-keys");
            await click("cancelPrefs", 0);
            await Key(PhysicalKey.KeyR, KeyModifiers.Control | KeyModifiers.Alt);
            await capture("small-reflog");
            Check(All("recoverRef").Length > 0, "open reflog by keyboard");
            await Key(PhysicalKey.Escape);
            return;
        }
        const string codeSubject = "rev 87: fix `UserService` and ``Get`User``";
        const string codeBody = "Call `Open()` here.\nUnmatched `marker\nnext` and ```fence```";
        var imports = new System.Text.StringBuilder();
        for (var i = 0; i < 90; i++)
        {
            var message = i == 87 ? codeSubject + "\n\n" + codeBody : $"rev {i:D2}";
            imports.Append(
                $"commit refs/heads/main\ncommitter Local <test@example.invalid> {1800000000 + i} +0000\ndata {System.Text.Encoding.UTF8.GetByteCount(message)}\n{message}\n"
                    + (i == 0 ? "from refs/heads/main^0\n" : "")
                    + "\n"
            );
        }
        (await Runner.Run(source.Root, "git", ["fast-import", "--quiet"], imports.ToString())).Require();
        var sample = source.WorkPath("Example.cs");
        var lines = Enumerable.Range(1, 20000).Select(i => i % 200 == 0 ? $"// find-me-{i}" : $"int item{i} = {i};");
        File.WriteAllText(sample, string.Join("\n", lines) + "\n");
        File.WriteAllText(source.WorkPath("Small.cs"), "class Small {}\n");
        await Open(first.Root);
        await Idle();
        await Open(source.Root);
        await Idle();
        Check(tabs.Count == 2 && All("tabDirty").Length == 1, "tab state and dirty marker");
        File.WriteAllText(first.WorkPath("new.cs"), "class Inactive {}");
        await Wait(() => All("tabDirty").Length == 2);
        Check(IsActiveTab(source.Root), "inactive tab notices external edits");
        var tagsOpen = showTags;
        await Mouse(Find("groupLabel", 2), twice: true);
        Check(showTags == tagsOpen && !Root!.Selection.HasSelection, "double-clicking the tags heading leaves no text selection");
        var search = walk(Find("refSearch")).OfType<InputElement>().Single();
        await Mouse(search);
        Root!.Input.DispatchTextInput("main");
        await Idle();
        await Mouse(walk(Find("refSearch")).Single(e => e.HasClass("clear")));
        Check(search.IsFocused && search.Value == "", "clearing a search keeps the input focused");
        await Mouse(Find("commitRow", 2));
        await Key(PhysicalKey.ArrowDown);
        await Key(PhysicalKey.ArrowUp, KeyModifiers.Shift);
        Check(selected == 2 && selectedCommits.Count == 2, "keyboard extends the history selection");
        var last = HistoryRows.Length - 1;
        await Key(PhysicalKey.End);
        Check(selected == last && Root.FocusManager.FocusedElement?.AriaLabel == ViewedCommit, "End focuses the last loaded commit");
        await Key(PhysicalKey.Home);
        Check(selected == 0 && Root.FocusManager.FocusedElement?.AriaLabel == ViewedCommit, "Home returns focus to the first commit");
        string[] Codes(Element item) => walk(item).Where(e => e.HasClass("messageCode")).Select(e => e.TextContent).ToArray();
        Check(Codes(Find("commitRow", 2)) is ["UserService", "Get`User"], "history recognizes single and double backticks");
        await Mouse(Find("commitRow", 2));
        var rowStyle = walk(Find("commitRow", 2)).Single(e => e.HasClass("richMessage")).ComputedStyle!;
        var titleStyle = Find("commitSubject").ComputedStyle!;
        Check(
            titleStyle.FontSize == rowStyle.FontSize && titleStyle.FontWeight == rowStyle.FontWeight && titleStyle.Color.Equals(rowStyle.Color),
            "commit detail title matches the selected history subject"
        );
        Check(
            Codes(Find("commitSubject")) is ["UserService", "Get`User"] && Codes(Find("commitBody")) is ["Open()"],
            "commit details only style paired inline markers on the same line"
        );
        Check(Root!.Selection.Select(Find("commitSubject"), 0, codeSubject.Length) && Root.Selection.SelectedText == codeSubject, "selection preserves the original backticks");
        Root.Selection.Clear();
        await Mouse(Find("commitSubject"), twice: true);
        Check(Root!.Selection.SelectedText == "rev", "commit details still support word selection");
        var a = ViewedCommit;
        await Mouse(Find("commitRow", 5));
        var b = ViewedCommit;
        await Mouse(Find("commitRow", 3), PointerButtons.X1);
        Check(ViewedCommit == a && a != b, "back button");
        await Mouse(Find("commitRow", 3), PointerButtons.X2);
        Check(ViewedCommit == b, "forward button");
        await Key(PhysicalKey.F5);
        Check(ViewedCommit == b, "refresh retains selected commit");
        await Mouse(Find("commitRow", 7), mods: KeyModifiers.Control);
        var pair = selectedCommits.ToArray();
        await Key(PhysicalKey.F5);
        Check(pair.Length == 2 && selectedCommits.SetEquals(pair), "refresh retains pair comparison");
        await Mouse(Find("commitRow", 5));
        await Key(PhysicalKey.KeyP, KeyModifiers.Control);
        Check(!Find("quickInput").IsFocused, "Ctrl+P leaves search unfocused");
        await Mouse(Find("quickInput"));
        Root!.Input.DispatchTextInput("Library");
        await Task.Delay(220);
        Check(All("quickItem").Length == 1, "Ctrl+P filters repositories");
        await capture("quick");
        await Key(PhysicalKey.Escape);
        Check(dialog == null && IsActiveTab(source.Root), "quick picker cancel");
        await Key(PhysicalKey.Tab, KeyModifiers.Control);
        Check(IsActiveTab(first.Root), "Ctrl+Tab follows visible tab order");
        await Key(PhysicalKey.Tab, KeyModifiers.Control | KeyModifiers.Shift);
        Check(IsActiveTab(source.Root), "reverse tab order");
        FilterHistory("first marker");
        await Idle();
        Check(HistoryRows.Length == 1 && All("commitRow").Length == 1, "full repository search");
        await Mouse(Find("commitRow"));
        var older = ViewedCommit;
        FilterHistory("");
        await Idle();
        Check(older != null && ViewedCommit == older && historyOffset > 0, "search back to graph");
        await Mouse(Find("locateHead"));
        Check(ViewedCommit == data!.Head && locatedBranch == data.Branch && historyOffset == 0, "toolbar returns from older history to the current branch");
        await click("nav", 1);
        await Wait(() => picked != null);
        await Mouse(Find("changeItem"));
        await Key(PhysicalKey.ArrowDown, KeyModifiers.Shift);
        Check(workSelection.Count == 2 && picked?.Name == "Small.cs" && Find("changeItem", 1).IsFocused, "Shift+Down extends the selection and follows the file preview");
        await Key(PhysicalKey.ArrowUp, KeyModifiers.Shift);
        Check(workSelection.Count == 1 && picked?.Name == "Example.cs", "Shift+Up contracts the file selection");
        await Key(PhysicalKey.KeyA, KeyModifiers.Control);
        Check(workSelection.Count == 2 && !Root.Selection.HasSelection, "Ctrl+A selects files without selecting page text");
        await Key(PhysicalKey.Escape);
        FilterFiles("Small", false);
        await Idle();
        await Mouse(Find("changeItem"));
        await Key(PhysicalKey.KeyA, KeyModifiers.Control);
        Check(workSelection.SetEquals(["Small.cs"]), "Ctrl+A respects the file filter");
        FilterFiles("", false);
        await Idle();
        Root.Input.DispatchClick(Find("changeItem", 0));
        Root.Input.DispatchClick(Find("changeItem", 1));
        await Idle();
        Check(picked?.Name == "Small.cs" && busy == "", "superseded diff ignored");
        async Task CheckWorkspaceLayout()
        {
            Check(Math.Abs(Find("workToolbar").BoundingRect.Bottom - Find("compareHead").BoundingRect.Bottom) < 1, "file and diff toolbars align");
            Check(Find("draftScroll").ScrollController?.MaxOffset.Y < 1, "empty commit body has no scrollbar");
            Check(walk(Find("pickedFile")).Any(e => e.HasClass("fileMarker")), "selected file has a marker");

            double Height() => Find("draftScroll").BoundingRect.Height;
            var initial = Height();
            var buttonsBottom = Find("draftActions").BoundingRect.Bottom;
            var draft = commit;
            void Send(RawPointerEventType type, Point point, PointerButtons button, PointerButtons pressed) =>
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(type, PointerType.Mouse, 1, point, button, pressed, KeyModifiers.None, TimeSpan.FromMilliseconds(clock += 35), 0, 0, 0, false)
                );
            async Task Drag(int dy, bool cancel = false)
            {
                var start = Find("splitComposer").BoundingRect.Center;
                var end = new Point(start.X, start.Y + dy);
                clock += 650;
                Send(RawPointerEventType.Down, start, PointerButtons.Left, PointerButtons.Left);
                Send(RawPointerEventType.Move, end, PointerButtons.None, PointerButtons.Left);
                await Idle();
                Check(panelDrag?.Panel == Panel.Composer && Math.Abs(Find("draftActions").BoundingRect.Bottom - buttonsBottom) < 1, "composer drag keeps buttons in place");
                if (cancel)
                    await Key(PhysicalKey.Escape);
                Send(RawPointerEventType.Up, end, PointerButtons.Left, PointerButtons.None);
                await Idle();
            }
            await Drag(-64);
            Check(
                Math.Abs(Height() - initial - 64) <= 1 && Math.Abs((Preferences.Load(SettingsPath).CommitEditorHeight ?? 0) - Height()) <= 1,
                "drag grows and saves the commit editor"
            );
            await Drag(36, cancel: true);
            Check(Math.Abs(Height() - initial - 64) <= 1 && panelDrag == null, "Escape cancels composer resize");
            await Drag(-1000);
            Check(Math.Abs(Find("fileGroups").BoundingRect.Height - MinWorkListHeight) <= 1, "composer leaves room for files");
            var divider = Find("splitComposer").BoundingRect.Center;
            clock += 650;
            for (var i = 0; i < 2; i++)
            {
                Send(RawPointerEventType.Down, divider, PointerButtons.Left, PointerButtons.Left);
                await Idle();
                Check(Find("splitComposer").BoundingRect.Center.Y == divider.Y, "pressing the divider does not move it");
                Send(RawPointerEventType.Up, divider, PointerButtons.Left, PointerButtons.None);
            }
            await Idle();
            Check(prefs.CommitEditorHeight == null && Math.Abs(Height() - initial) <= 1, "double click resets the commit editor");
            await Drag(1000);
            Check(Math.Abs(Height() - MinCommitEditorHeight) <= 1, "commit editor keeps its minimum height");
            Find("splitComposer").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.ArrowUp);
            Check(Math.Abs(Height() - MinCommitEditorHeight - 10) <= 1, "arrow resizes the commit editor");
            await Key(PhysicalKey.Home);
            Check(prefs.CommitEditorHeight == null && Math.Abs(Height() - initial) <= 1 && commit == draft, "Home restores the responsive height without changing the draft");
        }
        await CheckWorkspaceLayout();
        await Mouse(Find("changeItem"));
        Check(mainDiff.Layout is { Virtual: true } && All("codePair").Length < 220, "bounded 20k row diff");
        await Mouse(Find("selectableLine", 0));
        Check(mainDiff.Selected.Count == 1, "pick line");
        await Key(PhysicalKey.Escape);
        Check(mainDiff.Selected.Count == 0, "cancel line selection");
        await Mouse(Find("selectableLine", 0));
        // A checked row also contains a clickable tick. Address rows, not gutter child offsets.
        var third = All("codeCell").Select(row => walk(row).FirstOrDefault(e => e.HasClass("lineNo") && e.HasClass("selectableLine"))).Where(line => line != null).ElementAt(2);
        await Mouse(third!, mods: KeyModifiers.Shift);
        Check(mainDiff.Selected.Count == 3, "range selection");
        await capture("stage-lines");
        await click("stageLines", 0);
        await Idle();
        Check(data!.Changes.Any(c => c.Staged) && data.Changes.Any(c => c.Unstaged), "stage selected lines");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root.Input.DispatchTextInput("find-me-");
        await Task.Delay(300);
        Check(mainDiff.Hits.Count == 100, "code search count");
        await Key(PhysicalKey.Enter, KeyModifiers.Shift);
        Check(mainDiff.MatchAt == 99 && mainDiff.ActiveScroll.OffsetY > 300000 && All("codePair").Length < 220, "find wraps to last match");
        await capture("find-large");
        await Key(PhysicalKey.Escape);
        await click("parallelMode", 0);
        await click("fullMode", 0);
        Find("fullMode").Focus();
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Check(mainDiff.Full != null && mainDiff.FindOpen && mainDiff.Hits.Count == 100, "full file search");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Check(((InputElement)Find("codeFindInput")).SelectedText == "find-me-", "Ctrl+F selects the existing search term");
        await Key(PhysicalKey.Escape);
        Check(Find("fullMode").IsFocused, "repeated Ctrl+F keeps the original focus on Escape");
        await click("inlineMode", 0);
        await click("parallelMode", 0);
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Check(mainDiff.Hits.Count == 100 && mainDiff.Layout?.Split == true, "parallel view search");
        await Key(PhysicalKey.Escape);
        await click("inlineMode", 0);
        commit = "原有草稿";
        await OfferDraft(data!, "AI 新草稿", lifetime.Token);
        await Idle();
        Check(commit == "AI 新草稿" && dialog == null, "AI directly replaces existing draft");
        HostWindow!.Resize(new Size(1080, 660));
        await Task.Delay(350);
        await CheckWorkspaceLayout();
        commit = "原有草稿";
        await OfferDraft(data!, "AI 新草稿", lifetime.Token);
        await Idle();
        Check(commit == "AI 新草稿" && dialog == null, "AI directly replaces existing draft in compact window");
        var refsScroll = panelScrolls["refs"].Scroll;
        refsScroll.JumpTo(0, refsScroll.MaxOffset.Y);
        await Idle();
        await Mouse(Find("toggleTrees"));
        Check(dialog == null && All("worktreeRow").Length == 0 && All("emptyTrees").Length == 1, "hide main worktree in sidebar");
        await capture("worktrees");
        await Mouse(Find("addTree"));
        await Key(PhysicalKey.Escape);
        Check(dialog == null && showWorktrees, "cancel creation keeps worktrees expanded");
        await Mouse(Find("toggleModules"));
        await Mouse(Find("addModule"));
        await Key(PhysicalKey.Escape);
        Check(dialog == null && showModules, "cancel submodule returns to inline list");
        await click("nav", 0);
        (await Runner.Run(source.Root, "git", ["switch", "-c", "feature/external"])).Require();
        await Wait(() => data!.Branch == "feature/external");
        Check(page == "history", "external checkout refreshes history");
        var originalWidth = prefs.SidebarWidth;
        prefs.SidebarWidth = SidebarLimit;
        FilterHistory("first marker");
        await Idle();
        Check(sidebarWidth == SidebarLimit && Find("openIdentity").BoundingRect.Right <= Find("bar").BoundingRect.Right, "compact toolbar fits with the widest branch panel");
        Find("locateHead").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
        await Key(PhysicalKey.Enter);
        Check(historyFilter == "" && ViewedCommit == data!.Head && locatedBranch == "feature/external", "keyboard locates the new branch from filtered history");
        prefs.SidebarWidth = originalWidth;
        await Key(PhysicalKey.KeyP, KeyModifiers.Control);
        await Task.Delay(200);
        await capture("quick-compact");
        Check(!Find("quickInput").IsFocused, "compact quick picker leaves search unfocused");
        await Key(PhysicalKey.ArrowDown);
        await Key(PhysicalKey.Enter);
        Check(IsActiveTab(first.Root), "quick picker keyboard selection");
        foreach (var item in toasts.ToArray())
            RemoveToast(item);
        for (var i = 0; i < 4; i++)
            Notify(ToastKind.Success, "已完成 " + (i + 1));
        await Idle();
        NotifyError("模拟错误\n详细信息");
        await Idle();
        Check(
            toasts.Count == 5 && toasts.Take(4).Any(t => t.Kind == ToastKind.Error && t.Repository == first.Root) && toasts[4].Timer == null,
            "error priority and repository name"
        );
        await capture("stack-priority");
        string? copied = null;
        testClipboard = value => copied = value;
        try
        {
            await Mouse(Find("toastError"), PointerButtons.Right);
        }
        finally
        {
            testClipboard = null;
        }
        Check(copied == "模拟错误\n详细信息", "right-click copies complete error text");
        await Mouse(Find("closeToast"));
        await Idle();
        Check(All("toast").Length == 4 && toasts[0].Shift < 1, "stack settles");
        await capture("compact");
        await Key(PhysicalKey.KeyB, KeyModifiers.Control | KeyModifiers.Alt);
        await Mouse(Find("edit"));
        await Key(PhysicalKey.Enter);
        Check(dialog != null && canConfirm?.Invoke() == false, "Enter respects form validation");
        Root.Input.DispatchTextInput("test/enter");
        await Idle();
        await Key(PhysicalKey.Enter);
        Check(dialog == null && data!.Branch == "test/enter", "Enter creates the named branch");
    }
}
#endif
