#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckLanguages(
        Func<string, Element> find,
        Func<string, Task> tap,
        Func<PhysicalKey, KeyModifiers, Task> key,
        Action<bool, string> check,
        Func<string, Task> capture,
        Func<string, int, Task> click
    )
    {
        Preferences Disk() => Preferences.Load(SettingsPath);
        Task Press(PhysicalKey code) => key(code, KeyModifiers.None);
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_THEMES") == "language-restart")
        {
            await capture("restored");
            check(
                UiLocale.Current == UiLocale.Traditional && prefs.UiLanguage == UiLocale.Traditional && Strings.Preferences == "偏好設定",
                "Restored Traditional Chinese on restart"
            );
            Settings();
            await Task.Delay(350);
            await tap("uiLanguage");
            await tap("uiLanguage0");
            await click("savePrefs", 0);
            check(
                Disk().UiLanguage == UiLocale.SystemDefault && UiLocale.Current == UiLocale.Resolve(null, System.Globalization.CultureInfo.CurrentUICulture.Name),
                "Restore system default"
            );
            return;
        }
        var before = UiLocale.Current;
        var branch = data!.Branch;
        var aiLanguage = prefs.Language;
        Settings();
        await capture("initial");
        check(InPreferences, "Opened settings");
        await tap("uiLanguage");
        await capture("languages");
        check(dropdown == Dropdown.UiLanguage && find("uiLanguage3").BoundingRect.Bottom < HostWindow!.ClientSize.Height, "All options fit inside window");
        await Press(PhysicalKey.Escape);
        check(InPreferences && dropdown == Dropdown.None && UiLocale.Current == before, "Escape dismisses only language picker");
        await tap("uiLanguage");
        await tap("uiLanguage1");
        await capture("english");
        check(
            find("prefTitle").TextContent == "Appearance" && Disk().UiLanguage == UiLocale.SystemDefault && UiLocale.Current == UiLocale.English,
            "Preview English without saving"
        );
        await tap("cancelPrefs");
        await capture("discard");
        await tap("discardPrefs");
        check(!InPreferences && UiLocale.Current == before && Disk().UiLanguage == UiLocale.SystemDefault, "Cancel restores original language");
        Settings();
        await Task.Delay(350);
        find("uiLanguage").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
        await Press(PhysicalKey.ArrowDown);
        await Press(PhysicalKey.Enter);
        check(UiLocale.Current == UiLocale.English, "Keyboard selection of English");
        await key(PhysicalKey.KeyS, KeyModifiers.Control);
        check(Disk().UiLanguage == UiLocale.English && prefs.Language == aiLanguage, "Keyboard save preserves AI language");
        foreach (var id in new[] { 1, 4, 2, 6, 7 })
        {
            await click("prefsTab" + id, 0);
            await capture("section-" + id);
        }
        await click("cancelPrefs", 0);
        if (toast != null)
            await click("closeToast", 0);
        await tap("word");
        await capture("home-en");
        check(home && UiLocale.Current == UiLocale.English, "English repository center");
        await click("repoTab", 0);
        await capture("history-en");
        check(data.Branch == branch && !home && !InPreferences, "Preserved repository selection");
        var point = find("localBranch").BoundingRect.Center;
        foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
            Root!.Input.DispatchPointer(
                new RawPointerEvent(
                    type,
                    PointerType.Mouse,
                    1,
                    point,
                    PointerButtons.Right,
                    type == RawPointerEventType.Down ? PointerButtons.Right : PointerButtons.None,
                    KeyModifiers.None,
                    TimeSpan.FromMilliseconds(Environment.TickCount64),
                    0,
                    0,
                    0,
                    false
                )
            );
        await capture("menu-en");
        check(MenuVisible, "Open branch context menu in English");
        await Press(PhysicalKey.Escape);
        await click("nav", 1);
        await capture("work-en");
        check(page == "work", "English workspace");
        var changes = data.Changes;
        await click("groupDiscard", 0);
        await capture("discard-en");
        check(dialog != null && find("applyDialog").HasClass("destructive") && title == Strings.DiscardAllUnstagedChanges, "Localized discard keeps destructive action styling");
        await Press(PhysicalKey.Escape);
        check(dialog == null && data.Changes.SequenceEqual(changes), "Escape cancels discard without changing files");
        Settings();
        await Task.Delay(350);
        await tap("uiLanguage");
        await tap("uiLanguage2");
        check(UiLocale.Current == UiLocale.Simplified && find("prefTitle").TextContent == Strings.Appearance, "Preview Simplified Chinese");
        await tap("uiLanguage");
        await tap("uiLanguage3");
        await tap("themeCard3");
        await click("savePrefs", 0);
        await capture("traditional");
        check(
            Disk().UiLanguage == UiLocale.Traditional && find("prefTitle").TextContent == Strings.Appearance && prefs.Language == aiLanguage,
            "Save Traditional Chinese and pure black"
        );
        await click("cancelPrefs", 0);
        await capture("work-hant");
        await click("nav", 0);
        await capture("history-hant");
        check(UiLocale.Current == UiLocale.Traditional && data.Branch == branch, "Switch language without losing the active branch");
    }
}
#endif
