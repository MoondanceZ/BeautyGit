namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly (string Name, SvgDocument Icon)[] Themes =
    [
        ("纯白", L.Sun),
        ("浅色", L.Cloud),
        ("深色", L.Moon),
        (
            "纯黑",
            SvgDocument.Parse(
                """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><circle cx="12" cy="12" r="9" stroke="currentColor" stroke-width="1.8" fill="none"/><path d="M12 3a9 9 0 0 1 0 18Z" fill="currentColor"/></svg>"""
            )
        ),
        ("跟随系统", BranchIcon("M5 4h14a2 2 0 0 1 2 2v10H3V6a2 2 0 0 1 2-2M12 16v4m-4 0h8")),
    ];
    static readonly string[] NightColors = ["#43D6BB", "#ADA1FF", "#FFAA64", "#B0C2DC", "#7CB9FF", "#F892BB", "#B7D674"];

    static bool ValidAccent(string? color) => color is { Length: 7 } && color[0] == '#' && !color.AsSpan(1).ContainsAnyExcept("0123456789abcdefABCDEF");

    // Each window follows the platform service only while mounted. Resolve once per
    // appearance change, including a draft preview, never per commit or code line.
    sealed class WindowColors
    {
        IAppearancePreference? system;
        string? previousMode,
            previousAccent;
        bool systemDark;
        public string Frame { get; private set; } = "frame";
        public string Style { get; private set; } = "";
        public string Accent { get; private set; } = Preferences.DefaultAccent;
        public bool Dark { get; private set; }
        public bool Black => previousMode == "纯黑";
        public string Surface =>
            Black ? "#000000"
            : Dark ? "#182233"
            : "#ffffff";

        public string LineColor(int hue) => hue == 0 ? Accent : (Dark ? NightColors : Colors)[hue];

        public void Attach(AwAUI.UI.Window window, Action<bool> changed)
        {
            system = window.Platform.Get<IAppearancePreference>();
            if (system != null)
            {
                changed(system.PrefersDark);
                system.PrefersDarkChanged += changed;
            }
        }

        public void Detach(Action<bool> changed)
        {
            if (system != null)
                system.PrefersDarkChanged -= changed;
            system = null;
        }

        public bool SystemChanged(bool dark)
        {
            systemDark = dark;
            return previousMode == "跟随系统" && Dark != dark;
        }

        public void Resolve(Preferences settings, AwAUI.UI.Window? window)
        {
            var mode = settings.Theme;
            var dark = mode is "深色" or "纯黑" || mode == "跟随系统" && systemDark;
            if (previousMode == mode && previousAccent == settings.Accent && Dark == dark)
                return;

            previousMode = mode;
            previousAccent = settings.Accent;
            Dark = dark;
            Frame =
                Black ? "frame night themeBlack"
                : dark ? "frame night themeDark"
                : mode == "纯白" ? "frame themeWhite"
                : "frame themeLight";
            var custom = ValidAccent(settings.Accent) ? settings.Accent : Preferences.DefaultAccent;
            Accent = AdjustAccent(custom, dark);
            Style = $"--accent:{Accent};";
            if (window != null)
                window.Theme =
                    mode == "跟随系统" ? WindowTheme.System
                    : dark ? WindowTheme.Dark
                    : WindowTheme.Light;
        }

        // Keep dim or very pale custom accents legible without changing the saved hex.
        static string AdjustAccent(string color, bool dark)
        {
            if (string.Equals(color, Preferences.DefaultAccent, StringComparison.OrdinalIgnoreCase))
                return dark ? NightColors[0] : color;
            if (dark)
            {
                for (var i = 1; i < Colors.Length; i++)
                    if (string.Equals(Colors[i], color, StringComparison.OrdinalIgnoreCase))
                        return NightColors[i];
            }
            var rgb = Convert.ToInt32(color[1..], 16);
            int r = rgb >> 16,
                g = rgb >> 8 & 255,
                b = rgb & 255;
            var brightness = .2126 * r + .7152 * g + .0722 * b;
            if (dark ? brightness >= 170 : brightness <= 148)
                return color;
            var target = dark ? 255 : 0;
            var fraction = ((dark ? 170 : 148) - brightness) / (target - brightness);
            int Mix(int channel) => (int)Math.Round(channel + (target - channel) * fraction);
            return $"#{Mix(r):X2}{Mix(g):X2}{Mix(b):X2}";
        }
    }

    readonly WindowColors palette = new();
    Preferences? themeDraft;
    Preferences AppearanceSettings => InPreferences && themeDraft != null ? themeDraft : prefs;

    void OnSystemTheme(bool dark)
    {
        if (palette.SystemChanged(dark) && IsMounted)
            Invalidate();
    }

    void ChooseTheme(string mode)
    {
        var settings = AppearanceSettings;
        var previous = settings.Theme;
        settings.Theme = mode;
        if (!InPreferences && previous != mode && !SaveProfile())
            settings.Theme = previous;
        Invalidate();
    }

    static string ThemeLabel(string mode) =>
        mode switch
        {
            "浅色" => Strings.Light,
            "深色" => Strings.Dark,
            "纯黑" => Strings.PureBlack,
            "跟随系统" => Strings.SystemDefault,
            _ => Strings.PureWhite,
        };

    Node ThemeMenu()
    {
        var current = AppearanceSettings.Theme;
        var button = Hit("tool dropdown themeMenu" + (dropdown == Dropdown.Theme ? " on" : ""), () => ToggleDropdown(Dropdown.Theme), Icon(L.Palette, 16));
        button.AriaLabel = Strings.ChangeThemeCurrent + ThemeLabel(current);
        BindDropdownButton(button, Dropdown.Theme);
        return Hint(
            button.AriaLabel,
            DropdownField(Dropdown.Theme, button, () =>
                ListBox(
                    "picker themeChoices",
                    Themes.Select((item, i) => DropdownChoice(ThemeLabel(item.Name), current == item.Name, () => ChooseTheme(item.Name), Icon(item.Icon, 16), "quickTheme" + i))
                )
            )
        );
    }

    static Node ThemeCards(Preferences form, Action<Action> change)
    {
        Node Preview(int index) =>
            Box(
                "column miniature mini" + index,
                Box("miniTop", Box("miniTab")),
                Box("line grow miniBody", Box("miniSide"), Box("column grow miniRows", Box("miniLine miniSelected"), Box("miniLine"), Box("miniLine miniShort")))
            );

        return ListBox(
            "line themeCards",
            Themes.Select(
                (item, i) =>
                {
                    var selected = form.Theme == item.Name;
                    var tile = Hit(
                        "column grow themeCard themeCard" + i + (selected ? " selectedTheme" : ""),
                        () => change(() => form.Theme = item.Name),
                        item.Name == "跟随系统" ? Box("line miniPair", Preview(1), Preview(2)) : Preview(i),
                        Box("line themeLabel", Icon(item.Icon, 15), T(ThemeLabel(item.Name), "small medium grow"), selected ? Icon(L.Check, 15, "accent") : null)
                    );
                    tile.AriaLabel = ThemeLabel(item.Name) + (selected ? Strings.AppearanceSelected : "");
                    return tile;
                }
            )
        );
    }
}
