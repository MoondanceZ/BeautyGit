#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckDropdowns(Func<Element, IEnumerable<Element>> walk, Func<string, Task> capture, Action<bool, string> check)
    {
        Element[] All(string cls) => walk(Root!.RootElement).Where(e => e.HasClass(cls)).ToArray();
        Element Find(string cls) => All(cls).FirstOrDefault() ?? throw new Exception($"Missing {cls} in {title}");
        long time = Environment.TickCount64;
        async Task Tap(string cls, int index = 0)
        {
            var point = All(cls)[index].BoundingRect.Center;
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
            await Task.Delay(220);
        }
        async Task Key(PhysicalKey key)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, KeyModifiers.None, false, 0, TimeSpan.FromMilliseconds(time += 45)), key.ToString());
            await Task.Delay(200);
        }
        async Task OpenList(string trigger, string field, string photo)
        {
            var frame = Find("modal").BoundingRect;
            var bounds = Find(field).BoundingRect;
            await Tap(trigger);
            await capture(photo);
            var box = Find("dropdownPanel").BoundingRect;
            var rows = All("choice");
            check(
                Math.Abs(bounds.Left - box.Left) < 1
                    && Math.Abs(bounds.Right - box.Right) < 1
                    && Math.Abs(bounds.Top - Find(field).BoundingRect.Top) < 1
                    && Find("modal").BoundingRect == frame
                    && (box.Top >= bounds.Bottom + 4 || box.Bottom <= bounds.Top - 4),
                photo + " · 弹层等宽对齐，表单位置和高度不变"
            );
            check(
                rows.Length >= 2
                    && rows[1].BoundingRect.Top - rows[0].BoundingRect.Bottom >= 3
                    && rows[0].BoundingRect.Height < 43
                    && rows.Count(row => row.HasClass("chosen")) == 1,
                photo + " · 选项间距和选中状态"
            );
        }
        PullDialog();
        await Task.Delay(240);
        await OpenList("remoteChoice", "remoteChoice", "remote");
        await Tap("planRefs");
        check(dropdown == Dropdown.None && dialog != null, "点击空白收起");
        await Tap("remoteChoice");
        await Key(PhysicalKey.Tab);
        check(dropdown == Dropdown.None && walk(Find("destinationInput")).OfType<InputElement>().Single().IsFocused, "Tab 离开下拉框时收起列表，焦点移到下一个输入框");
        await OpenList("pickDestination", "destinationInput", "branch");
        var search = walk(Find("opPicker")).OfType<InputElement>().Single();
        search.Focus();
        Root!.Input.DispatchTextInput("search");
        await Task.Delay(250);
        check(All("remoteChoiceRow").Length == 1, "搜索结果保留在弹层内");
        await Tap("remoteChoiceRow");
        check(dropdown == Dropdown.None && walk(Find("destinationInput")).OfType<InputElement>().Single().Value == "feature/search", "分支选中回填");
        await Tap("pickDestination");
        walk(Find("opPicker")).OfType<InputElement>().Single().Focus();
        await Key(PhysicalKey.Escape);
        check(dropdown == Dropdown.None && dialog != null && All("dropdownPanel").Length == 0 && Find("pickDestination").IsFocused, "搜索框中按 Esc 只收起下拉，焦点回到选择按钮");
        Dismiss();
        PushCurrent();
        await Task.Delay(240);
        await OpenList("localSource", "localSource", "local");
        int other = Array.FindIndex(All("localOption"), option => !option.HasClass("chosen"));
        await Tap("localOption", other);
        check(
            dropdown == Dropdown.None
                && dialog != null
                && Find("localSource").IsFocused
                && walk(Find("destinationInput")).OfType<InputElement>().Single().Value == data!.OrderedBranches.ElementAt(other),
            "切换本地分支后更新推送目标，焦点回到下拉框"
        );
        Dismiss();
        LfsMenu(
            new Change("assets/icon.png", ' ', 'M'),
            false,
            (key, _, _, action, _, _) =>
            {
                if (key == "lfsLock")
                    action();
            },
            () => { }
        );
        await Task.Delay(250);
        await OpenList("remoteChoice", "remoteChoice", "lfs");
        await Tap("remoteOption", 1);
        check(dropdown == Dropdown.None && dialog != null && title == "Git LFS 锁定", "只选择 LFS 远程，未执行锁定");
        Dismiss();
        for (int i = 0; i < 10; i++)
            projects.Set(null, "项目组 " + (i + 1), i % Shapes.Length, i % Colors.Length, []);
        HostWindow!.Resize(new Size(1080, 660));
        RepoEditor(repo!.Root, true);
        await Task.Delay(350);
        await OpenList("projectChoice", "projectChoice", "projects");
        var list = Find("dropdownPanel");
        var scroll = list.ScrollController ?? list.GetScrollContainer()!;
        scroll.JumpTo(0, scroll.MaxOffset.Y);
        await Task.Delay(260);
        var last = All("projectOption").Last().BoundingRect;
        check(scroll.MaxOffset.Y > 0 && last.Bottom <= list.BoundingRect.Bottom && last.Top >= list.BoundingRect.Top, "长列表可滚动到未分组");
        await Tap("projectOption", 9);
        check(dropdown == Dropdown.None && projects.For(repo.Root) == null, "项目选择需保存才生效");
        Dismiss();
    }
}
#endif
