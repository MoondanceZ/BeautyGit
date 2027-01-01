#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckPreferences(string output, Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        var path = SettingsPath;
        Preferences Disk() => Preferences.Load(path);
        void Check(bool ok, string message)
        {
            if (!ok)
                throw new InvalidOperationException(message + " / " + error + " / " + notice + " / " + title + " / " + (dialog != null));
            File.AppendAllText(Path.Combine(output, "prefs.log"), message + "\n");
        }
        async Task AfterLayout()
        {
            var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Root!.RequestAfterLayout(() => frame.TrySetResult());
            Invalidate();
            await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        async Task Tap(string cls, int index = 0)
        {
            try
            {
                await click(cls, index);
            }
            finally
            {
                if (cls == "savePrefs")
                    await AfterLayout();
            }
        }
        Element Find(string cls) => walk(Root!.RootElement).First(e => e.HasClass(cls));
        bool SavedOn(int tab) =>
            InPreferences
            && Find("prefsTab" + tab).HasClass("navHere")
            && !walk(Find("prefsNav")).Any(e => e.HasClass("prefsChanged"))
            && toast is { Kind: ToastKind.Success, Message: "保存成功" };
        bool CenteredBelowTabs()
        {
            var view = Find("toast");
            var box = view.BoundingRect;
            return Math.Abs(box.Center.X - Find("frame").BoundingRect.Center.X) < 1
                && Math.Abs(box.Top - Find("top").BoundingRect.Bottom - 7) < 1
                && view.Children.Count == 2
                && Find("toastText").BoundingRect.Right <= Find("closeToast").BoundingRect.Left;
        }
        void Hover(string cls) =>
            Root!.Input.DispatchPointer(
                new RawPointerEvent(
                    RawPointerEventType.Move,
                    PointerType.Mouse,
                    1,
                    Find(cls).BoundingRect.Center,
                    PointerButtons.None,
                    PointerButtons.None,
                    KeyModifiers.None,
                    TimeSpan.FromMilliseconds(Environment.TickCount64),
                    0,
                    0,
                    0,
                    false
                )
            );
        async Task HoverFor(string cls, int milliseconds)
        {
            // Keep the test pointer over its target even if the desktop mouse moves.
            for (var elapsed = 0; elapsed < milliseconds; elapsed += 100)
            {
                Hover(cls);
                await Task.Delay(100);
            }
        }
        void Type(string value, int index = 0, string cls = "edit")
        {
            var panel = walk(Find("prefsContent")).ToList();
            var row = panel.Where(e => e.Classes.Contains(cls)).ElementAtOrDefault(index)
                ?? throw new InvalidOperationException($"Missing {cls}[{index}] in {title} / {string.Join(' ', panel.SelectMany(e => e.Classes).Distinct())}");
            var field = walk(row).OfType<InputElement>().First();
            field.Focus();
            field.SelectAll();
            Root!.Input.DispatchTextInput(value);
        }
        async Task Key(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, modifiers, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), key.ToString().Replace("Key", ""));
            await Task.Delay(160);
            while (busy != "")
                await Task.Delay(50);
            if (key == PhysicalKey.KeyS)
                await AfterLayout();
        }
        async Task Rejected(string reason, int tab, string button = "savePrefs")
        {
            try
            {
                await Tap(button);
            }
            catch (Exception) when (error?.Contains(reason) == true) { }
            await Task.Delay(150);
            Check(
                InPreferences
                    && error?.Contains(reason) == true
                    && Find("prefsTab" + tab).HasClass("navHere")
                    && toast?.Kind == ToastKind.Error
                    && toast.Message.Contains(reason)
                    && !walk(Find("prefsActions")).Any(e => e.HasClass("error"))
                    && walk(Find("prefsNav")).Any(e => e.HasClass("prefsChanged")),
                "校验失败保留草稿并显示对应页面 · " + reason
            );
        }
        async Task CheckToastStack(bool compact)
        {
            Element[] Rows() => walk(Root!.RootElement).Where(e => e.HasClass("toast")).ToArray();
            var before = Find("body").BoundingRect;
            Notify(ToastKind.Success, "已复制仓库路径");
            Run("更新仓库", () =>
            {
                Notify(ToastKind.Info, "已是最新版本");
                return Task.CompletedTask;
            });
            RunTabRead(_ => Task.CompletedTask);
            Notify(ToastKind.Warning, "推送已暂停，请先处理冲突");
            var reason = compact ? "确认期间文件或暂存内容已变化，未丢弃更改。请查看最新差异，确认要丢弃的文件后重新选择。" : "Git 无法锁定暂存区，请稍后重试。";
            NotifyError(reason);
            NotifyError(reason);
            Notify(ToastKind.Info, "已取消");
            await capture(compact ? "stack-compact" : "stack");
            var rows = Rows();
            Check(
                rows.Length == 4 && toasts.Count == 5 && toasts[4].Timer == null && rows.Select(r => r.AriaLabel).SequenceEqual(toasts.Take(4).Select(t => t.Message)),
                "连续相同提示只显示一次，第五条排队期间不计时"
            );
            var boxes = rows.Select(r => r.BoundingRect).ToArray();
            Check(
                CenteredBelowTabs()
                    && boxes.All(b => Math.Abs(b.Center.X - before.Center.X) < 1)
                    && boxes.Zip(boxes.Skip(1)).All(pair => Math.Abs(pair.Second.Top - pair.First.Bottom - 8) < 1),
                "提示居中堆叠，间距保持一致"
            );
            if (compact)
                Check(boxes[^1].Height > boxes[0].Height, "长文字按窗口宽度换行");
            Check(before == Find("body").BoundingRect, "显示多条提示不挤压页面");
            var gap = new Point(boxes[0].Center.X, boxes[0].Bottom + 4);
            Check(Root!.Input.HitTester?.HitTest(gap) is { } hit && !hit.HasClass("toastStack"), "提示间隙可操作下层内容");
            var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Run("刷新", () => pending.Task);
            var point = walk(rows[1]).Single(e => e.HasClass("closeToast")).BoundingRect.Center;
            foreach (var type in new[] { RawPointerEventType.Move, RawPointerEventType.Down, RawPointerEventType.Up })
                Root.Input.DispatchPointer(
                    new RawPointerEvent(
                        type,
                        PointerType.Mouse,
                        1,
                        point,
                        type == RawPointerEventType.Move ? PointerButtons.None : PointerButtons.Left,
                        type == RawPointerEventType.Down ? PointerButtons.Left : PointerButtons.None,
                        KeyModifiers.None,
                        TimeSpan.FromMilliseconds(Environment.TickCount64),
                        0,
                        0,
                        0,
                        false
                    )
                );
            Hover("word");
            pending.SetResult();
            await AfterLayout();
            var next = Rows();
            Check(
                next.Length == 4 && next[0] == rows[0] && next[1] == rows[2] && next[2] == rows[3] && next[3].AriaLabel == "已取消" && toasts[3].Timer != null,
                "操作中点击中间的 ×，其余提示保留并按顺序补位"
            );
            walk(next[1]).Single(e => e.HasClass("closeToast")).Focus();
            await Key(PhysicalKey.Enter);
            Check(Rows().Length == 3 && Rows()[1] == rows[3], "按 Enter 只关闭焦点所在提示");
            await Tap("closeToast", 1);
            Hover("toastText");
            Check(toasts is [{ Timer: null }, { Timer: not null }], "鼠标只暂停当前提示的倒计时");
            if (!compact)
            {
                await HoverFor("toastText", 3200);
                Check(Rows() is [var held] && held == rows[0], "悬停第一条时其他提示仍按时消失");
            }
            else
                await Tap("closeToast", 1);
            Hover("word");
            await Tap("closeToast");
            Check(toasts.Count == 0 && Rows().Length == 0, "关闭最后一条后移除提示层");
        }
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_AVATARS") == "1")
        {
            await CheckAvatars(output, capture, walk, Tap, Check);
            return;
        }
        if (Environment.GetEnvironmentVariable("BEAUTYGIT_TEST_APPEARANCE") == "1")
        {
            var time = Environment.TickCount64;
            async Task Mouse(string cls, int index = 0)
            {
                var point = walk(Root!.RootElement).Where(x => x.HasClass(cls)).ElementAt(index).BoundingRect.Center;
                time += 800;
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
                            TimeSpan.FromMilliseconds(time += 45),
                            0,
                            0,
                            0,
                            false
                        )
                    );
                await Task.Delay(200);
            }
            float SizeOf(string name) => Find(name).ComputedStyle!.FontSize;
            string? FamilyOf(string name) => Find(name).ComputedStyle!.FontFamily.Families[0].Name;
            async Task ScrollAppearance(bool bottom)
            {
                await AfterLayout();
                var panel = Find("appearance");
                var scroller = panel.ScrollController ?? panel.GetScrollContainer();
                if (scroller != null)
                    scroller.JumpTo(0, bottom ? scroller.MaxOffset.Y : 0);
                await Task.Delay(150);
                await AfterLayout();
            }
            string TextOf(string cls) => Find(cls).TextContent;
            if (prefs.Fonts != new FontPreferences())
            {
                Settings();
                await capture("appearance-reopened");
                Check(
                    SizeOf("sampleTitle") == prefs.Fonts.UiSize
                        && SizeOf("sourceLine") == prefs.Fonts.CodeSize
                        && FamilyOf("sampleTitle") == prefs.Fonts.UiFamily
                        && FamilyOf("sourceLine") == prefs.Fonts.CodeFamily,
                    "启动时应用上次的字体和字号"
                );
                await Mouse("resetFonts");
                await Mouse("savePrefs");
                Check(SavedOn(0) && prefs.Fonts == new FontPreferences() && Disk().Fonts == prefs.Fonts, "保存默认字体");
                await Mouse("closePrefs");
            }
            var settings = walk(Root!.RootElement).First(e => e.AriaLabel == PreferencesTitle);
            settings.Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Enter);
            await capture("appearance-default");
            Check(Find("prefsTab0").IsFocused && string.IsNullOrEmpty(settings.GetAttribute("aria-describedby")), "键盘打开设置后聚焦当前分类并收起按钮提示");
            Check(
                walk(Find("prefsNav")).Count(e => e.HasClass("prefTab")) == 6
                    && !walk(Find("prefsNav")).Any(e => e.HasClass("prefsTab5") || e.HasClass("prefsTab3"))
                    && Find("prefsTab2").TextContent.Contains("AI 提交")
                    && Find("prefsTab7").TextContent.Contains("关于软件"),
                "左侧设置导航已合并 AI 与模板为 AI 提交并保留关于软件共六项"
            );
            await Tap("prefsTab2");
            var providerButtons = walk(Find("aiProviderChoices")).Where(e => e.HasClass("serviceOption")).ToArray();
            var providers = providerButtons.Select(e => e.TextContent.Trim()).ToArray();
            Check(
                providers.SequenceEqual(["API", "Codex CLI", "Antigravity CLI"])
                    && providerButtons[1].BoundingRect.Width >= 78
                    && providerButtons[2].BoundingRect.Width >= 108
                    && providerButtons[2].BoundingRect.Right <= Find("prefsContent").BoundingRect.Right + 1,
                "生成方式完整显示 API、Codex CLI 与 Antigravity CLI 且无省略"
            );
            await capture("ai-api");
            await Tap("serviceOption1");
            await capture("ai-codex");
            await Tap("serviceOption2");
            await capture("ai-antigravity");
            await Tap("serviceOption0");
            await Tap("prefsTab0");
            await ScrollAppearance(true);
            await capture("appearance-default-bottom");
            await Mouse("timeAbsolute");
            Check(
                System.Text.RegularExpressions.Regex.IsMatch(TextOf("sampleTime"), @"^\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2}$") && prefs.CommitTimeFormat == CommitTimeFormat.Relative,
                "切换绝对时间实时更新预览且未提前写入 · " + TextOf("sampleTime")
            );
            await Mouse("avatarCheck");
            await Mouse("detailAvatarCheck");
            await ScrollAppearance(true);
            Check(walk(Find("appearance")).Any(e => e.HasClass("avatarCollapsed")), "关闭所有头像显示位置后自动收起作者头像配置");
            await capture("appearance-avatar-collapsed");
            await Mouse("avatarCheck");
            await Mouse("detailAvatarCheck");
            await ScrollAppearance(true);
            Check(
                !walk(Find("appearance")).Any(e => e.HasClass("avatarCollapsed")) && walk(Find("appearance")).Any(e => e.HasClass("avatarSource")),
                "重新开启头像显示后恢复作者头像配置"
            );
            await Mouse("timeRelative");
            await ScrollAppearance(false);
            Check(
                SizeOf("sampleTitle") == 14 && SizeOf("sourceLine") == 13 && FamilyOf("sourceLine") == "Consolas",
                $"默认字号与字体 · {SizeOf("sampleTitle")} / {SizeOf("sourceLine")} / {FamilyOf("sourceLine")}"
            );
            var initialFamily = FamilyOf("sampleTitle");
            await Mouse("uiFont");
            await capture("appearance-menu");
            Check(Math.Abs(Find("dropdownPanel").BoundingRect.Width - Find("uiFont").BoundingRect.Width) < 1, "字体下拉框与控件等宽");
            await Key(PhysicalKey.ArrowDown);
            Check(walk(Find("dropdownPanel")).Where(x => x.HasClass("fontChoice")).ElementAt(1).IsFocused, "方向键移动候选项");
            await Key(PhysicalKey.Escape);
            Check(dropdown == Dropdown.None && InPreferences && Find("uiFont").IsFocused && FamilyOf("sampleTitle") == initialFamily, "Esc 取消字体选择并返回控件");
            await Mouse("codeFont");
            await Mouse("prefTitle");
            Check(dropdown == Dropdown.None && InPreferences, "点击标题收起字体列表");
            await Mouse("uiFontUp");
            await Mouse("codeFontDown");
            await Mouse("spacingCompact");
            Check(SizeOf("sampleTitle") == 15 && SizeOf("sourceLine") == 12 && prefs.Fonts == new FontPreferences(), "调节界面字号、代码字号只影响预览");
            await Mouse("cancelPrefs");
            await Mouse("discardPrefs");
            Check(!InPreferences && Disk().Fonts == new FontPreferences(), "取消不写入");
            Check(settings.IsFocused && string.IsNullOrEmpty(settings.GetAttribute("aria-describedby")), "取消后焦点回到设置按钮");
            Settings();
            await Task.Delay(200);
            Find("uiFont").Focus();
            await Key(PhysicalKey.ArrowDown);
            await Key(PhysicalKey.Enter);
            await Key(PhysicalKey.Tab);
            Check(Find("uiFontDown").IsFocused, "选中字体后 Tab 移到字号调节按钮");
            await Mouse("codeFont");
            await capture("code-menu");
            await Mouse("fontChoice", 1);
            await Mouse("uiFontUp");
            await Mouse("codeFontUp");
            Find("codeFontUp").Focus(new FocusOptions { Origin = FocusOrigin.Keyboard });
            await Key(PhysicalKey.Enter);
            await Mouse("spacingRelaxed");
            await capture("appearance-edited");
            string? ui = FamilyOf("sampleTitle"),
                code = FamilyOf("sourceLine");
            Check(
                SizeOf("codeFont") == 13 && SizeOf("sourceLine") == 15 && ui != "Segoe UI" && code != "Consolas",
                $"鼠标选项和键盘调节字号 · {ui} / {code} / {SizeOf("sourceLine")}"
            );
            await Tap("prefsTab7");
            Check(Find("prefsTab7").HasClass("navHere") && walk(Find("aboutPage")).Any(e => e.HasClass("aboutVersion")), "切换到关于软件页显示版本号与开源清单");
            await capture("about-default");
            await Tap("aboutLicenseToggle");
            Check(walk(Find("aboutPage")).Any(e => e.HasClass("aboutNoticeBox")), "展开内置 Devicon 许可清单");
            await capture("about-license");
            await Tap("aboutLicenseToggle");
            await Tap("prefsTab0");
            await Mouse("prefsTab1");
            while (busy != "")
                await Task.Delay(50);
            await Key(PhysicalKey.KeyS, KeyModifiers.Control);
            Check(SavedOn(1) && prefs.Fonts == Disk().Fonts && prefs.Fonts == new FontPreferences(ui!, 15, code!, 15, CodeSpacing.Relaxed), "跨页 Ctrl+S 持久化字体、字号、行距");
            await Mouse("closePrefs");
            HostWindow!.Resize(new Size(1080, 660));
            await Task.Delay(450);
            Settings();
            await capture("appearance-compact");
            Check(
                SizeOf("uiFont") == 14
                    && Find("codeFontUp").BoundingRect.Right <= Find("prefsContent").BoundingRect.Right
                    && Find("savePrefs").BoundingRect.Bottom <= Find("prefsPage").BoundingRect.Bottom + 1,
                "最小窗口应用新字号且按钮可见"
            );
            await ScrollAppearance(true);
            await capture("appearance-compact-bottom");
            await ScrollAppearance(false);
            await Mouse("resetFonts");
            Check(SizeOf("sampleTitle") == 14 && SizeOf("sourceLine") == 13 && SizeOf("uiFont") == 14, "恢复默认仅重置预览");
            await Tap("prefsTab7");
            Check(
                Find("checkUpdates").BoundingRect.Right <= Find("openGitHub").BoundingRect.Left && Find("openGitHub").BoundingRect.Right <= Find("prefsContent").BoundingRect.Right,
                "最小窗口关于页按钮不越界"
            );
            await capture("about-compact");
            await Mouse("cancelPrefs");
            await Mouse("discardPrefs");
            var sample = Path.Combine(output, "sample");
            if (Directory.Exists(sample))
            {
                await Open(sample);
                await Task.Delay(320);
                if (page != "history")
                    await Tap("nav");
                Settings();
                await Task.Delay(250);
                await ScrollAppearance(true);
                await Mouse("timeAbsolute");
                await Mouse("savePrefs");
                Check(SavedOn(0) && prefs.CommitTimeFormat == CommitTimeFormat.Absolute && Disk().CommitTimeFormat == CommitTimeFormat.Absolute, "小窗口保存绝对时间设置");
                await Mouse("closePrefs");
                await Tap("commitRow", 0);
                for (var i = 0; details == null && i < 60; i++)
                    await Task.Delay(50);
                await capture("history-absolute-compact");
                var fullTimePattern = new System.Text.RegularExpressions.Regex(@"^\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2}$");
                var compactRowDate = walk(Root!.RootElement).First(e => e.HasClass("commitRow")).Children.FirstOrDefault(e => e.HasClass("fullDate"))
                    ?? walk(walk(Root!.RootElement).First(e => e.HasClass("commitRow"))).First(e => e.HasClass("fullDate"));
                var compactRowText = compactRowDate.TextContent;
                var compactDetailText = TextOf("detailDate");
                Check(
                    fullTimePattern.IsMatch(compactRowText) && fullTimePattern.IsMatch(compactDetailText),
                    $"小窗口历史与详情显示带秒绝对时间 · {compactRowText} / {compactDetailText}"
                );
                HostWindow!.Resize(new Size(1440, 900));
                await Task.Delay(400);
                await capture("history-absolute-normal");
                var normalRowDate = walk(walk(Root!.RootElement).First(e => e.HasClass("commitRow"))).First(e => e.HasClass("fullDate"));
                var normalRowText = normalRowDate.TextContent;
                var normalDetailText = TextOf("detailDate");
                Check(
                    fullTimePattern.IsMatch(normalRowText) && fullTimePattern.IsMatch(normalDetailText),
                    $"常规窗口历史与详情显示带秒绝对时间 · {normalRowText} / {normalDetailText}"
                );
                Settings();
                await Task.Delay(250);
                await ScrollAppearance(true);
                await Mouse("timeRelative");
                await Mouse("savePrefs");
                await Mouse("closePrefs");
                HostWindow!.Resize(new Size(1080, 660));
                await Task.Delay(350);
                await Tap("inspect1");
                await capture("appearance-diff");
                var lines = walk(Root!.RootElement).Where(e => e.HasClass("codeCell")).Select(e => e.BoundingRect.Height);
                Check(
                    SizeOf("sourceLine") == 15 && FamilyOf("sourceLine") == code && SizeOf("lineNo") == 15 && Math.Abs(lines.Min() - 30) < 1,
                    "代码与行号使用已保存的字体、字号和行距"
                );
                await Tap("fullMode");
                await capture("appearance-file");
                Check(SizeOf("sourceLine") == 15 && FamilyOf("sourceLine") == code, "完整文件沿用代码字体");
                Settings();
                await Task.Delay(250);
                await Tap("uiFontUp");
                for (var i = 15; i < FontPreferences.MaxCodeSize; i++)
                    await Tap("codeFontUp");
                await capture("appearance-max");
                await Tap("savePrefs");
                await Tap("closePrefs");
                await capture("appearance-max-file");
                Check(SizeOf("sourceLine") == 22 && SizeOf("lineNo") == 22, "大字号立即应用到已打开的文件");
            }
            return;
        }
        await CheckToastStack(false);
        Settings();
        await Tap("prefsTab4");
        await Tap("pullMerge");
        await Tap("prefsTab0");
        await Tap("savePrefs");
        Check(SavedOn(0) && home && Disk().Sync.DefaultPull == PullMode.Merge && Disk().RepositoryPullModes.Count == 0, "跨页保存后保留当前页，清除未保存标记并提示成功");
        await capture("toast-success");
        Check(CenteredBelowTabs(), "常规窗口在标签栏下方居中显示提示文字和关闭按钮");
        await Task.Delay(380);
        await HoverFor("toastText", 1700);
        await HoverFor("closeToast", 1000);
        Check(SavedOn(0) && CenteredBelowTabs(), "鼠标停在提示文字或关闭按钮上时暂停计时");
        Hover("prefsTab4");
        await Task.Delay(300);
        Check(SavedOn(0), "移开鼠标后提示仍有剩余显示时间");
        await Task.Delay(1600);
        Check(toast == null, "移开后只用完剩余时间，不从头计时");
        await Tap("savePrefs");
        Check(InPreferences && toast?.Kind == ToastKind.Info && walk(Root!.RootElement).Count(e => e.HasClass("toast")) == 1, "无改动再次保存只显示一条信息");
        await capture("toast-info");
        Check(CenteredBelowTabs(), "普通信息与成功提示使用相同位置和布局");
        Hover("closeToast");
        await Tap("closeToast");
        Hover("prefsTab4");
        Check(InPreferences && toast == null, "手动关闭提示不退出偏好设置");
        await Tap("prefsTab4");
        await Tap("pullFF");
        await Tap("pullMerge");
        Check(!walk(Find("prefsNav")).Any(e => e.HasClass("prefsChanged")), "改回原值后清除未保存标记");
        await Tap("pullFF");
        await Tap("savePrefs");
        Check(SavedOn(4) && Disk().Sync.DefaultPull == PullMode.FastForward, "直接在当前页再次保存");
        await Tap("prefsTab2");
        await Tap("templateSelect");
        await Tap("choice", 1);
        Type("  新名称  ", 0, "templateName");
        await Tap("savePrefs");
        Check(
            SavedOn(2) && Disk().Template == 0 && Disk().Templates[1].Name == "新名称" && walk(Find("templateName")).OfType<InputElement>().Single().Value == "新名称",
            "保存后保留非默认模板并清除首尾空格"
        );
        await Tap("closePrefs");
        Check(!InPreferences && CenteredBelowTabs(), "离开偏好设置后全局提示保持原位");
        await capture("home-toast");
        var source = await Repository.Init(Path.Combine(output, "Demo"));
        await source.SetIdentity("林雨", "demo@example.invalid");
        await Open(source.Root);
        await Task.Delay(400);
        var original = (await source.ReadGitSettings()).Local;
        var originalFile = File.ReadAllText(path);
        Settings();
        await Task.Delay(230);
        await Tap("hue1");
        await Tap("avatarCheck");
        await Tap("prefsTab1");
        await capture("initial-git");
        Type("New Author", 0, "repoUser");
        await Tap("ignoreCr");
        await Tap("prefsTab4");
        await Tap("repoPullMerge");
        await Tap("syncTimerCheck");
        Type("31");
        await Tap("prefsTab2");
        Type("https://example.invalid/v1");
        Type("private-session", 1);
        Type("demo-model", 0, "modelPicker");
        await Tap("newTemplate");
        await Tap("defaultCheck");
        await Task.Delay(850);
        Check(
            walk(Find("prefsNav")).Count(e => e.HasClass("prefsChanged")) == 4
                && prefs.Avatars
                && apiKey == ""
                && File.ReadAllText(path) == originalFile
                && (await source.ReadGitSettings()).Local == original,
            "四页同时编辑，停顿、失焦和切页均不写入"
        );
        await Tap("cancelPrefs");
        await Tap("discardPrefs");
        Check(
            !InPreferences
                && prefs.Templates.Count == 3
                && prefs.RepositoryPull(source.Root) == null
                && File.ReadAllText(path) == originalFile
                && (await source.ReadGitSettings()).Local == original,
            "取消丢弃所有页和仓库设置的修改"
        );
        HostWindow!.Resize(new Size(1080, 660));
        await AfterLayout();
        await CheckToastStack(true);
        void ScrollAppearanceTo(bool bottom)
        {
            var panel = Find("appearance");
            var scroller = panel.ScrollController ?? panel.GetScrollContainer();
            if (scroller != null)
                scroller.JumpTo(0, bottom ? scroller.MaxOffset.Y : 0);
        }
        Settings();
        await Task.Delay(230);
        Check(!walk(Root!.RootElement).Any(e => e.HasClass("bar")), "设置页面隐藏仓库操作栏");
        ScrollAppearanceTo(true);
        await Task.Delay(120);
        await Tap("avatarCheck");
        Settings();
        await Task.Delay(160);
        Check(InPreferences && walk(Find("prefsNav")).Any(e => e.HasClass("prefsChanged")) && prefs.Avatars, "再次点击设置后保留头像草稿");
        await Tap("closePrefs");
        Check(InPreferences && Find("cancelDialog").IsFocused && File.ReadAllText(path) == originalFile, "关闭设置前聚焦继续编辑");
        await Key(PhysicalKey.Escape);
        Check(InPreferences && preferencesPrompt == null && walk(Find("prefsNav")).Any(e => e.HasClass("prefsChanged")), "Esc 返回设置并保留草稿");
        await Tap("closePrefs");
        await Tap("discardPrefs");
        Check(!InPreferences && prefs.Avatars && File.ReadAllText(path) == originalFile, "明确放弃后关闭设置");
        Settings();
        await Task.Delay(220);
        Type("#123456");
        await Key(PhysicalKey.Escape);
        await Tap("cancelDialog");
        Check(InPreferences && walk(Find("accentRow")).OfType<InputElement>().Single().Value == "#123456", "Esc 后取消退出保留当前输入");
        await Key(PhysicalKey.Escape);
        await Tap("discardPrefs");
        Check(!InPreferences && File.ReadAllText(path) == originalFile, "确认丢弃不写入");
        void ScrollAiCommitTo(bool bottom)
        {
            var aiPanel = Find("aiCommitPage");
            var scroller = aiPanel.ScrollController ?? aiPanel.GetScrollContainer();
            if (scroller != null)
                scroller.JumpTo(0, bottom ? scroller.MaxOffset.Y : 0);
        }
        Settings();
        await Task.Delay(220);
        double bottom = Find("savePrefs").BoundingRect.Bottom;
        foreach (var tab in new[] { 0, 1, 2, 4, 6, 7 })
        {
            await Tap("prefsTab" + tab);
            var save = Find("savePrefs").BoundingRect;
            var cancel = Find("cancelPrefs").BoundingRect;
            Check(
                Math.Abs(save.Bottom - bottom) < 1
                    && cancel.Right < save.Left
                    && save.Bottom <= Find("prefsSurface").BoundingRect.Bottom
                    && save.Top > Find("prefTitle").BoundingRect.Bottom,
                "最小窗口固定底栏 · " + tab
            );
        }
        await Tap("prefsTab4");
        var panel = Find("syncSettings");
        var scroll = panel.ScrollController ?? panel.GetScrollContainer()!;
        scroll.JumpTo(0, scroll.MaxOffset.Y);
        await Task.Delay(200);
        Check(Math.Abs(Find("savePrefs").BoundingRect.Bottom - bottom) < 1, "滚动同步页时底部按钮不移动");
        await Tap("syncTimerCheck");
        await Tap("pullRebase");
        await Tap("repoPullMerge");
        Type("9999");
        await Tap("prefsTab0");
        ScrollAppearanceTo(true);
        await Task.Delay(120);
        await Tap("avatarCheck");
        await Rejected("1440", 4);
        await capture("invalid");
        Check(CenteredBelowTabs(), "小窗口打开仓库后错误提示仍在标签栏下方居中");
        Type("31");
        await Tap("prefsTab1");
        Type("Editor", 0, "repoUser");
        Type("unfinished@", 0, "repoEmail");
        await Tap("ignoreCr");
        await Tap("prefsTab2");
        ScrollAiCommitTo(true);
        await Task.Delay(120);
        await Tap("newTemplate");
        Type(prefs.Templates[0].DisplayName, 0, "templateName");
        await Tap("defaultCheck");
        await Rejected("模板名称重复", 2);
        Type("团队模板", 0, "templateName");
        Type("按以下差异编写说明", 0, "promptEditor");
        ScrollAiCommitTo(false);
        await Task.Delay(120);
        Type("https://example.invalid/v1");
        Type("private-session", 1);
        await Rejected("模型", 2);
        Type("demo-model", 0, "modelPicker");
        await Tap("prefsTab0");
        await Rejected("邮箱", 1);
        Check(File.ReadAllText(path) == originalFile && (await source.ReadGitSettings()).Local == original, "有校验错误时，其他页及 Git 身份均不写入");
        Type("editor@example.invalid", 0, "repoEmail");
        await Tap("prefsTab2");
        await capture("compact-ai-top");
        ScrollAiCommitTo(true);
        await Task.Delay(120);
        await capture("compact-templates");
        await Tap("prefsTab0");
        await capture("compact-appearance");
        await Tap("savePrefs");
        var saved = Disk();
        Check(
            SavedOn(0)
                && !saved.Avatars
                && saved.Sync is { FetchMinutes: 31, DefaultPull: PullMode.Rebase }
                && saved.RepositoryPull(source.Root) == PullMode.Merge
                && saved.IgnoreCrAtEol
                && saved.Template == 3
                && saved.Templates[3].Name == "团队模板"
                && saved.Templates[3].Prompt == "按以下差异编写说明"
                && saved.Model == "demo-model"
                && saved.ApiBase == "https://example.invalid/v1"
                && (await source.ReadGitSettings()).Local is { UserName: "Editor", Email: "editor@example.invalid" },
            "从外观页一次保存四个分类并重新读取"
        );
        Check(apiKey == "private-session" && !File.ReadAllText(path).Contains(apiKey), "密钥仅保留在当前会话");
        await capture("compact-success");
        Check(CenteredBelowTabs(), "保存成功和保存失败出现在同一位置");
        await Tap("prefsTab1");
        Type("Second Editor", 0, "repoUser");
        await Tap("savePrefs");
        Check(SavedOn(1) && (await source.ReadGitSettings()).Local.UserName == "Second Editor", "连续修改 Git 身份使用上次保存的值");
        Type("Editor", 0, "repoUser");
        await Tap("prefsTab2");
        await Tap("savePrefs");
        Check(SavedOn(2) && (await source.ReadGitSettings()).Local.UserName == "Editor", "可以改回第一次保存的 Git 身份");
        Type("https://other.invalid/v1");
        await Tap("cancelPrefs");
        await Tap("discardPrefs");
        Check(apiKey == "private-session" && prefs.ApiBase == saved.ApiBase, "取消切换地址不会更换会话密钥");
        Settings();
        await Task.Delay(220);
        Type("#16805F");
        await Key(PhysicalKey.KeyS, KeyModifiers.Control);
        Check(SavedOn(0) && Disk().Accent == "#16805F", "输入框内 Ctrl+S 统一保存");
        await Tap("prefsTab1");
        Type("Temporary", 0, "repoUser");
        await Tap("prefsTab0");
        ScrollAppearanceTo(true);
        await Task.Delay(120);
        await Tap("avatarCheck");
        try
        {
            Environment.SetEnvironmentVariable("BEAUTYGIT_SETTINGS", Path.Combine(path, "bad.json"));
            await Rejected("无法保存设置", 0);
            Check(!prefs.Avatars && !Disk().Avatars && (await source.ReadGitSettings()).Local.UserName == "Editor", "设置文件写入失败时恢复仓库身份，保留原配置");
        }
        finally
        {
            Environment.SetEnvironmentVariable("BEAUTYGIT_SETTINGS", path);
        }
        await Tap("savePrefs");
        Check(SavedOn(0) && Disk().Avatars && (await source.ReadGitSettings()).Local.UserName == "Temporary", "写入失败后可以保留草稿并原地重试");
        await Task.Delay(2600);
        Check(toast == null && InPreferences, "提示自动消失，设置页保持打开");
        await Tap("prefsTab1");
        await Tap("ignoreCr");
        // Only the repository reload runs Git for this change. Fail it after writing the profile.
        var count = Environment.GetEnvironmentVariable("GIT_CONFIG_COUNT");
        try
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", "invalid");
            await Tap("savePrefs");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", count);
        }
        Check(
            InPreferences
                && !Disk().IgnoreCrAtEol
                && toast?.Kind == ToastKind.Warning
                && toast.Details?.Contains("仓库刷新失败") == true
                && CenteredBelowTabs()
                && !walk(Find("prefsNav")).Any(e => e.HasClass("prefsChanged")),
            "设置已保存但刷新失败时显示警告，保留已保存的值"
        );
        await capture("toast-warning");
        await Tap("ignoreCr");
        await Tap("savePrefs");
        Check(SavedOn(1) && Disk().IgnoreCrAtEol, "刷新恢复后可以继续保存");
        await Tap("cancelPrefs");
        Settings();
        await Task.Delay(220);
        Type("invalid");
        await Tap("closePrefs");
        await Rejected("#RRGGBB", 0, "saveAndExitPrefs");
        Check(InPreferences && preferencesPrompt == null && walk(Find("accentRow")).OfType<InputElement>().Single().Value == "invalid", "保存校验失败后保留原输入");
        Type("#238067");
        await Tap("closePrefs");
        await Tap("saveAndExitPrefs");
        Check(!InPreferences && Disk().Accent == "#238067", "保存并退出在写入成功后才关闭设置");
        Settings();
        await Task.Delay(210);
        ScrollAppearanceTo(true);
        await Task.Delay(120);
        await Tap("avatarCheck");
        await Tap("prefsTab1");
        Type("Not saved", 0, "repoUser");
        HostWindow!.Close();
        await Task.Delay(220);
        Check(InPreferences && Find("cancelDialog").IsFocused, "关闭窗口前保护设置草稿");
        await Tap("cancelDialog");
    }
}
#endif
