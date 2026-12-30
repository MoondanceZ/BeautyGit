namespace BeautyGit;

// Filesystem and JSON work can overlap icon decoding and native window creation.
// No UI types or synchronization context are needed to read this profile.
internal sealed record StartupProfile(Preferences Settings, bool Failed, string? Error)
{
    static Task<StartupProfile>? pending;
    internal static string SettingsPath => Environment.GetEnvironmentVariable("BEAUTYGIT_SETTINGS") ?? Preferences.DataPath;

    internal static void Begin() => pending = Task.Run(Load);

    internal static StartupProfile Take() => Interlocked.Exchange(ref pending, null)?.GetAwaiter().GetResult() ?? Load();

    static StartupProfile Load()
    {
        Preferences settings;
        bool failed = false;
        string? error = null;
        try
        {
            settings = Preferences.Load(SettingsPath);
        }
        catch (Exception ex)
        {
            settings = new();
            failed = true;
            error = "设置读取失败，已暂停写入。" + ex.Message;
        }
        try
        {
            GitInstallation.Use(settings.GitPath);
        }
        catch (ArgumentException)
        {
            error = "指定的 Git 不可用，暂用系统 PATH。请在偏好设置中检查 Git 路径。";
        }
        return new(settings, failed, error);
    }
}
