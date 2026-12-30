using BeautyGit.Core;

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

            ExplorerContextMenu.Apply(new(true, false, true, true), exeA, testRoot);
            var flatStatus = ExplorerContextMenu.Inspect(exeA, testRoot);
            test(
                flatStatus is { State: ExplorerMenuState.Active, RegisteredSubmenu: false, RegisteredOpen: true, RegisteredClone: true },
                "switching to flat removes submenu and registers top-level items"
            );

            ExplorerContextMenu.Apply(new(true, true, true, false), exeA, testRoot);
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
            test(ExplorerContextMenu.Inspect(exeB, testRoot).State == ExplorerMenuState.Disabled, "disabling removes all managed registry keys");
        }
        finally
        {
            ExplorerContextMenu.DeleteRootForTests(testRoot);
        }
    }
}
