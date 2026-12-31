using BeautyGit.Core;
using Microsoft.Win32;

static class ExplorerMenuChecks
{
    public static void Run(DirectoryInfo dir, Action<bool, string> test)
    {
        var repoDir = Directory.CreateDirectory(Path.Combine(dir.FullName, "中文 Folder")).FullName;

        var openCmd = LaunchCommand.Parse(["open", repoDir]);
        test(openCmd is { Action: LaunchAction.Open } && Projects.Paths.Equals(openCmd.Path, repoDir), "parse open launch command");

        var cloneCmd = LaunchCommand.Parse(["clone", repoDir + Path.DirectorySeparatorChar]);
        test(cloneCmd is { Action: LaunchAction.Clone } && Projects.Paths.Equals(cloneCmd.Path, repoDir), "parse clone launch command trims trailing separator");

        var driveRoot = LaunchCommand.Parse(["open", "C:\""]);
        test(driveRoot is { Action: LaunchAction.Open, Path: @"C:\" }, "parse Windows Explorer drive root quote quirk");

        var positional = LaunchCommand.Parse([repoDir]);
        test(positional is { Action: LaunchAction.Open } && Projects.Paths.Equals(positional.Path, repoDir), "parse legacy positional folder argument");

        test(LaunchCommand.Parse([]) == null && LaunchCommand.Parse(["unknown", repoDir]) == null, "ignore empty or unknown launch verbs");

        test(LaunchCommand.InferCloneFolderName("https://github.com/org/my-app.git") == "my-app", "infer clone folder from https url");
        test(LaunchCommand.InferCloneFolderName("https://github.com/org/my-app/?ref=main") == "my-app", "infer clone folder ignoring query string");
        test(LaunchCommand.InferCloneFolderName("git@github.com:team/beauty-git.git") == "beauty-git", "infer clone folder from scp ssh url");
        test(LaunchCommand.InferCloneFolderName(@"D:\Repos\demo\") == "demo", "infer clone folder from local path");
        test(LaunchCommand.InferCloneFolderName("") == null && LaunchCommand.InferCloneFolderName("..") == null, "reject invalid inferred clone folder");

        var wire = new LaunchCommand(LaunchAction.Clone, repoDir).Serialize().Split('\n');
        var roundTrip = LaunchCommand.Deserialize(wire[0], wire[1]);
        test(roundTrip == new LaunchCommand(LaunchAction.Clone, repoDir), "launch command wire serialize and deserialize");

        var activateWire = LaunchCommand.ActivateOnly.Serialize().Split('\n');
        test(LaunchCommand.Deserialize(activateWire[0], activateWire[1]) == LaunchCommand.ActivateOnly, "activate-only command wire round trip");

        var pipeA = LaunchCommand.PipeNameFor(Path.Combine(dir.FullName, "A", "settings.json"));
        var pipeA2 = LaunchCommand.PipeNameFor(Path.Combine(dir.FullName, "a", "SETTINGS.JSON"));
        var pipeB = LaunchCommand.PipeNameFor(Path.Combine(dir.FullName, "B", "settings.json"));
        test(pipeA == pipeA2 && pipeA != pipeB && pipeA.StartsWith("BeautyGit.Instance.", StringComparison.Ordinal), "pipe name isolates distinct settings paths");

        var mutexA = LaunchCommand.MutexNameFor(Path.Combine(dir.FullName, "A", "settings.json"));
        var mutexA2 = LaunchCommand.MutexNameFor(Path.Combine(dir.FullName, "a", "SETTINGS.JSON"));
        var mutexB = LaunchCommand.MutexNameFor(Path.Combine(dir.FullName, "B", "settings.json"));
        test(
            mutexA == mutexA2 && mutexA != mutexB && mutexA.StartsWith(OperatingSystem.IsWindows() ? @"Local\BeautyGit.Mutex." : "BeautyGit.Mutex.", StringComparison.Ordinal),
            "mutex name isolates distinct settings paths"
        );

        var prefs = new Preferences();
        test(prefs.ExplorerMenu == new ExplorerMenuPreferences(false, true, true, true), "explorer menu defaults disabled with submenu and two actions");
        var draft = prefs.SettingsDraft();
        draft.ExplorerMenu = new(true, false, true, false);
        test(!prefs.ExplorerMenu.Enabled, "draft explorer menu changes stay isolated");

        var prefsPath = Path.Combine(dir.FullName, "explorer-prefs.json");
        prefs.SaveSettings(draft, TabSession.Empty, prefsPath);
        var loaded = Preferences.Load(prefsPath);
        test(loaded.ExplorerMenu == new ExplorerMenuPreferences(true, false, true, false), "explorer menu persists across save and load");

        var emptyActions = new ExplorerMenuPreferences(true, true, false, false).Normalize();
        test(!emptyActions.Enabled && !emptyActions.Active, "enabling with zero actions normalizes to disabled");

        if (!OperatingSystem.IsWindows())
            return;

        var testRoot = $@"Software\BeautyGit.Tests\ExplorerMenu-{Guid.NewGuid():N}";
        var exeA = Path.Combine(dir.FullName, "v1", "BeautyGit.exe");
        var exeB = Path.Combine(dir.FullName, "v2", "BeautyGit.exe");
        try
        {
            test(ExplorerContextMenu.Inspect(exeA, testRoot).State == ExplorerMenuState.Disabled, "clean HKCU root reports disabled");

            ExplorerContextMenu.Apply(new(true, true, true, true), exeA, testRoot);
            var subStatus = ExplorerContextMenu.Inspect(exeA, testRoot);
            test(
                subStatus is { State: ExplorerMenuState.Active, RegisteredSubmenu: true, RegisteredOpen: true, RegisteredClone: true }
                    && Projects.Paths.Equals(subStatus.RegisteredExecutable, exeA),
                "apply cascading submenu registers both actions under BeautyGit"
            );

            var submenu = $@"{testRoot}\Directory\shell\BeautyGit\shell\02_Clone";
            string stateId;
            using (var key = Registry.CurrentUser.OpenSubKey($@"{testRoot}\Directory\shell\BeautyGit\shell\01_Open")!)
            {
                stateId = (string)key.GetValue("CommandStateHandler")!;
                using var server = Registry.CurrentUser.OpenSubKey($@"{testRoot}\CLSID\{stateId}\InprocServer32");
                test(
                    key.GetValue("MUIVerb") as string == "使用 BeautyGit 打开" && File.Exists(server?.GetValue(null) as string),
                    "open submenu uses installed Git directory check"
                );
            }
            using (var key = Registry.CurrentUser.OpenSubKey(submenu, true)!)
            {
                test(key.GetValue("CommandStateHandler") == null, "clone remains available in ordinary folders");
                test(key.GetValue("MUIVerb") as string == "使用 BeautyGit 克隆", "clone submenu uses the branded caption");
                key.SetValue("MUIVerb", "在此克隆仓库");
                ExplorerContextMenu.UpgradeCommands(exeB, testRoot);
                test(key.GetValue("MUIVerb") as string == "在此克隆仓库", "leave another installation's menu untouched");
                ExplorerContextMenu.UpgradeCommands(exeA, testRoot);
                test(key.GetValue("MUIVerb") as string == "使用 BeautyGit 克隆", "upgrade existing clone submenu caption");
            }

            ExplorerContextMenu.Apply(new(true, false, true, true), exeA, testRoot);
            var flatStatus = ExplorerContextMenu.Inspect(exeA, testRoot);
            test(
                flatStatus is { State: ExplorerMenuState.Active, RegisteredSubmenu: false, RegisteredOpen: true, RegisteredClone: true },
                "switching to flat removes submenu and registers top-level items"
            );

            using (var key = Registry.CurrentUser.OpenSubKey($@"{testRoot}\Directory\Background\shell\BeautyGitClone", true)!)
            {
                test(key.GetValue(null) as string == "使用 BeautyGit 克隆", "flat clone menu uses the branded caption");
                key.SetValue(null, "在此克隆仓库");
                key.SetValue("MUIVerb", "在此克隆仓库");
                ExplorerContextMenu.UpgradeCommands(exeA, testRoot);
                test(key.GetValue(null) as string == "使用 BeautyGit 克隆" && key.GetValue("MUIVerb") as string == "使用 BeautyGit 克隆", "upgrade both flat menu caption values");
            }

            ExplorerContextMenu.Apply(new(true, true, true, false), exeA, testRoot);
            foreach (var context in new[] { "Directory", @"Directory\Background" })
            {
                using var key = Registry.CurrentUser.OpenSubKey($@"{testRoot}\{context}\shell\BeautyGitOpen", true)!;
                test(key.GetValue(null) as string == "使用 BeautyGit 打开" && key.GetValue("CommandStateHandler") as string == stateId, "flat open checks Git root on " + context);
                key.SetValue(null, "用 BeautyGit 打开");
                key.SetValue("MUIVerb", "用 BeautyGit 打开");
                key.DeleteValue("CommandStateHandler");
                ExplorerContextMenu.UpgradeCommands(exeB, testRoot);
                test(key.GetValue("CommandStateHandler") == null, "do not take over a different installation");
                ExplorerContextMenu.UpgradeCommands(exeA, testRoot);
                test(
                    key.GetValue(null) as string == "使用 BeautyGit 打开"
                        && key.GetValue("MUIVerb") as string == "使用 BeautyGit 打开"
                        && key.GetValue("CommandStateHandler") as string == stateId,
                    "upgrade legacy open-only registration on " + context
                );
            }
            var singleStatus = ExplorerContextMenu.Inspect(exeA, testRoot);
            test(
                singleStatus is { State: ExplorerMenuState.Active, RegisteredSubmenu: false, RegisteredOpen: true, RegisteredClone: false },
                "single selected action automatically writes flat entry without submenu"
            );

            var staleStatus = ExplorerContextMenu.Inspect(exeB, testRoot);
            test(
                staleStatus.State == ExplorerMenuState.Outdated && Projects.Paths.Equals(staleStatus.RegisteredExecutable, exeA),
                "different executable path reports outdated status with previous path"
            );

            ExplorerContextMenu.Apply(new(false, true, true, true), exeB, testRoot);
            test(Registry.CurrentUser.OpenSubKey($@"{testRoot}\CLSID\{stateId}") == null, "disable unregisters the open state provider");
            test(ExplorerContextMenu.Inspect(exeB, testRoot).State == ExplorerMenuState.Disabled, "disabling removes all managed registry keys");
        }
        finally
        {
            ExplorerContextMenu.DeleteRootForTests(testRoot);
        }
    }
}
