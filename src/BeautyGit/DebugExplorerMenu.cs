#if DEBUG
using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckExplorerMenuUi(string output, Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        var testRoot = Environment.GetEnvironmentVariable(ExplorerContextMenu.RootOverrideEnv);
        if (string.IsNullOrWhiteSpace(testRoot) || !testRoot.StartsWith(@"Software\BeautyGit.Tests\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("BEAUTYGIT_EXPLORER_REG_ROOT must point to Software\\BeautyGit.Tests\\...");

        var logPath = Path.Combine(output, "explorer.log");
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new InvalidOperationException(message + " / " + error + " / " + title + " / " + (dialog != null));
            File.AppendAllText(logPath, message + "\n");
        }
        Element[] All(string cls) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ToArray();
        Element Find(string cls) => All(cls).First();
        async Task AfterLayout()
        {
            var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Root!.RequestAfterLayout(() => frame.TrySetResult());
            Invalidate();
            await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        async Task ScrollGit(bool bottom)
        {
            var panel = Find("gitSettings");
            var scroller = panel.ScrollController ?? panel.GetScrollContainer();
            if (scroller != null)
                scroller.JumpTo(0, bottom ? scroller.MaxOffset.Y : 0);
            await Task.Delay(150);
            await AfterLayout();
        }
        async Task Key(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, modifiers, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), key.ToString().Replace("Key", ""));
            await Task.Delay(180);
            while (busy != "")
                await Task.Delay(50);
            await AfterLayout();
        }
        async Task WaitFor(Func<bool> condition, string description, int timeoutMs = 8000)
        {
            var sw = Stopwatch.StartNew();
            while (!condition())
            {
                if (sw.ElapsedMilliseconds > timeoutMs)
                    throw new InvalidOperationException("等待超时：" + description);
                await Task.Delay(60);
            }
            await AfterLayout();
        }
        async Task RunChildCli(params string[] args)
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
            foreach (var a in args)
                psi.ArgumentList.Add(a);
            psi.Environment["BEAUTYGIT_SETTINGS"] = SettingsPath;
            psi.Environment[ExplorerContextMenu.RootOverrideEnv] = testRoot;
            psi.Environment.Remove("BEAUTYGIT_CAPTURE");
            psi.Environment.Remove("BEAUTYGIT_TEST_EXPLORER_MENU");
            using var proc = Process.Start(psi)!;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await proc.WaitForExitAsync(cts.Token);
            Check(proc.ExitCode == 0, $"子进程转发命令成功 ({string.Join(' ', args)})");
        }

        DirectoryInfo? externalTemp = null;
        try
        {
            var currentExe = CurrentExecutablePath;
            var repoA = await Repository.Init(Path.Combine(output, "RepoA"));
            await repoA.SetIdentity("林晓", "lin@example.invalid");
            File.WriteAllText(Path.Combine(repoA.Root, "hello.txt"), "hello\n");
            await repoA.Stage(null);
            await repoA.Commit("init: first commit");

            // Must stay outside the BeautyGit repository so no ancestor contains .git.
            externalTemp = Directory.CreateTempSubdirectory("BeautyGit-ShellUi-");
            var plainDir = Directory.CreateDirectory(Path.Combine(externalTemp.FullName, "PlainWorkspace")).FullName;
            var nestedRepo = await Repository.Init(Path.Combine(plainDir, "ChildRepo"));
            await nestedRepo.SetIdentity("林晓", "lin@example.invalid");
            File.WriteAllText(Path.Combine(nestedRepo.Root, "child.txt"), "child\n");
            await nestedRepo.Stage(null);
            await nestedRepo.Commit("init: child commit");

            // 1. Open Git Configuration tab and inspect initial disabled state.
            Settings();
            await Task.Delay(200);
            await click("prefsTab1", 0);
            await Task.Delay(250);
            await ScrollGit(true);
            await capture("git-explorer-disabled");
            Check(
                Find("explorerStatusBadge").TextContent == "未启用"
                    && All("explorerOpen").Length == 0
                    && ExplorerContextMenu.Inspect(currentExe, testRoot).State == ExplorerMenuState.Disabled,
                "初始状态显示未启用且不写注册表"
            );

            // 2. Toggle enabled in draft and cancel -> registry remains clean.
            await click("explorerEnabled", 0);
            await ScrollGit(true);
            await capture("git-explorer-enabled-draft");
            Check(
                All("explorerOpen").Length == 1
                    && All("explorerClone").Length == 1
                    && All("explorerStyleChoices").Length == 1
                    && ExplorerContextMenu.Inspect(currentExe, testRoot).State == ExplorerMenuState.Disabled,
                "开启草稿展示菜单层级与两个动作，取消前不写注册表"
            );
            await click("cancelPrefs", 0);
            await click("discardPrefs", 0);
            Check(!InPreferences && !prefs.ExplorerMenu.Enabled && ExplorerContextMenu.Inspect(currentExe, testRoot).State == ExplorerMenuState.Disabled, "取消丢弃右键菜单草稿");

            // 3. Keyboard toggle + flat mode + Ctrl+S save.
            Settings();
            await Task.Delay(200);
            await click("prefsTab1", 0);
            await Task.Delay(220);
            await ScrollGit(true);
            Find("explorerEnabled").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Enter);
            await ScrollGit(true);
            await click("explorerFlat", 0);
            await Key(PhysicalKey.KeyS, KeyModifiers.Control);
            var flatStatus = ExplorerContextMenu.Inspect(currentExe, testRoot);
            Check(
                flatStatus is { State: ExplorerMenuState.Active, RegisteredSubmenu: false, RegisteredOpen: true, RegisteredClone: true }
                    && Find("explorerStatusBadge").TextContent == "已启用",
                "键盘开启并 Ctrl+S 保存平铺右键菜单"
            );
            await capture("git-explorer-saved-flat");

            // 4. Switch to submenu and save.
            await click("explorerSubmenu", 0);
            await click("savePrefs", 0);
            var subStatus = ExplorerContextMenu.Inspect(currentExe, testRoot);
            Check(subStatus is { State: ExplorerMenuState.Active, RegisteredSubmenu: true, RegisteredOpen: true, RegisteredClone: true }, "切换并保存为级联子菜单");

            // 5. Uncheck clone -> style switcher hides automatically, saving registers single flat entry.
            await click("explorerClone", 0);
            Check(All("explorerStyleChoices").Length == 0, "仅勾一项时隐藏子菜单层级切换");
            await click("savePrefs", 0);
            var singleStatus = ExplorerContextMenu.Inspect(currentExe, testRoot);
            Check(singleStatus is { State: ExplorerMenuState.Active, RegisteredSubmenu: false, RegisteredOpen: true, RegisteredClone: false }, "单动作自动按单行平铺写入注册表");
            await click("closePrefs", 0);

            // 6. Simulate outdated path -> verify badge + repair button works.
            ExplorerContextMenu.Apply(new(true, true, true, true), Path.Combine(output, "old-dir", "BeautyGit.exe"), testRoot);
            Settings();
            await Task.Delay(200);
            await click("prefsTab1", 0);
            await Task.Delay(220);
            await ScrollGit(true);
            await capture("git-explorer-stale");
            Check(Find("explorerStatusBadge").TextContent == "指向旧路径" && All("repairExplorer").Length == 1, "检测到旧路径时显示提醒与一键更新按钮");
            await click("repairExplorer", 0);
            await Task.Delay(200);
            Check(
                Find("explorerStatusBadge").TextContent == "已启用" && ExplorerContextMenu.Inspect(currentExe, testRoot).State == ExplorerMenuState.Active,
                "一键更新为当前程序路径成功"
            );

            // 7. Verify compact 1080x660 window layout.
            await click("explorerClone", 0);
            await click("savePrefs", 0);
            HostWindow!.Resize(new Size(1080, 660));
            await Task.Delay(350);
            await ScrollGit(true);
            await capture("git-explorer-compact");
            var card = Find("explorerCard").BoundingRect;
            var content = Find("prefsContent").BoundingRect;
            Check(
                card.Right <= content.Right + 1 && Find("savePrefs").BoundingRect.Bottom <= Find("prefsPage").BoundingRect.Bottom + 1,
                "1080x660 小窗口下右键菜单配置卡片无溢出且底栏可见"
            );
            await click("closePrefs", 0);

            // 8. Real single-instance Named Pipe IPC: open Git repo via child process.
            await RunChildCli("open", repoA.Root);
            await WaitFor(() => !home && repo != null && Projects.Paths.Equals(repo.Root, repoA.Root), "单实例打开 Git 仓库标签页");
            Check(tabs.Any(p => Projects.Paths.Equals(p, repoA.Root)), "通过单实例管道唤醒窗口并打开仓库");

            // 9. Real single-instance IPC: open non-Git folder -> friendly guidance dialog.
            HostWindow!.Resize(new Size(1440, 900));
            await Task.Delay(300);
            await RunChildCli("open", plainDir);
            await WaitFor(() => dialog != null && All("shellGuide").Length == 1, "非 Git 目录弹出友好引导对话框");
            await capture("shell-non-repo-guide");
            Check(All("shellScanFolder").Length == 1 && All("shellCloneHere").Length == 1, "非 Git 目录引导提供扫描下级仓库与在此克隆选项");

            // 10. Real single-instance IPC: clone folder -> prefilled path + URL auto-derives folder name.
            await RunChildCli("clone", plainDir);
            await WaitFor(() => dialog != null && title == "克隆仓库", "单实例打开克隆仓库对话框");
            var inputs = walk(Find("modal")).OfType<InputElement>().ToArray();
            Check(inputs.Length == 2 && Projects.Paths.Equals(inputs[1].Value, plainDir), "克隆对话框自动预填右键目标目录");
            inputs[0].Focus();
            Root!.Input.DispatchTextInput("https://github.com/org/sample-demo.git");
            await Task.Delay(180);
            await AfterLayout();
            var expectedDest = Path.Combine(plainDir, "sample-demo");
            inputs = walk(Find("modal")).OfType<InputElement>().ToArray();
            Check(Projects.Paths.Equals(inputs[1].Value, expectedDest), "填写仓库地址后自动拼接子文件夹名 · " + inputs[1].Value);
            await capture("shell-clone-prefilled");
            await Key(PhysicalKey.Escape);
            Check(dialog == null, "按 Esc 关闭克隆对话框");
        }
        finally
        {
            ExplorerContextMenu.DeleteRootForTests(testRoot);
            if (externalTemp != null && externalTemp.Exists)
            {
                foreach (var f in externalTemp.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    if (f.IsReadOnly)
                        f.IsReadOnly = false;
                externalTemp.Delete(true);
            }
        }
    }
}
#endif
