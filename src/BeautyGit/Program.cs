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
        StartPath = args.FirstOrDefault(Directory.Exists);
        StartupProfile.Begin();
        using var icon = LoadWindowIcon();
        return AwAppBuilder
            .Create()
            .Run<MainPage>([], w =>
            {
                w.Title = "BeautyGit";
                w.Icon = icon;
                w.Size = new Size(1440, 900);
                w.MinWidth = 1080;
                w.MinHeight = 660;
                w.Decorations = WindowDecorations.None;
            });
    }
}
