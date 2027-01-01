using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BeautyGit;

public sealed partial class MainPage
{
    SingleInstance? singleInstance;

    internal static string CurrentExecutablePath =>
        Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_EXE") ?? Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "BeautyGit.exe");

    void StartSingleInstance()
    {
        if (singleInstance != null)
            return;
        singleInstance = SingleInstance.Start(SettingsPath, ReceiveLaunchCommand);
        if (prefs.ExplorerMenu.Active)
        {
            try
            {
                ExplorerContextMenu.UpgradeCommands(CurrentExecutablePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                NotifyError(ex.Message);
            }
        }
    }

    void StopSingleInstance()
    {
        singleInstance?.Dispose();
        singleInstance = null;
    }

    void ReceiveLaunchCommand(LaunchCommand command)
    {
        if (!IsMounted || lifetime.IsCancellationRequested)
            return;
        HostWindow?.Host?.Dispatcher?.Post(() =>
        {
            if (IsMounted && !lifetime.IsCancellationRequested)
                HandleLaunchCommand(command);
        });
    }

    void ActivateMainWindow()
    {
        if (HostWindow is not { } window)
            return;
        var hwnd = window.TryGetPlatformHandle()?.Handle ?? 0;
        if (hwnd == 0)
            hwnd = Process.GetCurrentProcess().MainWindowHandle;
        if (OperatingSystem.IsWindows() && hwnd != 0 && IsIconic(hwnd))
            ShowWindow(hwnd, SwRestore);
        else if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.BringToFront();
        window.Activate();
        if (OperatingSystem.IsWindows() && hwnd != 0)
            SetForegroundWindow(hwnd);
    }

    internal static bool HasGitAncestor(string path)
    {
        if (!Directory.Exists(path))
            return false;
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
        {
            var marker = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(marker) || File.Exists(marker))
                return true;
        }
        return false;
    }

    void HandleLaunchCommand(LaunchCommand command)
    {
        ActivateMainWindow();
        if (command.Action == LaunchAction.Activate)
            return;
        if (dialog != null)
            Dismiss();
        if (command.Action == LaunchAction.Clone)
        {
            LocationDialog(true, command.Path);
            return;
        }
        OpenFromShell(command.Path);
    }

    void OpenFromShell(string path)
    {
        if (!Directory.Exists(path))
        {
            NotifyError(Strings.ShellActionsFolderNotFound + path);
            return;
        }
        if (HasGitAncestor(path))
        {
            RunTabRead(token => Open(path, token: token));
            return;
        }
        NotGitRepositoryDialog(path);
    }

    void NotGitRepositoryDialog(string path)
    {
        Show(Strings.NotAGitRepository, () =>
            Box(
                "column form shellGuide",
                Box("line identityPreview", Icon(L.Folder, 15, "muted"), T(path, "small medium wrap grow")),
                T(Strings.NoGitRepositoryFoundHereOrIn, "small muted wrap"),
                Box(
                    "line shellGuideActions",
                    Btn(
                        Strings.ScanSubfolders,
                        () =>
                        {
                            Dismiss();
                            Run(Strings.FindingGitRepositories, () => ImportFolder(path));
                        },
                        L.FolderPlus,
                        "primary shellScanFolder"
                    ),
                    Btn(Strings.CloneHere, () => LocationDialog(true, path), L.Download, "outline shellCloneHere"),
                    Btn(Strings.CreateHere, () => LocationDialog(false, path), L.Plus, "outline shellInitHere")
                )
            )
        );
    }

    const int SwRestore = 9;

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetForegroundWindow(nint hWnd);
}
