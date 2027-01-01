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
        var failed = false;
        string? error = null;
        try
        {
            settings = Preferences.Load(SettingsPath);
        }
        catch (Exception ex)
        {
            settings = new();
            failed = true;
            error = Strings.CannotReadSettingsSavingPaused + ex.Message;
        }
        UiLocale.Use(settings.UiLanguage);
        try
        {
            GitInstallation.Use(settings.GitPath);
        }
        catch (ArgumentException)
        {
            error = Strings.ConfiguredGitUnavailableUsingSystemPATHCheck;
        }
        return new(settings, failed, error);
    }
}
