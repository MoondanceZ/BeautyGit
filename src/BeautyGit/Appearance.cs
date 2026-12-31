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

    static string FamilyLabel(string family, bool code) =>
        family switch
        {
            "" => code ? "Consolas（默认）" : "系统默认",
            "Microsoft YaHei UI" => "微软雅黑 UI",
            "Microsoft YaHei" => "微软雅黑",
            "DengXian" => "等线",
            "Microsoft JhengHei UI" => "微软正黑体 UI",
            "SimSun" => "宋体",
            "KaiTi" => "楷体",
            "FangSong" => "仿宋",
            "SimHei" => "黑体",
            "Source Han Sans SC" => "思源黑体",
            "Sarasa Mono SC" => "等距更纱黑体 SC",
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
            return $"--accent:{AccentColor};" + fontStyle;
        }
    }

    Node FontField(bool code, FontPreferences fonts, Action<FontPreferences> set)
    {
        var kind = code ? Dropdown.CodeFont : Dropdown.UiFont;
        string key = code ? "codeFont" : "uiFont",
            label = code ? "代码" : "界面";
        var current = Family(code ? fonts.CodeFamily : fonts.UiFamily, code);
        var control = DropdownButton(kind, key, FamilyLabel(current, code));
        control.AriaLabel = label + "字体";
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
            var action = (up ? "增大" : "减小") + label + "字号";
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
        return Box("column grow fontField", T(label + "字体", "small medium"), Box("line", Selector(), stepper));
    }

    Node Appearance(Preferences form, Action<Action> change, string cacheDays, Action<string> setCacheDays, Action clearAvatars)
    {
        var fonts = form.Fonts;
        string[] presets = [Preferences.DefaultAccent, .. Colors.Skip(1)];
        var custom = !presets.Contains(form.Accent, StringComparer.OrdinalIgnoreCase);
        var liveAccent = System.Text.RegularExpressions.Regex.IsMatch(form.Accent, @"^#[0-9a-fA-F]{6}$") ? form.Accent : AccentColor;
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
            tile.Style = "color:" + color;
            tile.AriaLabel = (index == 0 ? "默认主题色 " : "主题色 ") + color + (active ? "，已选中" : "");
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
                T("修复窗口布局 · Update layout", "sampleTitle grow"),
                Box("line sampleAuthor", form.Avatars ? AuthorBadge("林晓", sampleMail, 22, form.AvatarStyle) : null, T("林晓", "tiny muted")),
                T(sampleTime, "tiny muted sampleTime")
            ),
            Box(
                "column sampleCode",
                Box("line", T("1", "sampleNumber"), SourceLine("const pageSize = 20;  // 每页数量")),
                Box("line", T("2", "sampleNumber"), SourceLine("return items.slice(0, pageSize);"))
            )
        );
        sample.Style = $"--accent:{liveAccent};--tint:color-mix(in srgb,{liveAccent} 10%,white);--green:color-mix(in srgb,{liveAccent} 73%,black);" + FontStyle(fonts);

        var timeHint =
            form.CommitTimeFormat == CommitTimeFormat.Relative
                ? "24 小时内显示「几分钟/几小时前」，更早显示日期，悬停可看完整时间"
                : "统一显示完整日期与时间（精确到秒），例如 2026/12/29 10:50:12";

        return Box(
            "column scroll grow appearance",
            sample,
            Box(
                "column appearanceSection firstSection",
                Box(
                    "line",
                    T("主题与字体", "strong"),
                    Gap(),
                    Btn("恢复默认色", () => change(() => form.Accent = Preferences.DefaultAccent), L.RotateCcw, "flat resetAccent"),
                    Btn("恢复默认字体", () => Set(new()), L.RotateCcw, "flat resetFonts")
                ),
                Box(
                    "line accentRow",
                    T("主题色", "small medium sectionLabel"),
                    ListBox("line", presets.Select(Swatch)),
                    custom ? T("自定义", "tiny muted") : null,
                    Txt(Preferences.DefaultAccent, form.Accent, s => change(() => form.Accent = s), "color")
                ),
                Box("line fontFields", FontField(false, fonts, Set), FontField(true, fonts, Set)),
                Box(
                    "line spacingRow",
                    T("代码行距", "small medium sectionLabel"),
                    Box("line opMethods spacingChoices", Spacing(CodeSpacing.Compact, "紧凑"), Spacing(CodeSpacing.Standard, "标准"), Spacing(CodeSpacing.Relaxed, "宽松"))
                )
            ),
            Box(
                "column appearanceSection",
                T("列表与显示", "strong"),
                Box(
                    "column displayCard",
                    Box(
                        "line displayRow timeRow",
                        Box("column grow timeLabels", T("提交时间格式", "small medium"), T(timeHint, "tiny muted wrap")),
                        Box("line opMethods timeChoices", TimeChoice(CommitTimeFormat.Relative, "相对时间"), TimeChoice(CommitTimeFormat.Absolute, "绝对时间"))
                    ),
                    ToggleRow("在提交历史中显示作者头像", "历史列表", "avatarCheck", form.Avatars, () => form.Avatars = !form.Avatars),
                    ToggleRow(
                        "在提交详情中显示作者头像",
                        "详情卡片",
                        "detailAvatarCheck",
                        form.DetailAvatars,
                        () => form.DetailAvatars = !form.DetailAvatars,
                        form.DetailAvatars ? AuthorBadge("林晓", sampleMail, 22, form.AvatarStyle) : null
                    ),
                    ToggleRow("在「文件变更」中显示已审阅标记和进度", "代码审阅", "showReviewMarks", form.ShowReviewMarks, () => form.ShowReviewMarks = !form.ShowReviewMarks)
                )
            ),
            Box(
                "column appearanceSection",
                T("文件树编辑器", "strong"),
                Box(
                    "column displayCard",
                    Box(
                        "line displayRow",
                        T("自动保存", "small medium grow"),
                        Box(
                            "line opMethods saveChoices",
                            SaveChoice(FileSaveMode.Manual, "关闭"),
                            SaveChoice(FileSaveMode.Delayed, "延迟 1 秒"),
                            SaveChoice(FileSaveMode.OnBlur, "失去焦点时")
                        )
                    )
                ),
                T("仅保存到本地文件，不会自动暂存或提交。随时可按 Ctrl + S 保存。", "tiny muted wrap")
            ),
            AvatarSection(form, change, cacheDays, setCacheDays, clearAvatars)
        );
    }
}
