#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckTemplatePicker(string output, Func<Element, IEnumerable<Element>> walk, Func<string, Task> capture, bool compact = false)
    {
        Element[] Controls(string cls) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ToArray();
        Element Find(string cls) => Controls(cls).First();
        InputElement Name() => walk(Find("templateName")).OfType<InputElement>().Single();
        bool Closed() => InPreferences && Controls("templateChoices").Length == 0;
        void Check(bool ok, string label)
        {
            if (!ok)
                throw new InvalidOperationException(label + " / " + title + " / " + error);
            File.AppendAllText(Path.Combine(output, "templates.log"), (compact ? "小窗口 · " : "常规窗口 · ") + label + "\n");
        }
        var time = Environment.TickCount64;
        async Task Tap(Point point)
        {
            time += 700;
            foreach (var type in new[] { RawPointerEventType.Down, RawPointerEventType.Up })
            {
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
            }
            await Task.Delay(150);
        }
        var aiPanel = Find("aiCommitPage");
        var aiScroll = aiPanel.ScrollController ?? aiPanel.GetScrollContainer();
        if (aiScroll != null && aiScroll.MaxOffset.Y > 0)
        {
            aiScroll.JumpTo(0, aiScroll.MaxOffset.Y);
            await Task.Delay(150);
        }
        var button = Find("templateSelect").BoundingRect;
        var name = Name().BoundingRect;
        var check = Find("defaultCheck").BoundingRect;
        bool Aligned(Rect rect) => Math.Abs(button.Left - rect.Left) < 1 && Math.Abs(button.Right - rect.Right) < 1;
        Check(
            Math.Abs(button.Center.Y - name.Center.Y) < 1
                && Math.Abs(check.Center.Y - name.Center.Y) < 1
                && name.Left > button.Right
                && check.Left > name.Right
                && Math.Abs(button.Height - name.Height) < 1,
            "选择框、名称框和默认开关在同一行对齐"
        );
        void CheckExample(string expected, string label)
        {
            var sample = Find("commitExample");
            var message = Find("commitExampleMessage");
            Check(
                message.TextContent == expected
                    && Find("promptCard").BoundingRect.Bottom <= sample.BoundingRect.Top
                    && Find("promptCardFoot").BoundingRect.Bottom <= sample.BoundingRect.Top
                    && message.BoundingRect.Right <= sample.BoundingRect.Right + 1
                    && message.BoundingRect.Bottom <= sample.BoundingRect.Bottom + 1
                    && sample.BoundingRect.Bottom < Find("savePrefs").BoundingRect.Top,
                label
            );
        }
        CheckExample(prefs.Templates[prefs.Template].Example(prefs.CommitLanguage).Message, "提交示例位于提示词和变量栏下方");
        var before = Name().Value;
        await Tap(button.Center);
        var hover = Controls("choice")[1].BoundingRect.Center;
        Root!.Input.DispatchPointer(
            new RawPointerEvent(
                RawPointerEventType.Move,
                PointerType.Mouse,
                1,
                hover,
                PointerButtons.None,
                PointerButtons.None,
                KeyModifiers.None,
                TimeSpan.FromMilliseconds(time += 50),
                0,
                0,
                0,
                false
            )
        );
        await capture(compact ? "compact-select" : "select");
        var list = Find("templateChoices").BoundingRect;
        var rows = Controls("choice").Select(e => e.BoundingRect).ToArray();
        Check(Aligned(list) && list.Top - button.Bottom >= 4 && rows.Length >= 3 && rows.Zip(rows.Skip(1), (a, b) => b.Top - a.Bottom).All(g => g >= 3), "列表等宽，选项留有间距");
        await Tap(new Point(rows[0].Center.X, (rows[0].Bottom + rows[1].Top) / 2));
        Check(!Closed() && Name().Value == before, "点击选项间隙不误选、不收起");
        var header = Find("prefsContent").BoundingRect;
        await Tap(new Point(header.Center.X, Find("prefTitle").BoundingRect.Center.Y));
        Check(Closed() && Name().Value == before, "点击外部空白收起，保留当前模板");
        await Tap(button.Center);
        await Tap(button.Center);
        Check(Closed(), "重复点击选择框收起");
        await Tap(button.Center);
        await Tap(Find("promptEditor").BoundingRect.Center);
        Check(Closed() && walk(Find("promptEditor")).OfType<InputElement>().Single().IsFocused, "点击编辑器收起并获得焦点");
        await Tap(button.Center);
        foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
            Root!.Input.DispatchKey(new RawKeyEvent(type, PhysicalKey.Escape, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(time += 30)), "Escape");
        await Task.Delay(150);
        Check(Closed(), "Esc 只收起下拉列表");
        await Tap(button.Center);
        await Tap(rows[2].Center);
        Check(Closed() && Name().Value == prefs.Templates[2].DisplayName, "点击下拉底部选项切换模板");
        CheckExample(prefs.Templates[2].Example(prefs.CommitLanguage).Message, "详细示例完整显示");
        Check(Find("commitExampleMessage").BoundingRect.Height >= 75, "标题、空行和两项正文分行显示");
        await capture(compact ? "compact-detailed-example" : "detailed-example");
        await Tap(Find("templateSelect").BoundingRect.Center);
        await Tap(Controls("choice")[1].BoundingRect.Center);
        Check(Closed() && Name().Value == prefs.Templates[1].DisplayName, "点击选项切换名称并收起");
        CheckExample(prefs.Templates[1].Example(prefs.CommitLanguage).Message, "单行模板同步更新示例");
        if (!compact)
            await capture("selected");
        await Tap(Find("templateSelect").BoundingRect.Center);
        await Tap(Find("promptPreview").BoundingRect.Center);
        // A preview with real staged files must finish reading the compact diff first.
        for (var i = 0; i < 100 && Controls("promptDisplay").Length == 0; i++)
            await Task.Delay(50);
        Check(Closed() && Controls("promptDisplay").Length == 1, "点击列表外的预览按钮直接生效");
        CheckExample(prefs.Templates[1].Example(prefs.CommitLanguage).Message, "预览提示词时保留相同的提交示例");
        await Tap(Find("promptPreview").BoundingRect.Center);
    }
}
#endif
