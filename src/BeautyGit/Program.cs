global using AwAUI;
global using AwAUI.Platform;
global using AwAUI.Svg;
global using AwAUI.UI;
global using BeautyGit.Core;
global using L = AwAUI.Icons.Lucide.LucideIcons;
using AwAUI.Desktop;

namespace BeautyGit;

internal static class Program
{
    internal static string? StartPath;
    internal static LaunchCommand? PendingLaunchCommand;

    static Size InitialSize(Size normal, Size compact)
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_EXPLORER_COMPACT") == "1")
            return compact;
#endif
        return normal;
    }

    static AwAUI.Graphics.Bitmap LoadWindowIcon()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("BeautyGit.ico")!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return AwAUI.Imaging.IcoCodec.Decode(bytes);
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--apply-update", ..])
            return UpdateInstaller.Apply(args);
        var launch = LaunchCommand.Parse(args);
        // Explorer clones have their own lifetime, even when a workspace is already open.
        if (launch is { Action: LaunchAction.Clone })
        {
            StartPath = launch.Path;
            StartupProfile.Begin();
            using var icon = LoadWindowIcon();
            return AwAppBuilder
                .Create()
                .Run<MainPage.CloneWindow>([], w =>
                {
                    w.Title = Strings.CloneRepositoryBeautyGit;
                    w.Icon = icon;
                    w.Size = InitialSize(new Size(600, 338), new Size(480, 326));
                    w.MinWidth = 480;
                    w.MinHeight = 326;
                });
        }
        UpdateInstaller.CleanupPrevious();
        AwA.Arc.ArcEditorControls.Register();
        var settingsPath = StartupProfile.SettingsPath;
        if (!SingleInstance.TryAcquireLock(settingsPath, out var instanceLock))
        {
            SingleInstance.TryForwardWithRetry(settingsPath, launch ?? LaunchCommand.ActivateOnly);
            return 0;
        }
        using (instanceLock)
        {
            if (launch is { Action: LaunchAction.Open } open && MainPage.HasGitAncestor(open.Path))
                StartPath = open.Path;
            else
                PendingLaunchCommand = launch;
            StartupProfile.Begin();
            using var icon = LoadWindowIcon();
            return AwAppBuilder
                .Create()
                .Run<MainPage>([], w =>
                {
                    w.Title = "BeautyGit";
                    w.Icon = icon;
                    w.Size = InitialSize(new Size(1440, 900), new Size(1080, 660));
                    w.MinWidth = 1080;
                    w.MinHeight = 660;
                    w.Decorations = WindowDecorations.ExtendClientArea;
                });
        }
    }
}
