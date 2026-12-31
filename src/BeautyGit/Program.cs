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
        UpdateInstaller.CleanupPrevious();
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_SETTINGS") == null)
            Environment.SetEnvironmentVariable("BEAUTYGIT_SETTINGS", Path.Combine(Path.GetDirectoryName(Preferences.DataPath)!, "arc-preview.json"));
        AwA.Arc.ArcEditorControls.Register();
        var launch = LaunchCommand.Parse(args);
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
                    w.Title = "BeautyGit · Arc Editor 验证版";
                    w.Icon = icon;
                    w.Size = new Size(1440, 900);
                    w.MinWidth = 1080;
                    w.MinHeight = 660;
                    w.Decorations = WindowDecorations.ExtendClientArea;
                });
        }
    }
}
