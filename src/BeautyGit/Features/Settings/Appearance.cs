namespace BeautyGit;

public sealed partial class MainPage
{
    // Only known family names enter CSS. The renderer can otherwise silently
    // substitute a fallback when a profile comes from another computer.
    static readonly string[] UiFaces =
    [
        "Microsoft YaHei UI",
        "Microsoft YaHei",
        "DengXian",
        "Noto Sans SC",
        "Source Han Sans SC",
        "Microsoft JhengHei UI",
        "SimSun",
        "Noto Serif SC",
        "KaiTi",
        "FangSong",
        "SimHei",
        "Segoe UI Variable",
        "Inter",
        "Arial",
        "Verdana",
        "Tahoma",
        "Calibri",
        "Ubuntu",
    ];
    static readonly string[] CodeFaces =
    [
        "Cascadia Code",
        "Cascadia Mono",
        "JetBrains Mono",
        "JetBrains Mono NL",
        "Fira Code",
        "Source Code Pro",
        "Sarasa Mono SC",
        "Maple Mono",
        "Maple Mono NF CN",
        "Iosevka",
        "Hack",
        "Monaspace Neon",
        "IBM Plex Mono",
        "Roboto Mono",
        "Ubuntu Mono",
        "DejaVu Sans Mono",
        "Lucida Console",
        "Courier New",
    ];

    static string LanguageName(string mode) =>
        mode switch
        {
            UiLocale.Simplified => "简体中文",
            UiLocale.Traditional => "繁體中文",
            UiLocale.English => "English",
            _ => Strings.SystemLanguage(LanguageName(UiLocale.Current)),
        };

    Node LanguagePicker(Preferences form, Action<Action> change)
    {
        void Choose(string mode) =>
            change(() =>
            {
                form.UiLanguage = mode;
                UiLocale.Use(mode);
                title = PreferencesTitle;
            });
        return Box(
            "line languageRow",
            Icon(L.Globe, 16, "muted"),
            T(Strings.UiLanguage, "strong grow"),
            DropdownField(Dropdown.UiLanguage, DropdownButton(Dropdown.UiLanguage, "uiLanguage", LanguageName(form.UiLanguage)), () =>
                ListBox(
                    "picker opPicker",
                    new[] { UiLocale.SystemDefault, UiLocale.English, UiLocale.Simplified, UiLocale.Traditional }.Select(
                        (mode, index) =>
                            DropdownChoice(
                                mode == UiLocale.SystemDefault ? Strings.AutoLanguage : LanguageName(mode),
                                form.UiLanguage == mode,
                                () => Choose(mode),
                                css: "uiLanguage" + index
                            )
                    )
                )
            )
        );
    }

    static string FamilyLabel(string family, bool code) =>
        family switch
        {
            "" => code ? Strings.ConsolasDefault : Strings.AppearanceSystemDefault,
            "Microsoft YaHei UI" => Strings.MicrosoftYaHeiUI,
            "Microsoft YaHei" => Strings.MicrosoftYaHei,
            "DengXian" => Strings.DengXian,
            "Microsoft JhengHei UI" => Strings.MicrosoftJhengHeiUI,
            "SimSun" => Strings.SimSun,
            "KaiTi" => Strings.KaiTi,
            "FangSong" => Strings.FangSong,
            "SimHei" => Strings.SimHei,
            "Source Han Sans SC" => Strings.SourceHanSans,
            "Sarasa Mono SC" => Strings.SarasaMonoSC,
            _ => family,
        };

    readonly Dictionary<string, bool> installedFaces = new();

    bool Installed(string family)
    {
        if (!installedFaces.TryGetValue(family, out var found))
        {
            var face = Root!.TextEngine!.Fonts.Match(new AwAUI.Text.FontQuery(family));
            installedFaces[family] = found = string.Equals(face?.Descriptor.FamilyName, family, StringComparison.OrdinalIgnoreCase);
        }
        return found;
    }

    string Family(string name, bool code) => (code ? CodeFaces : UiFaces).Contains(name) && Installed(name) ? name : "";

    string FontStyle(FontPreferences fonts) => FontStyle(fonts, Family(fonts.UiFamily, false), Family(fonts.CodeFamily, true));

    static string FontStyle(FontPreferences fonts, string uiFamily, string codeFamily)
    {
        string Stack(string family, string fallback) => family.Length == 0 ? fallback : $"\"{family}\",{fallback}";
        var ui = Stack(uiFamily, "\"Segoe UI\",\"Microsoft YaHei UI\"");
        var code = Stack(codeFamily, "Consolas,\"Microsoft YaHei UI\"");
        int size = fonts.UiSize,
            mono = fonts.CodeSize;
        var spacing = fonts.Spacing switch
        {
            CodeSpacing.Compact => 1.45,
            CodeSpacing.Relaxed => 2,
            _ => 1.7,
        };
        var row = (int)Math.Round(mono * spacing);
        return $"--ui-face:{ui};--ui-size:{size}px;--ui-small:{size - 1}px;--ui-tiny:{Math.Max(11, size - 2)}px;"
            + $"--ui-heading:{size + 3}px;--ui-title:{size + 7}px;"
            + $"--code-face:{code};--code-size:{mono}px;--code-row:{row}px;"
            + $"--number-width:{mono * 5 / 2 + 9}px;--file-number-width:{mono * 4 + 6}px;";
    }

