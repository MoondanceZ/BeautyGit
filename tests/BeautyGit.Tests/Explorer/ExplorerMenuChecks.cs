using System.Runtime.InteropServices;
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
            string openStateDllPath;
            using (var key = Registry.CurrentUser.OpenSubKey($@"{testRoot}\Directory\shell\BeautyGit\shell\01_Open")!)
            {
                stateId = (string)key.GetValue("CommandStateHandler")!;
                using var server = Registry.CurrentUser.OpenSubKey($@"{testRoot}\CLSID\{stateId}\InprocServer32");
                openStateDllPath = server?.GetValue(null) as string ?? "";
                test(key.GetValue("MUIVerb") as string == "使用 BeautyGit 打开" && File.Exists(openStateDllPath), "open submenu uses installed Git directory check");
            }
            VerifyOpenStateHandler(dir, openStateDllPath, test);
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

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void VerifyOpenStateHandler(DirectoryInfo dir, string dllPath, Action<bool, string> test)
    {
        var probeRoot = Directory.CreateDirectory(Path.Combine(dir.FullName, "open-state-probe")).FullName;
        var plainDir = Directory.CreateDirectory(Path.Combine(probeRoot, "plain", "nested")).FullName;

        var repoRoot = Directory.CreateDirectory(Path.Combine(probeRoot, "repo")).FullName;
        var gitDir = Directory.CreateDirectory(Path.Combine(repoRoot, ".git")).FullName;
        File.WriteAllText(Path.Combine(gitDir, "HEAD"), "ref: refs/heads/main\n");
        var gitObjects = Directory.CreateDirectory(Path.Combine(gitDir, "objects")).FullName;
        var repoSub = Directory.CreateDirectory(Path.Combine(repoRoot, "src", "Features", "Explorer")).FullName;

        var wtRoot = Directory.CreateDirectory(Path.Combine(probeRoot, "worktree")).FullName;
        File.WriteAllText(Path.Combine(wtRoot, ".git"), "gitdir: ../repo/.git/worktrees/wt\n");
        var wtSub = Directory.CreateDirectory(Path.Combine(wtRoot, "packages", "ui")).FullName;

        var fakeRoot = Directory.CreateDirectory(Path.Combine(probeRoot, "fake-gitfile")).FullName;
        File.WriteAllText(Path.Combine(fakeRoot, ".git"), "not a valid gitdir pointer\n");
        var fakeSub = Directory.CreateDirectory(Path.Combine(fakeRoot, "child")).FullName;

        // C# FindGitCheckoutRoot parity checks
        test(Projects.Paths.Equals(ExplorerContextMenu.FindGitCheckoutRoot(repoRoot) ?? "", repoRoot), "FindGitCheckoutRoot matches repo root");
        test(Projects.Paths.Equals(ExplorerContextMenu.FindGitCheckoutRoot(repoSub) ?? "", repoRoot), "FindGitCheckoutRoot resolves repo root from nested subdirectory");
        test(Projects.Paths.Equals(ExplorerContextMenu.FindGitCheckoutRoot(wtSub) ?? "", wtRoot), "FindGitCheckoutRoot resolves linked worktree root from subdirectory");
        test(ExplorerContextMenu.FindGitCheckoutRoot(gitDir) == null && ExplorerContextMenu.FindGitCheckoutRoot(gitObjects) == null, "FindGitCheckoutRoot ignores .git internals");
        test(
            ExplorerContextMenu.FindGitCheckoutRoot(plainDir) == null && ExplorerContextMenu.FindGitCheckoutRoot(fakeSub) == null,
            "FindGitCheckoutRoot rejects plain and malformed .git folders"
        );

        // Native COM BeautyGit.OpenState.dll checks via IExplorerCommandState.GetState
        const uint ecsEnabled = 0;
        const uint ecsHidden = 2;
        var lib = NativeLibrary.Load(dllPath);
        var getClassObject = Marshal.GetDelegateForFunctionPointer<DllGetClassObjectDelegate>(NativeLibrary.GetExport(lib, "DllGetClassObject"));
        var clsid = new Guid("BC8F5F5C-B971-4A09-95EE-6E67336DC423");
        var iidClassFactory = new Guid("00000001-0000-0000-C000-000000000046");
        var iidCommandState = new Guid("BDDACB60-7657-47AE-8445-D23E1ACF82AE");
        var hr = getClassObject(in clsid, in iidClassFactory, out var factoryPtr);
        test(hr == 0 && factoryPtr != 0, "load BeautyGit.OpenState.dll class factory");
        var factory = (IClassFactory)Marshal.GetObjectForIUnknown(factoryPtr);
        Marshal.Release(factoryPtr);
        hr = factory.CreateInstance(0, in iidCommandState, out var statePtr);
        test(hr == 0 && statePtr != 0, "instantiate native IExplorerCommandState");
        var commandState = (IExplorerCommandState)Marshal.GetObjectForIUnknown(statePtr);
        Marshal.Release(statePtr);

        uint QueryFolderState(string folderPath)
        {
            var iidShellItem = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            var iidShellItemArray = new Guid("B63EA76D-1F85-456F-A19C-48159EFA858B");
            var itemHr = SHCreateItemFromParsingName(folderPath, 0, in iidShellItem, out var itemPtr);
            if (itemHr != 0 || itemPtr == 0)
                throw new COMException("SHCreateItemFromParsingName failed", itemHr);
            try
            {
                var arrHr = SHCreateShellItemArrayFromShellItem(itemPtr, in iidShellItemArray, out var arrPtr);
                if (arrHr != 0 || arrPtr == 0)
                    throw new COMException("SHCreateShellItemArrayFromShellItem failed", arrHr);
                try
                {
                    var stateHr = commandState.GetState(arrPtr, 1, out var cmdState);
                    if (stateHr != 0)
                        throw new COMException("IExplorerCommandState.GetState failed", stateHr);
                    return cmdState;
                }
                finally
                {
                    Marshal.Release(arrPtr);
                }
            }
            finally
            {
                Marshal.Release(itemPtr);
            }
        }

        try
        {
            test(QueryFolderState(repoRoot) == ecsEnabled, "OpenState enables Open verb at Git repo root");
            test(QueryFolderState(repoSub) == ecsEnabled, "OpenState enables Open verb inside nested Git repo subdirectory");
            test(QueryFolderState(wtRoot) == ecsEnabled && QueryFolderState(wtSub) == ecsEnabled, "OpenState enables Open verb at linked worktree root and subdirectory");
            test(QueryFolderState(gitDir) == ecsHidden && QueryFolderState(gitObjects) == ecsHidden, "OpenState hides Open verb inside .git metadata folders");
            test(QueryFolderState(plainDir) == ecsHidden, "OpenState hides Open verb in plain non-Git directory");
            test(QueryFolderState(fakeRoot) == ecsHidden && QueryFolderState(fakeSub) == ecsHidden, "OpenState hides Open verb for malformed .git file and its subdirectory");
        }
        finally
        {
            Marshal.FinalReleaseComObject(commandState);
            Marshal.FinalReleaseComObject(factory);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int DllGetClassObjectDelegate(in Guid clsid, in Guid iid, out nint result);

    [ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClassFactory
    {
        [PreserveSig]
        int CreateInstance(nint outer, in Guid riid, out nint instance);

        [PreserveSig]
        int LockServer([MarshalAs(UnmanagedType.Bool)] bool fLock);
    }

    [ComImport, Guid("BDDACB60-7657-47AE-8445-D23E1ACF82AE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IExplorerCommandState
    {
        [PreserveSig]
        int GetState(nint psiItemArray, int fOkToBeSlow, out uint pCmdState);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHCreateItemFromParsingName(string pszPath, nint pbc, in Guid riid, out nint ppv);

    [DllImport("shell32.dll", PreserveSig = true)]
    static extern int SHCreateShellItemArrayFromShellItem(nint psi, in Guid riid, out nint ppv);
}
