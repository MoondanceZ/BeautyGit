using System.Globalization;
using BeautyGit.Core;

static class LanguageChecks
{
    public static void Run(DirectoryInfo directory, Action<bool, string> check)
    {
        var path = Path.Combine(directory.FullName, "language.json");
        var previous = CultureInfo.CurrentUICulture;
        var mode = UiLocale.Current;
        try
        {
            foreach (var name in new[] { "zh", "zh-CN", "zh-SG", "zh-Hans-TW", "zh_CHS" })
                check(UiLocale.Resolve(null, name) == UiLocale.Simplified, "Simplified Chinese system " + name);
            foreach (var name in new[] { "zh-TW", "zh-HK", "zh-MO", "zh-Hant-CN", "zh_CHT", "ZH-hant" })
                check(UiLocale.Resolve(UiLocale.SystemDefault, name) == UiLocale.Traditional, "Traditional Chinese system " + name);
            foreach (var name in new string?[] { null, "", "fr-FR", "en-GB", "ja-JP", "zhx-Hant" })
                check(UiLocale.Resolve(UiLocale.SystemDefault, name) == UiLocale.English, "English fallback " + name);
            File.WriteAllText(path, "{}");
            var prefs = Preferences.Load(path);
            check(prefs.UiLanguage == UiLocale.SystemDefault, "Legacy preferences follow system UI culture");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-HK");
            UiLocale.Use(prefs.UiLanguage);
            check(Strings.Preferences == "偏好設定" && ExplorerContextMenu.OpenLabel == "使用 BeautyGit 開啟", "System UI language in shell and settings");
            var draft = prefs.SettingsDraft();
            draft.UiLanguage = UiLocale.English;
            var prompt = draft.Templates[0].Prompt;
            var aiLanguage = draft.Language;
            UiLocale.Use(draft.UiLanguage);
            check(
                Strings.Preferences == "Preferences" && Strings.MinAgo(17).Contains("17") && Strings.CompareWithTarget("功能/試驗") == "Compare with 功能/試驗",
                "Explicit override and user data in formatted strings"
            );
            check(
                draft.Templates[0].DisplayName == "Conventional Commits" && (draft.Templates[0] with { Name = "我的模板" }).DisplayName == "我的模板",
                "Translate only built-in template labels"
            );
            check(prefs.UiLanguage == UiLocale.SystemDefault && Preferences.Load(path).UiLanguage == prefs.UiLanguage, "Language preview does not save settings");
            draft.UiLanguage = UiLocale.Traditional;
            prefs.SaveSettings(draft, TabSession.Empty, path);
            var saved = Preferences.Load(path);
            check(
                saved.UiLanguage == UiLocale.Traditional && saved.Language == aiLanguage && saved.Templates[0].Prompt == prompt,
                "Persist UI language independently of AI language and templates"
            );
            saved.UiLanguage = "unsupported";
            UiLocale.Use(saved.UiLanguage);
            check(UiLocale.Current == UiLocale.English, "Invalid preference falls back to English");
            UiLocale.Use(UiLocale.Simplified);
            check(Strings.Preferences == "偏好设置" && Strings.MinAgo(5) == "5 分钟前", "Switch back to Simplified Chinese");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            UiLocale.Use(mode);
        }
    }
}