    FontPreferences? styledFonts;
    string fontStyle = "";
    string FrameStyle
    {
        get
        {
            if (styledFonts != prefs.Fonts)
            {
                fontStyle = FontStyle(prefs.Fonts);
                styledFonts = prefs.Fonts;
            }
            return palette.Style + fontStyle;
        }
    }

    Node FontField(bool code, FontPreferences fonts, Action<FontPreferences> set)
    {
        var kind = code ? Dropdown.CodeFont : Dropdown.UiFont;
        string key = code ? "codeFont" : "uiFont",
            label = code ? Strings.Code : Strings.UI;
        var current = Family(code ? fonts.CodeFamily : fonts.UiFamily, code);
        var control = DropdownButton(kind, key, FamilyLabel(current, code));
        control.AriaLabel = label + Strings.Font;
        Node Selector() =>
            DropdownField(
                kind,
                control,
                () =>
                    ListBox(
                        "picker fontChoices",
                        (code ? CodeFaces : UiFaces)
                            .Where(Installed)
                            .Prepend("")
                            .Select(name =>
                                DropdownChoice(
                                    FamilyLabel(name, code),
                                    current == name,
                                    () => set(code ? fonts with { CodeFamily = name } : fonts with { UiFamily = name }),
                                    css: "fontChoice"
                                )
                            )
                    ),
                "grow"
            );

        var size = code ? fonts.CodeSize : fonts.UiSize;
        var min = code ? FontPreferences.MinCodeSize : FontPreferences.MinUiSize;
        var max = code ? FontPreferences.MaxCodeSize : FontPreferences.MaxUiSize;
        void Adjust(int delta)
        {
            var next = Math.Clamp(size + delta, min, max);
            if (next != size)
                set(code ? fonts with { CodeSize = next } : fonts with { UiSize = next });
        }
        Node Step(bool up)
        {
            var limit = up ? size == max : size == min;
            var icon = up ? L.Plus : L.Minus;
            var action = (up ? Strings.Increase : Strings.Decrease) + label + Strings.Size;
            return limit ? Box("tool sizeLimit", Icon(icon, 15)) : Tool(icon, action, () => Adjust(up ? 1 : -1), key + (up ? "Up" : "Down"));
        }
        var stepper = Box("line sizeStepper", Step(false), T(size + " px", "small medium fontSizeValue"), Step(true));
        stepper.OnKeyDown = e =>
        {
            if (e.Key is not ("ArrowUp" or "ArrowDown") || e.IsComposing)
                return;
            e.PreventDefault();
            e.StopPropagation();
            Adjust(e.Key == "ArrowUp" ? 1 : -1);
        };
        return Box("column grow fontField", T(label + Strings.Font, "small medium"), Box("line", Selector(), stepper));
    }

