#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckThemes(string output, Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        Element Find(string css) => walk(Root!.RootElement).First(x => x.HasClass(css));
        Preferences Disk() => Preferences.Load(SettingsPath);
        void Check(bool ok, string description)
        {
            if (!ok)
                throw new InvalidOperationException(description + " / " + title + " / " + error);
            File.AppendAllText(Path.Combine(output, "themes.log"), description + "\n");
        }

        async Task Key(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, modifiers, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), key.ToString().Replace("Key", ""));
            await Task.Delay(250);
            while (busy != "")
                await Task.Delay(60);
        }
        var clock = Environment.TickCount64;
        async Task Tap(string css)
        {
            var point = Find(css).BoundingRect.Center;
            clock += 650;
            foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
                Root!.Input.DispatchPointer(
                    new RawPointerEvent(
                        type,
                        PointerType.Mouse,
                        1,
                        point,
                        PointerButtons.Left,
                        type == RawPointerEventType.Down ? PointerButtons.Left : PointerButtons.None,
                        KeyModifiers.None,
                        TimeSpan.FromMilliseconds(clock += 40),
                        0,
                        0,
                        0,
                        false
                    )
                );
            await Task.Delay(250);
        }

        bool Black() => Find("frame").ComputedStyle!.BackgroundColor.Value.Equals(Color.Parse("#000000"));
        bool Dark() => Find("frame").ComputedStyle!.BackgroundColor.Value.Equals(Color.Parse("#182233"));
        Check(!home && data != null && page == "history", "Opened repository history");
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_THEMES") is "language" or "language-restart")
        {
            await CheckLanguages(Find, Tap, Key, Check, capture, click);
            return;
        }
        var accent = prefs.Accent;
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_THEMES") == "restart")
        {
            await capture("restart");
            Check(prefs.Theme == "纯黑" && Black(), "Restored pure black on restart");
            OnSystemTheme(false);
            await Task.Delay(250);
            Check(Black(), "Pure black does not follow OS changes");
            await Tap("themeMenu");
            await Tap("quickTheme2");
            Check(Dark() && Disk().Theme == "深色", "Slate and black are separate themes");
            await Tap("themeMenu");
            await Tap("quickTheme4");
            var platform = HostWindow!.Platform.Get<IAppearancePreference>();
            Check(platform != null && platform.PrefersDark == Dark() && Disk().Theme == "跟随系统", "Follows platform appearance");
            Settings();
            await capture("system");
            Check(Find("themeCard4").HasClass("selectedTheme"), "System card selected");
            await click("cancelPrefs", 0);
            foreach (var dark in new[] { true, false })
            {
                OnSystemTheme(dark);
                await Task.Delay(350);
                Check(Dark() == dark && Disk().Theme == "跟随系统" && prefs.Accent == accent, "System event changes colors only: " + dark);
            }
            await Tap("themeMenu");
            await Tap("quickTheme0");
            Check(Find("frame").HasClass("themeWhite") && Disk().Theme == "纯白", "Restored white with shortcut");
            return;
        }

        await capture("white");
        await Tap("themeMenu");
        await capture("menu");
        Check(dropdown == Dropdown.Theme && Find("themeChoices").BoundingRect.Bottom < HostWindow!.ClientSize.Height, "Opened menu with mouse");
        await Key(PhysicalKey.Escape);
        Check(dropdown == Dropdown.None && Disk().Theme == "纯白", "Escape cancels menu");
        await Tap("themeMenu");
        await Tap("listHead");
        Check(dropdown == Dropdown.None && prefs.Theme == "纯白", "Outside click closes menu without applying a theme");
        Find("themeMenu").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
        await Key(PhysicalKey.ArrowDown);
        await Key(PhysicalKey.Enter);
        await capture("light");
        Check(Find("frame").HasClass("themeLight") && Disk().Theme == "浅色", "Quick change persisted");
        Settings();
        await Task.Delay(350);
        await Tap("themeMenu");
        await Tap("quickTheme0");
        Check(Find("frame").HasClass("themeWhite") && Disk().Theme == "浅色" && InPreferences, "Menu changes stay in the settings draft");
        await Tap("themeCard2");
        await capture("preview");
        Check(Dark() && Disk().Theme == "浅色" && prefs.Theme == "浅色", "Preview is isolated from saved settings");
        var cards = walk(Find("themeCards")).Where(e => e.HasClass("themeCard")).ToList();
        Check(
            cards.Count == Themes.Length
                && cards.All(c => c.BoundingRect.Height == cards[0].BoundingRect.Height && c.BoundingRect.Right <= Find("prefsPage").BoundingRect.Right + 1),
            "All theme cards fit"
        );
        await Tap("uiFont");
        await capture("fonts");
        Check(Find("dropdownHost").HasClass("themeDark"), "Font dropdown inherits preview");
        await Key(PhysicalKey.Escape);
        await Key(PhysicalKey.Escape);
        await capture("confirm");
        await Tap("discardPrefs");
        Check(!InPreferences && !Dark() && prefs.Theme == "浅色", "Discard restored original palette");
        Settings();
        await Task.Delay(300);
        Find("themeCard2").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
        await Key(PhysicalKey.Enter);
        await Key(PhysicalKey.KeyS, KeyModifiers.Control);
        Check(Dark() && prefs.Theme == "深色" && Disk().Theme == "深色" && Disk().Accent == accent, "Keyboard selection and save preserved accent");
        await click("cancelPrefs", 0);
        if (toast != null)
            await click("closeToast", 0);
        await capture("history");
        await click("nav", 1);
        await capture("work");
        Check(page == "work" && Dark(), "Workspace kept dark theme");
        OpenDocument("SearchOptions.cs");
        await capture("editor");
        Check(editor?.View != null && Dark(), "Local editor opened");
        await Tap("themeMenu");
        await Tap("quickTheme0");
        await capture("editor-white");
        Check(!Dark() && editor?.View != null, "Editor stays open when switching");
        await Tap("themeMenu");
        await Tap("quickTheme2");
        await capture("editor-dark");
        await Tap("themeMenu");
        await Tap("quickTheme3");
        await capture("black-editor");
        Check(Black() && AwA.Arc.ArcThemeManager.ContrastMode == AwA.Arc.ArcContrastMode.High, "Pure black editor palette");
        await Tap("themeMenu");
        await Tap("quickTheme2");
        Check(Dark() && AwA.Arc.ArcThemeManager.ContrastMode == AwA.Arc.ArcContrastMode.Standard, "Restored slate editor palette");
        await click("nav", 0);
        Settings();
        await Task.Delay(350);
        await Tap("themeCard3");
        await capture("black-settings");
        Check(Black() && Disk().Theme == "深色", "Preview pure black independently");
        await click("savePrefs", 0);
        await click("cancelPrefs", 0);
        if (toast != null)
            await click("closeToast", 0);
        Check(Black() && Disk().Theme == "纯黑" && Disk().Accent == accent, "Save pure black without changing accent");
        await capture("black-history");
        await click("nav", 1);
        await capture("black-work");
        await click("nav", 0);
    }
}
#endif
