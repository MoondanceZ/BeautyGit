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
        string Example() => find("commitExampleMessage").TextContent;
        string Prompt() => Root!.FocusManager.GetTabOrder(find("promptEditor")).OfType<InputElement>().Single().Value;
        async Task ScrollTemplates(bool bottom)
        {
            var panel = find("aiCommitPage");
            var scroll = panel.ScrollController ?? panel.GetScrollContainer();
            scroll?.JumpTo(0, bottom ? scroll.MaxOffset.Y : 0);
            await Task.Delay(140);
        }
        Task Press(PhysicalKey code) => key(code, KeyModifiers.None);
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_THEMES") == "language-restart")
        {
            await capture("restored");
            check(
                UiLocale.Current == UiLocale.Traditional && prefs.UiLanguage == UiLocale.Traditional && Strings.Preferences == "偏好設定",
                "Restored Traditional Chinese on restart"
            );
            check(!prefs.FollowUiLanguage && prefs.CommitLanguage == "English", "Restored fixed AI language on restart");
            Settings();
            await Task.Delay(350);
            await click("prefsTab2", 0);
            check(Prompt() == Strings.PromptConventional, "Pinned output leaves the template in Traditional Chinese");
            check(Example().Contains("raise the result limit") && find("commitExampleLabel").TextContent == "提交範例", "English example in Traditional Chinese UI");
            await tap("commitLanguage");
            await tap("commitLanguageAuto");
            await click("prefsTab0", 0);
            await tap("uiLanguage");
            await tap("uiLanguage0");
            await click("savePrefs", 0);
            check(
                Disk().UiLanguage == UiLocale.SystemDefault
                    && Disk().FollowUiLanguage
                    && UiLocale.Current == UiLocale.Resolve(null, System.Globalization.CultureInfo.CurrentUICulture.Name),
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
            if (id != 2)
                continue;
            check(Prompt() == Strings.PromptConventional && find("commitLanguage").TextContent.Contains("English"), "English default prompt and automatic output");
            await tap("commitLanguage");
            await capture("ai-languages");
            check(dropdown == Dropdown.CommitLanguage && find("commitLanguageCustom").BoundingRect.Bottom < HostWindow!.ClientSize.Height, "AI language choices fit");
            await Press(PhysicalKey.Escape);
            check(InPreferences && dropdown == Dropdown.None && prefs.FollowUiLanguage, "Escape cancels AI language selection");
            await tap("commitLanguage");
            await tap("commitLanguageCustom");
            check(Root!.FocusManager.FocusedElement is InputElement, "Focus the custom AI output language");
            Root.Input.DispatchTextInput("日本語");
            await Task.Delay(150);
            await ScrollTemplates(true);
            await click("templateSelect", 0);
            await click("choice", 1);
            check(Prompt() == Strings.PromptSingleLine, "Select localized single-line preset");
            check(Example() == Strings.ExampleSingleLineCommit && find("exampleLanguage").TextContent == "English", "Custom language has a labeled fallback example");
            await click("promptPreview", 0);
            await capture("ai-custom");
            check(find("promptDisplay").TextContent.Contains("in 日本語") && Disk().FollowUiLanguage, "Custom language preview leaves disk untouched");
            await ScrollTemplates(false);
            await tap("commitLanguage");
            await tap("commitLanguageAuto");
            check(find("commitLanguage").TextContent.Contains("English") && Prompt() == Strings.PromptSingleLine, "Automatic language restores the prompt editor");
            await ScrollTemplates(true);
            await click("promptPreview", 0);
            await capture("ai-auto");
            check(find("promptDisplay").TextContent.Contains("in English"), "Returning to automatic refreshes preview");
            await click("promptPreview", 0);
            await click("copyTemplate", 0);
            check(Prompt() == Strings.PromptSingleLine, "Copy uses current translation");
            check(Example() == Strings.ExampleGenericCommit && find("commitExampleLabel").TextContent == Strings.GenericCommitExample, "Custom copy has a generic example");
            await click("removeTemplate", 0);
            check(Prompt() == Strings.PromptConventional, "Removing a copy returns to the localized default");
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
        await click("prefsTab2", 0);
        check(Prompt() == Strings.PromptConventional && find("commitLanguage").TextContent.Contains("简体中文"), "Simplified Chinese AI preview");
        await click("prefsTab0", 0);
        await tap("uiLanguage");
        await tap("uiLanguage3");
        await tap("themeCard3");
        await click("savePrefs", 0);
        await capture("traditional");
        check(
            Disk().UiLanguage == UiLocale.Traditional && find("prefTitle").TextContent == Strings.Appearance && prefs.Language == aiLanguage,
            "Save Traditional Chinese and pure black"
        );
        await click("prefsTab2", 0);
        check(Prompt() == Strings.PromptConventional && Disk().CommitLanguage == "繁體中文", "Traditional Chinese preset and output");
        check(Example() == Strings.ExampleConventionalCommit && Example().Contains("搜尋"), "Example follows interface language");
        await ScrollTemplates(true);
        await capture("ai-hant");
        await ScrollTemplates(false);
        find("commitLanguage").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
        await Press(PhysicalKey.ArrowDown);
        await Press(PhysicalKey.Enter);
        await key(PhysicalKey.KeyS, KeyModifiers.Control);
        check(!Disk().FollowUiLanguage && Disk().CommitLanguage == "English" && prefs.UiLanguage == UiLocale.Traditional, "Keyboard pins English independently of UI");
        await click("cancelPrefs", 0);
        await capture("work-hant");
        await click("nav", 0);
        await capture("history-hant");
        check(UiLocale.Current == UiLocale.Traditional && data.Branch == branch, "Switch language without losing the active branch");
    }
}
#endif