    Node Appearance(Preferences form, Action<Action> change, string cacheDays, Action<string> setCacheDays, Action clearAvatars)
    {
        var fonts = form.Fonts;
        string[] presets = [Preferences.DefaultAccent, .. Colors.Skip(1)];
        var custom = !presets.Contains(form.Accent, StringComparer.OrdinalIgnoreCase);
        Node Swatch(string color, int index)
        {
            var active = string.Equals(form.Accent, color, StringComparison.OrdinalIgnoreCase);
            var tile = Hit(
                "mark hue" + index,
                () =>
                {
                    if (!active)
                        change(() => form.Accent = color);
                },
                Icon(active ? L.Check : L.Circle, 17)
            );
            tile.Style = "color:" + (palette.Dark ? NightColors[index] : color);
            tile.AriaLabel = (index == 0 ? Strings.DefaultAccent : Strings.Accent) + color + (active ? Strings.AppearanceSelected : "");
            return Hint(tile.AriaLabel, tile);
        }
        void Set(FontPreferences value) => change(() => form.Fonts = value);
        Node Spacing(CodeSpacing value, string text) => Strategy("spacing" + value, text, fonts.Spacing == value, () => Set(fonts with { Spacing = value }));
        Node TimeChoice(CommitTimeFormat value, string text) => Strategy("time" + value, text, form.CommitTimeFormat == value, () => change(() => form.CommitTimeFormat = value));
        Node SaveChoice(FileSaveMode mode, string text) => Strategy("editorSave" + mode, text, form.EditorSave == mode, () => change(() => form.EditorSave = mode));
        Node ToggleRow(string label, string tag, string css, bool active, Action toggle, Node? preview = null)
        {
            var row = Hit(
                "line displayRow displayToggle " + css,
                () => change(toggle),
                Icon(active ? OptionChecked : L.Square, 16, active ? "accent" : "muted"),
                T(label, "small grow wrap"),
                preview,
                T(tag, "tiny muted")
            );
            row.AriaLabel = label;
            return row;
        }
        const string sampleMail = "lin@example.com";
        var sampleTime = CommitTime.Sample(form.CommitTimeFormat);
        var sample = Box(
            "column fontSample",
            Box(
                "line sampleCommit",
                Box("line sampleBranch", Icon(Graphic("branch"), 13, "accent"), T("main", "accent tiny medium")),
                T(Strings.FixWindowLayout, "sampleTitle grow"),
                Box("line sampleAuthor", form.Avatars ? AuthorBadge(Strings.LinXiao, sampleMail, 22, form.AvatarStyle) : null, T(Strings.LinXiao, "tiny muted")),
                T(sampleTime, "tiny muted sampleTime")
            ),
            Box(
                "column sampleCode",
                Box("line", T("1", "sampleNumber"), SourceLine(Strings.ConstPageSize20ItemsPerPage)),
                Box("line", T("2", "sampleNumber"), SourceLine("return items.slice(0, pageSize);"))
            )
        );
        sample.Style = FontStyle(fonts);

        var timeHint = form.CommitTimeFormat == CommitTimeFormat.Relative ? Strings.ShowMinutesOrHoursForTheLast : Strings.FullDateAndTimeEG2026;

        return Box(
            "column scroll grow appearance",
            LanguagePicker(form, change),
            ThemeCards(form, change),
            sample,
            Box(
                "column appearanceSection firstSection",
                Box(
                    "line",
                    T(Strings.ThemeAndFonts, "strong"),
                    Gap(),
                    Btn(Strings.ResetColor, () => change(() => form.Accent = Preferences.DefaultAccent), L.RotateCcw, "flat resetAccent"),
                    Btn(Strings.ResetFonts, () => Set(new()), L.RotateCcw, "flat resetFonts")
                ),
                Box(
                    "line accentRow",
                    T(Strings.AppearanceAccent, "small medium sectionLabel"),
                    ListBox("line", presets.Select(Swatch)),
                    custom ? T(Strings.Custom, "tiny muted") : null,
                    Txt(Preferences.DefaultAccent, form.Accent, s => change(() => form.Accent = s), "color")
                ),
                Box("line fontFields", FontField(false, fonts, Set), FontField(true, fonts, Set)),
                Box(
                    "line spacingRow",
                    T(Strings.CodeSpacing, "small medium sectionLabel"),
                    Box(
                        "line opMethods spacingChoices",
                        Spacing(CodeSpacing.Compact, Strings.Compact),
                        Spacing(CodeSpacing.Standard, Strings.Standard),
                        Spacing(CodeSpacing.Relaxed, Strings.Relaxed)
                    )
                )
            ),
            Box(
                "column appearanceSection",
                T(Strings.Display, "strong"),
                Box(
                    "column displayCard",
                    Box(
                        "line displayRow timeRow",
                        Box("column grow timeLabels", T(Strings.CommitTime, "small medium"), T(timeHint, "tiny muted wrap")),
                        Box("line opMethods timeChoices", TimeChoice(CommitTimeFormat.Relative, Strings.Relative), TimeChoice(CommitTimeFormat.Absolute, Strings.Absolute))
                    ),
                    ToggleRow(Strings.ShowAuthorAvatarsInHistory, Strings.AppearanceHistory, "avatarCheck", form.Avatars, () => form.Avatars = !form.Avatars),
                    ToggleRow(
                        Strings.ShowAvatarsInCommitDetails,
                        Strings.AppearanceDetails,
                        "detailAvatarCheck",
                        form.DetailAvatars,
                        () => form.DetailAvatars = !form.DetailAvatars,
                        form.DetailAvatars ? AuthorBadge(Strings.LinXiao, sampleMail, 22, form.AvatarStyle) : null
                    ),
                    ToggleRow(Strings.ShowReviewMarksAndProgressInChanges, Strings.Review, "showReviewMarks", form.ShowReviewMarks, () =>
                        form.ShowReviewMarks = !form.ShowReviewMarks
                    )
                )
            ),
            Box(
                "column appearanceSection",
                T(Strings.FileEditor, "strong"),
                Box(
                    "column displayCard",
                    Box(
                        "line displayRow",
                        T(Strings.AutoSave, "small medium grow"),
                        Box(
                            "line opMethods saveChoices",
                            SaveChoice(FileSaveMode.Manual, Strings.Close),
                            SaveChoice(FileSaveMode.Delayed, Strings.After1s),
                            SaveChoice(FileSaveMode.OnBlur, Strings.OnBlur)
                        )
                    )
                ),
                T(Strings.SavesToDiskWithoutStagingOrCommitting, "tiny muted wrap")
            ),
            AvatarSection(form, change, cacheDays, setCacheDays, clearAvatars)
        );
    }
}
