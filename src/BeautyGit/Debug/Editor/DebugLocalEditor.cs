#if DEBUG
namespace BeautyGit;

public sealed partial class MainPage
{
    async Task CheckLocalEditor(string output, Func<string, int, Task> click, Func<string, Task> capture, Func<Element, IEnumerable<Element>> walk)
    {
        void Check(bool ok, string label)
        {
            if (!ok)
                throw new Exception(label + " / " + editor?.Error + " / " + error);
            File.AppendAllText(Path.Combine(output, "checks.log"), label + "\n");
        }
        Element Find(string css) => walk(Root!.RootElement).First(e => e.HasClass(css));
        async Task Key(PhysicalKey key, KeyModifiers mods = KeyModifiers.None)
        {
            foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
                Root!.Input.DispatchKey(new RawKeyEvent(type, key, mods, false, 0, TimeSpan.FromMilliseconds(Environment.TickCount64)), key.ToString().Replace("Key", ""));
            await Task.Delay(170);
            if (mods == KeyModifiers.Control && key is PhysicalKey.KeyF or PhysicalKey.KeyH && editor is { Finding: true } active)
            {
                var field = active.Replacing && active.Query.Length > 0 ? active.Replace : active.Find;
                for (var i = 0; i < 40 && field.Current?.IsFocused != true; i++)
                    await Task.Delay(25);
                if (field.Current?.IsFocused != true)
                    throw new Exception("查找或替换输入框未获得焦点");
            }
        }
        async Task FileRow(string path)
        {
            for (var i = 0; i < 50; i++)
            {
                var item = walk(Root!.RootElement).FirstOrDefault(e => e.HasClass("explorerItem") && e.AriaLabel == path);
                if (item != null)
                {
                    Root!.Input.DispatchClick(item);
                    await Task.Delay(200);
                    return;
                }
                await Task.Delay(80);
            }
            throw new Exception("Missing: " + path);
        }
        var source = await Repository.Init(Path.Combine(output, "Aurora.Web"));
        await source.SetIdentity("林雨", "dev@example.invalid");
        const string name = "src/Hubs/AdminHub.cs";
        var path = source.WorkPath(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(source.WorkPath("README.md"), "# Aurora\n");
        File.WriteAllText(source.WorkPath("src/Startup.cs"), "// startup\n// Aurora.Web\n");
        var initial = "using System;\n\nnamespace Aurora.Hubs;\n\npublic class AdminHub\n{\n    // 工作区文件\n    public string Name => \"Aurora\";\n}\n";
        File.WriteAllText(path, initial.Replace("public class", "internal class"));
        await source.Stage(null);
        await source.Commit("初始化项目");
        File.WriteAllText(path, initial);
        await source.Stage(null);
        await source.Commit("公开 AdminHub 类型");
        File.WriteAllText(source.WorkPath("src/Hubs/ChatHub.cs"), "// new\n// Aurora.Web\n");
        Directory.CreateDirectory(source.WorkPath("src2"));
        File.WriteAllText(source.WorkPath("src2/Other.cs"), "// sibling\n");
        await Open(source.Root);
        HostWindow!.Resize(new Size(1440, 900));
        await Task.Delay(400);
        await Key(PhysicalKey.KeyF, KeyModifiers.Control | KeyModifiers.Shift);
        var tree = explorers[source.Root];
        async Task Scanned()
        {
            for (var i = 0; i < 100 && tree.Content?.Read != null; i++)
                await Task.Delay(60);
            await Task.Delay(120);
        }
        await Scanned();
        Check(tree.Content?.Find.Current?.IsFocused == true, "历史页 Ctrl+Shift+F 聚焦工作目录搜索");
        Root!.Input.DispatchTextInput("Aurora.Web");
        await Scanned();
        Check(tree.Content!.Results is { Count: 2, Files.Count: 2 }, "搜索已跟踪和未跟踪的文件");
        Check(walk(Find("workspaceHits")).Count(e => e.HasClass("workspaceMatch")) == 2, "搜索结果高亮匹配片段");
        await click("collapseFolders", 0);
        Check(tree.Content.Collapsed.Count == 2 && tree.Loading == null, "全部折叠搜索结果不重读文件树");
        await click("collapseFolders", 0);
        Check(tree.Content.Collapsed.Count == 0, "全部展开搜索结果");
        await capture("workspace-find");
        await click("workspaceGroup", 0);
        Check(walk(Find("workspaceHits")).Count(e => e.HasClass("workspaceMatch")) == 1, "按文件折叠搜索结果");
        await click("workspaceGroup", 0);
        await click("workspaceHit", 0);
        Check(editor?.Marks?.Count == 1, "跨文件结果在打开的正文中高亮");
        Check(editor?.View?.GetSelection() is { StartLineNumber: 2, EndLineNumber: 2, StartColumn: 4, EndColumn: 14 }, "点击结果打开文件并选中匹配");
        await Key(PhysicalKey.KeyG, KeyModifiers.Control);
        Check(editor!.LineInput.Current?.IsFocused == true, "正文按 Ctrl+G 聚焦行号输入框");
        await Key(PhysicalKey.Escape);
        Check(!editor.SearchPanelOpen && tree.Content.Results?.Count == 2, "取消跳转保留跨文件搜索结果");
        await Key(PhysicalKey.KeyH, KeyModifiers.Control | KeyModifiers.Shift);
        await Scanned();
        Check(tree.Content.Replacing && tree.Content.Replace.Current?.IsFocused == true, "编辑器内 Ctrl+Shift+H 聚焦跨文件替换");
        await Key(PhysicalKey.KeyP, KeyModifiers.Alt);
        Check(tree.Content.PreserveCase, "Alt+P 启用保留大小写");
        await Key(PhysicalKey.KeyP, KeyModifiers.Alt);
        Root.Input.DispatchTextInput("Aurora.App");
        await capture("workspace-replace");
        await click("workspaceAll", 0);
        await click("cancelDialog", 0);
        Check(editor!.Text.Contains("Aurora.Web") && File.ReadAllText(source.WorkPath("src/Startup.cs")).Contains("Aurora.Web"), "取消批量替换不写入");
        await click("workspaceAll", 0);
        await click("applyDialog", 0);
        await Scanned();
        Check(
            tree.Content.Results?.Count == 0 && editor?.Text.Contains("Aurora.App") == true && File.ReadAllText(source.WorkPath("src/Startup.cs")).Contains("Aurora.App"),
            "跨文件替换刷新已打开文档和匹配列表"
        );
        await Key(PhysicalKey.Escape);
        Check(tree.Content?.Query == "" && ExplorerVisible, "Esc 返回文件树");
        await click("editorBack", 0);
        await click("nav-history", 0);
        Check(!ExplorerVisible, "返回提交历史显示分支");
        Check(Find("headFolder").TextContent == source.Name && Find("headBranch").TextContent == data!.Branch, "左上角分别显示仓库文件夹与当前分支");
        await capture("repository-heading");
        Settings();
        await Task.Delay(250);
        await click("prefsTab2", 0);
        await capture("settings-ai");
        await click("branchBtn", 0);
        Check(!InPreferences && locatedBranch == data!.Branch && selected >= 0 && data.History[selected].Id == data.Head, "设置页点击分支定位当前提交");
        await click("nav-files", 0);
        async Task Ready()
        {
            for (var i = 0; i < 100 && tree.Loading != null; i++)
                await Task.Delay(50);
            await Task.Delay(100);
        }
        await Ready();
        Check(tree.Children.Count == 1 && tree.Children.ContainsKey(""), "首次只加载根目录");
        await FileRow("src");
        await Ready();
        Check(tree.Children.ContainsKey("src") && !tree.Children.ContainsKey("src/Hubs"), "仅加载展开目录的直接子项");
        await FileRow("src");
        Check(tree.Children.Count == 1, "收起目录释放子项");
        void ClickFolder(string folder) => Root!.Input.DispatchClick(walk(Root.RootElement).First(e => e.HasClass("explorerFolder") && e.AriaLabel == folder));
        void FoldAll() => Root!.Input.DispatchClick(Find("collapseFolders"));
        foreach (var width in new[] { 1440, 1080 })
        {
            HostWindow!.Resize(new Size(width, width == 1440 ? 900 : 660));
            await Ready();
            var root = tree.Children[""];
            await FileRow("src");
            await Ready();
            await FileRow("src/Hubs");
            await Ready();
            FoldAll();
            Check(tree.Loading == null && tree.Expanded.Count == 0 && tree.Children.Count == 1 && tree.Children[""] == root, $"{width} 连续全部折叠保留根目录且不发起读取");
            Find("collapseFolders").Focus();
            await Key(PhysicalKey.Enter);
            await Ready();
            Check(tree.Children[""] == root, $"{width} 键盘重复折叠不重读根目录");
            ClickFolder("src");
            var loading = tree.Loading!.Token;
            ClickFolder("src2");
            Check(!loading.IsCancellationRequested, $"{width} 展开相邻目录不打断前一次读取");
            ClickFolder("src");
            Check(loading.IsCancellationRequested, $"{width} 快速收起取消本目录读取");
            await Ready();
            Check(tree.Children[""] == root && !tree.Children.ContainsKey("src") && tree.Children.ContainsKey("src2"), $"{width} 收起不重读根目录且不丢失相邻目录");
            ClickFolder("src");
            FoldAll();
            await Ready();
            Check(tree.Children.Count == 1 && tree.Children[""] == root, $"{width} 全部折叠不接收迟到的目录结果");
            await FileRow("src");
            await Ready();
            ClickFolder("src/Hubs");
            var nested = tree.Loading!.Token;
            ClickFolder("src");
            await Ready();
            Check(nested.IsCancellationRequested && tree.Children.Count == 1 && tree.Children[""] == root, $"{width} 收起父目录取消子目录读取");
            await FileRow("src");
            await Ready();
            Check(tree.Children.ContainsKey("src/Hubs"), $"{width} 重新展开父目录恢复原有子目录");
            Root!.Input.DispatchClick(Find("workspaceRefresh"));
            var refresh = tree.Loading;
            FoldAll();
            Check(refresh != null && tree.Loading == refresh && !refresh.IsCancellationRequested, $"{width} 折叠保留正在进行的手动刷新");
            await Ready();
            Check(tree.Children.Count == 1 && tree.Children[""] != root && tree.Expanded.Count == 0, $"{width} 刷新仅更新仍可见的目录");
        }
        HostWindow!.Resize(new Size(1440, 900));
        var added = source.WorkPath("new-file.txt");
        foreach (var create in new[] { true, false })
        {
            if (create)
                File.WriteAllText(added, "new");
            else
                File.Delete(added);
            bool Updated() => tree.Rows().Any(e => e.Path == "new-file.txt") == create;
            for (var i = 0; i < 100 && !Updated(); i++)
                await Task.Delay(80);
            Check(Updated(), create ? "折叠后自动显示新增文件" : "折叠后自动移除已删除文件");
        }
        await FileRow("src");
        await FileRow("src/Hubs");
        await FileRow(name);
        AwA.Arc.CodeEditor Input() => editor!.View!;
        void Type(string value)
        {
            var field = Input();
            field.FocusEditor();
            field.SetPosition(editor!.Buffer!.GetPositionAt(editor.Buffer.Length), "test");
            Root!.Input.DispatchTextInput(value);
        }
        Check(editor?.Text == initial && Input().GetLineTokenSpans(8, true).Select(t => t.Foreground).Distinct().Count() > 1, "打开文件、语法高亮");
        Check(!Input().StickyScroll, "滚动时不吸顶");
        Input().FocusEditor();
        Input().SetSelection(new(new(5, 1), new(5, 7)), "test");
        async Task RightClickLine(int line)
        {
            var area = Find("editorContext").BoundingRect;
            var point = new Point(area.Left + 80, area.Top + (float)(Input().LineHeightPx * (line - 0.5)));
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
            await Task.Delay(270);
        }
        await RightClickLine(5);
        Check(MenuVisible && Input().GetSelection() is { StartLineNumber: 5, StartColumn: 1, EndColumn: 7 }, "右键菜单保留点击位置的选区");
        await capture("editor-menu");
        await click("cmd-editorFind", 0);
        Check(editor!.Finding && editor.Query == "public" && editor.Find.Current?.IsFocused == true, "右键查找选中文本并聚焦查找框");
        var beforeJump = Input().GetSelection();
        await Key(PhysicalKey.KeyG, KeyModifiers.Control);
        Check(!editor.Finding && editor.LineInput.Current?.IsFocused == true, "Ctrl+G 从查找切换到行号输入");
        foreach (var invalid in new[] { "0", "abc", "999999999999" })
        {
            Root.Input.DispatchTextInput(invalid);
            await Key(PhysicalKey.Enter);
            Check(editor.LineQuery == invalid && Input().GetSelection() == beforeJump, "无效行号保留原选区与输入 " + invalid);
        }
        await Key(PhysicalKey.Escape);
        Check(!editor.SearchPanelOpen && Input().HasTextFocus && Input().GetSelection() == beforeJump, "Esc 取消跳行保留选区与编辑焦点");
        await Key(PhysicalKey.F10, KeyModifiers.Shift);
        await click("cmd-editorGoToLine", 0);
        Check(editor.LineInput.Current?.IsFocused == true, "右键跳转聚焦行号输入框");
        Root.Input.DispatchTextInput("8");
        await capture("line-jump");
        await click("goToLine", 0);
        Check(Input().GetPosition() is { LineNumber: 8, Column: 1 } && Input().HasTextFocus && !editor.Dirty, "右键跳转到行并恢复编辑焦点");
        await Key(PhysicalKey.KeyG, KeyModifiers.Control);
        await Key(PhysicalKey.KeyH, KeyModifiers.Control);
        Check(editor.LineQuery == null && editor.Replacing && editor.Replace.Current?.IsFocused == true, "Ctrl+H 从行号输入切换到替换");
        await Key(PhysicalKey.Escape);
        await Key(PhysicalKey.F10, KeyModifiers.Shift);
        Check(MenuVisible, "Shift+F10 打开编辑菜单");
        await click("cmd-editorSelectAll", 0);
        Check(Input().GetSelection()?.EndLineNumber == editor.Buffer!.LineCount, "右键全选整份文档");
        await Key(PhysicalKey.F10, KeyModifiers.Shift);
        await Key(PhysicalKey.Escape);
        Check(!MenuVisible && !editor.Dirty, "Esc 取消右键菜单不修改文件");
        Input().SetSelection(new(new(5, 1), new(8, 6)), "test");
        await RightClickLine(5);
        await click("cmd-editorLineHistory", 0);
        Check(
            title == "行历史" && Find("fileLogContext").TextContent.Contains("第 5 行") && walk(Find("fileLogList")).Count(e => e.HasClass("historyChoice")) == 2,
            "多行选区使用右键单击行查看所有历史"
        );
        await capture("line-history");
        await Key(PhysicalKey.Escape);
        Check(dialog == null && Input().GetSelection() is { StartLineNumber: 5, EndLineNumber: 8 }, "关闭行历史后原选区不变");
        Input().FocusEditor();
        await Key(PhysicalKey.F10, KeyModifiers.Shift);
        await click("cmd-editorFileHistory", 0);
        Check(title == "文件历史" && Find("fileLogList").TextContent.Contains("公开 AdminHub 类型"), "编辑器菜单打开文件历史");
        await capture("file-history");
        await Key(PhysicalKey.Escape);
        var previousClipboard = Root.Input.Clipboard;
        var clipboard = new AwAUI.Headless.HeadlessClipboard();
        try
        {
            Root.Input.Clipboard = clipboard;
            async Task MenuCommand(string id)
            {
                Input().FocusEditor();
                await Key(PhysicalKey.F10, KeyModifiers.Shift);
                await click("cmd-editor" + id, 0);
            }
            Input().SetSelection(new(new(5, 1), new(5, 7)), "test");
            await MenuCommand("Copy");
            Check(clipboard.Text == "public", "右键复制选区");
            await MenuCommand("Cut");
            Check(editor.Text == initial.Replace("public class", " class"), "右键剪切");
            await MenuCommand("Paste");
            Check(editor.Text == initial, "右键粘贴");
            await MenuCommand("Undo");
            Check(editor.Text != initial, "右键撤销");
            await MenuCommand("Redo");
            Check(editor.Text == initial && !editor.Dirty, "右键重做");
        }
        finally
        {
            Root.Input.Clipboard = previousClipboard;
        }
        Input().SetPosition(new(3, 1), "test");
        Input().SetPosition(new(5, 3), "test");
        for (var i = 0; i < 40 && Input().InlayHintCount == 0; i++)
            await Task.Delay(100);
        Check(editor!.Blame?.Hint is { Position.LineNumber: 5 } hint && hint.Label.Contains("林雨") && Input().InlayHintCount == 1, "光标行仅显示当前提交信息");
        Check(
            Find("explorerPane").BoundingRect.Left >= Find("sidebar").BoundingRect.Right - 1
                && Find("documentPane").BoundingRect.Left >= Find("explorerPane").BoundingRect.Right - 1,
            "分支、文件树与编辑器三栏排列"
        );
        Input().SetPosition(new(8, 4), "test");
        Check(editor.Blame?.Hint?.Position.LineNumber == 8, "相邻行同步显示缓存的追溯信息");
        Input().SetPosition(new(5, 3), "test");
        await capture("blame");
        Type("// a");
        await Task.Delay(625);
        Type("b");
        await Task.Delay(600);
        Check(editor!.Dirty && File.ReadAllText(path) == initial, "停止输入满一秒前不保存");
        await Task.Delay(840);
        var saved = initial + "// ab";
        Check(!editor.Dirty && File.ReadAllText(path) == saved, "连续输入仅保存最后一版");
        for (var i = 0; i < 40 && !data!.Changes.Any(c => c.Path == name); i++)
            await Task.Delay(80);
        Check(data!.Changes.Any(c => c.Path == name && c.Unstaged && !c.Staged), "自动刷新 Git 状态且未暂存");
        for (var i = 0; i < 25 && editor.Blame?.Hint?.Label.Contains("尚未提交") != true; i++)
            await Task.Delay(80);
        Check(editor.Blame?.Hint?.Label.Contains("尚未提交") == true, "修改行不误标为旧提交");
        await capture("editor");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root!.Input.DispatchTextInput("AdminHub");
        await Key(PhysicalKey.Enter);
        Check(Input().GetSelection() is { } selection && selection.EndColumn - selection.StartColumn == 8, "Ctrl+F 查找");
        await capture("find");
        await click("toggleReplace", 0);
        Check(editor.Replacing, "点击展开替换");
        await click("toggleReplace", 0);
        Check(editor.Finding && !editor.Replacing, "再次点击收起替换");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root.Input.DispatchTextInput("[");
        await Key(PhysicalKey.KeyR, KeyModifiers.Alt);
        Check(editor.SearchError != null && editor.Pattern == null, "无效正则提示错误并禁用替换");
        await Key(PhysicalKey.KeyR, KeyModifiers.Alt);
        Check(editor.SearchError == null && editor.NoMatches, "切回普通搜索清除错误");
        await Key(PhysicalKey.Escape);
        await click("editorBack", 0);
        var historyTop = Find("nav-history").BoundingRect.Top;
        var branch = Find("branchBtn").AriaLabel;
        void CheckSettingsBranch()
        {
            var head = Find("branchBtn");
            Check(Find("headFolder").BoundingRect.Bottom <= Find("headBranch").BoundingRect.Top + 1, "仓库和分支分两行显示");
            Check(Find("prefsNav").BoundingRect.Top == Find("prefsTab0").BoundingRect.Top && Find("prefTitle").TextContent == "外观设置", "设置分类顶对齐且只显示内容标题");
            Check(
                head.AriaLabel == branch
                    && Math.Abs(head.BoundingRect.Right - Find("sidebar").BoundingRect.Right) < 1
                    && Math.Abs(Find("nav-history").BoundingRect.Top - historyTop) < 1,
                "设置页保留当前分支并固定导航位置"
            );
            Check(!walk(Root!.RootElement).Any(e => e.HasClass("bar")) && Find("prefsSurface").BoundingRect.Top < head.BoundingRect.Bottom, "设置页右侧不保留工具栏或空行");
        }
        PreferencesPage(0);
        await Task.Delay(300);
        CheckSettingsBranch();
        await capture("settings-branch");
        var appearance = Find("appearance");
        var scroll = appearance.ScrollController ?? appearance.GetScrollContainer()!;
        scroll.JumpTo(0, Math.Clamp(Find("saveChoices").BoundingRect.Top - appearance.BoundingRect.Top - 105, 0, scroll.MaxOffset.Y));
        await capture("settings");
        await click("editorSaveManual", 0);
        await click("branchBtn", 0);
        Check(InPreferences && preferencesPrompt != null, "点击分支时保护未保存的设置");
        await Key(PhysicalKey.Escape);
        Check(InPreferences && preferencesPrompt == null, "取消定位后保留设置草稿");
        await Key(PhysicalKey.KeyS, KeyModifiers.Control);
        Check(prefs.EditorSave == FileSaveMode.Manual && Preferences.Load(SettingsPath).EditorSave == FileSaveMode.Manual, "设置页保存手动模式");
        if (InPreferences)
            Dismiss();
        HostWindow.Resize(new Size(1080, 660));
        await Task.Delay(400);
        historyTop = Find("nav-history").BoundingRect.Top;
        Settings();
        await Task.Delay(250);
        CheckSettingsBranch();
        await capture("settings-branch-compact");
        await Key(PhysicalKey.Escape);
        Check(!InPreferences && Math.Abs(Find("nav-history").BoundingRect.Top - historyTop) < 1, "Esc 关闭设置后导航位置不变");
        await FileRow(name);
        Input().FocusEditor();
        await Key(PhysicalKey.KeyH, KeyModifiers.Control);
        Root!.Input.DispatchTextInput("public");
        Check(editor!.Replacing && editor.Query == "public", "Ctrl+H 打开替换");
        Check(MatchLabel(editor) == "第 1 项，共 2 项" && editor.Marks?.Count == 2, "输入即计数并高亮所有匹配");
        await Key(PhysicalKey.KeyC, KeyModifiers.Alt);
        await Key(PhysicalKey.KeyW, KeyModifiers.Alt);
        await Key(PhysicalKey.KeyR, KeyModifiers.Alt);
        Check(editor.MatchCase && editor.WholeWord && editor.UseRegex, "Alt+C/W/R 切换查找选项");
        await click("findRegex", 0);
        await Key(PhysicalKey.KeyC, KeyModifiers.Alt);
        await Key(PhysicalKey.KeyW, KeyModifiers.Alt);
        Check(!editor.MatchCase && !editor.WholeWord && !editor.UseRegex, "鼠标与快捷键同步");
        var firstHit = editor.MatchAt;
        await Key(PhysicalKey.F3);
        Check(firstHit >= 0 && editor.MatchAt > firstHit, "F3 定位下一处");
        Check(MatchLabel(editor) == "第 2 项，共 2 项", "切换匹配时更新序号");
        await capture("find-next");
        await Key(PhysicalKey.F3, KeyModifiers.Shift);
        Check(editor.MatchAt == firstHit, "Shift+F3 返回上一处");
        editor.Replace.Current!.Focus();
        Root.Input.DispatchTextInput("internal");
        await Task.Delay(160);
        await Task.Delay(1000);
        await capture("replace");
        await click("replaceMatch", 0);
        Check(editor.Text == saved.Replace("public class", "internal class"), "替换一处并定位下一处");
        Check(MatchLabel(editor) == "第 1 项，共 1 项", "替换后更新计数");
        await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        Check(editor.Text == saved, "撤销单次替换");
        await click("replaceAll", 0);
        Check(editor.Text == saved.Replace("public", "internal") && File.ReadAllText(path) == saved, "替换全部遵循手动保存");
        await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        Check(editor.Text == saved && !editor.Dirty, "一次撤销全部替换");
        await Key(PhysicalKey.Enter, KeyModifiers.Control | KeyModifiers.Alt);
        Check(editor.Text == saved.Replace("public", "internal"), "Ctrl+Alt+Enter 全部替换");
        await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        await Key(PhysicalKey.Escape);
        Check(!editor.Finding && !editor.Replacing, "Esc 关闭查找和替换");
        Input().SetSelection(new(new(5, 14), new(5, 22)), "test");
        await Key(PhysicalKey.KeyH, KeyModifiers.Control);
        Check(editor.Query == "AdminHub", "使用选中文本作为查找条件");
        Root.Input.DispatchTextInput("Hub");
        await Key(PhysicalKey.Enter);
        Check(editor.Text == saved.Replace("AdminHub", "Hub"), "回车替换选中内容");
        await Key(PhysicalKey.Escape);
        await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        Check(!editor.Dirty && editor.Text == saved, "关闭替换后恢复原文");
        Input().SetPosition(new(1, 1), "test");
        await Key(PhysicalKey.Tab);
        Check(editor!.Text == "    " + saved, "Tab 插入缩进");
        await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        Check(editor.Text == saved, "撤销缩进");
        Type("c");
        await Task.Delay(1200);
        Check(File.ReadAllText(path) == saved && editor!.Dirty, "手动模式不自动保存");
        await capture("compact");
        await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        Check(editor!.Text == saved, "Ctrl+Z 撤销");
        await Key(PhysicalKey.KeyY, KeyModifiers.Control);
        Check(editor.Text == saved + "c", "Ctrl+Y 重做");
        await FileRow("README.md");
        Check(editor.Prompt, "切换文件时保护草稿");
        await Key(PhysicalKey.Escape);
        Check(editor.Dirty && !editor.Prompt && editor.Path == name, "Esc 取消切换");
        await Key(PhysicalKey.KeyS, KeyModifiers.Control);
        Check(File.ReadAllText(path) == saved + "c" && !editor.Dirty, "Ctrl+S 保存");
        Type("d");
        await click("nav-history", 0);
        await click("discardDocument", 0);
        Check(editor == null && !ExplorerVisible && File.ReadAllText(path) == saved + "c", "放弃修改并返回分支");
        Check(tree.Children.Count == 0 && tree.Matches == null, "离开文件树释放缓存");
        prefs.EditorSave = FileSaveMode.OnBlur;
        await click("nav-files", 0);
        await FileRow(name);
        Check(tree.Content?.Find.Current != null, "文件树直接提供搜索框");
        await click("workspaceToggle", 0);
        await Scanned();
        Root.Input.DispatchTextInput("Aurora.App");
        await Scanned();
        Check(tree.Content?.Results?.Count == 2, "小窗口从路径筛选进入内容搜索");
        tree.Content!.Replace.Current!.Focus();
        Root.Input.DispatchTextInput("Aurora.Site");
        await capture("workspace-compact");
        await click("workspaceSingle", 0);
        await click("applyDialog", 0);
        await Scanned();
        Check(tree.Content.Results?.Count == 1, "仅替换单处匹配");
        await click("workspaceClose", 0);
        Check(tree.Expanded.Contains("src/Hubs") && editor?.Path == name, "退出搜索保留目录与打开文件");
        Type("e");
        await FileRow("README.md");
        Check(File.ReadAllText(path) == saved + "ce" && editor?.Path == "README.md", "失焦保存");
        await FileRow(name);
        prefs.EditorSave = FileSaveMode.Delayed;
        Type("f");
        File.WriteAllText(path, "external");
        await Task.Delay(1300);
        Check(editor!.Conflict && editor.Dirty && File.ReadAllText(path) == "external", "外部修改暂停自动保存");
        await click("reloadDocument", 0);
        await click("discardDocument", 0);
        Check(editor?.Text == "external", "确认后重新加载磁盘文件");
        prefs.EditorSave = FileSaveMode.Manual;
        Type(" modified");
        await Key(PhysicalKey.KeyW, KeyModifiers.Control);
        Check(editor!.Prompt && !home, "关闭仓库前确认未保存内容");
        await click("cancelDialog", 0);
        Check(!editor.Prompt && editor.Dirty, "取消关闭仓库后继续编辑");
        await click("editorBack", 0);
        await click("applyDialog", 0);
        Check(editor == null && File.ReadAllText(path) == "external modified", "保存并离开");
        await click("collapseFolders", 0);
        await click("workspaceDetails", 0);
        var search = walk(Find("explorerFilter")).OfType<InputElement>().First();
        search.Focus();
        Root!.Input.DispatchTextInput("hubs/admin");
        await Ready();
        Check(walk(Find("explorerList")).Count(e => e.HasClass("explorerFile")) == 1, "跨目录按路径筛选");
        File.WriteAllText(path, "// " + string.Concat(Enumerable.Repeat("中文行和长文本测试 ", 24)) + "\n// next\n");
        await FileRow(name);
        await capture("wrap");
        Check(Input().WordWrap && Input().ShowLineNumbers && editor!.Buffer!.LineCount == 3, "长行折行与行号");
        Input().FocusEditor();
        await Key(PhysicalKey.KeyG, KeyModifiers.Control);
        Root.Input.DispatchTextInput("4");
        await Key(PhysicalKey.Enter);
        Check(editor!.LineQuery == "4", "超过文档行数不跳转");
        await capture("line-range");
        Root.Input.DispatchTextInput("2");
        await Key(PhysicalKey.Enter);
        Check(Input().GetPosition() is { LineNumber: 2, Column: 1 } && !editor.Dirty, "小窗口按实际行号跳转，忽略自动折行");
        await Key(PhysicalKey.F10, KeyModifiers.Shift);
        await click("cmd-editorLineHistory", 0);
        Check(
            title == "行历史" && Find("fileLogContext").TextContent.Contains("第 2 行") && Find("fileLogDialog").TextContent.Contains("尚未提交"),
            "小窗口键盘菜单使用光标行，新内容不误报旧历史"
        );
        await capture("line-history-compact");
        await Key(PhysicalKey.Escape);
        await click("editorDiff", 0);
        Check(editor == null && InWork && picked?.Path == name, "打开工作区差异");
        HostWindow.Resize(new Size(1440, 900));
        var code = string.Concat(Enumerable.Range(0, 100000).Select(i => $"public int Value{i} => {i} + 100;\n"));
        File.WriteAllText(path, code);
        OpenDocument(name);
        await Task.Delay(500);
        var buffer = editor!.Buffer!;
        var view = Input();
        view.FocusEditor();
        await Key(PhysicalKey.KeyG, KeyModifiers.Control);
        Root.Input.DispatchTextInput("99998");
        await Key(PhysicalKey.Enter);
        Check(view.GetPosition() is { LineNumber: 99998, Column: 1 } && !editor.SearchPanelOpen && !editor.Dirty, "Ctrl+G 跳至十万行文档末尾附近");
        await Task.Delay(400);
        Check(buffer.LineCount == 100001 && view.GetLineTokenSpans(99998, true).Select(t => t.Foreground).Distinct().Count() > 1, "十万行代码末尾保留语法高亮");
        await capture("long");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root!.Input.DispatchTextInput("missingMarker");
        async Task WaitForMatches()
        {
            for (var i = 0; i < 120 && editor.FindRead != null; i++)
                await Task.Delay(25);
        }
        await WaitForMatches();
        Check(editor.NoMatches, "长文档查找提示无匹配");
        Type("missing");
        Type("Marker");
        Check(editor.FindRefresh != null, "查找栏打开时连续编辑延后扫描全文");
        await Task.Delay(460);
        await WaitForMatches();
        Check(editor.FindRefresh == null && editor.Matches?.Count == 1, "停止输入后重新检查匹配");
        await Key(PhysicalKey.Escape);
        await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        if (editor.Dirty)
            await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        Check(!editor.Dirty && editor.Text == code, "关闭查找并撤销长文档输入");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root.Input.DispatchTextInput("public");
        await WaitForMatches();
        Check(editor.Matches?.Count == 100000 && editor.Marks?.Count is > 0 and < 1537, "十万处匹配精确计数并按视口高亮");
        await Key(PhysicalKey.F3, KeyModifiers.Shift);
        Check(editor.CurrentHit?.Number == 100000, "反向跳转到十万处匹配的最后一处");
        await capture("find-long");
        view.RevealLineInCenter(50000);
        await Task.Delay(450);
        Check(editor.Marks?.Contains(50000) == true, "滚动到文档中间时刷新可见匹配");
        await Key(PhysicalKey.Escape);
        Check(editor.Marks?.Count == 0 && editor.Matches == null, "关闭查找移除高亮与索引");
        view.SetPosition(new(99998, 1), "test");
        view.FocusEditor();
        var client = Root!.Input.TextInputMethod!.Client!;
        client.SetComposition("zhongwen", new(8, 0));
        await Task.Delay(120);
        Check(view.IsImeComposing && !editor.Dirty, "输入法预编辑不写入文档");
        client.Commit("中文");
        await Task.Delay(180);
        Check(!view.IsImeComposing && buffer.GetLineContent(99998).StartsWith("中文public"), "提交中文候选文本");
        await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        Check(!editor.Dirty && editor.Text == code, "长文档撤销恢复原文");
        await Key(PhysicalKey.KeyY, KeyModifiers.Control);
        await Key(PhysicalKey.KeyS, KeyModifiers.Control);
        Check(!editor.Dirty && File.ReadAllText(path) == code.Replace("public int Value99997 ", "中文public int Value99997 "), "长文档重做与完整保存");
        await click("editorBack", 0);
        Check(buffer.IsDisposed, "关闭文件释放编辑器文档");
        var windowsPath = source.WorkPath("Windows.cs");
        File.WriteAllText(windowsPath, "// 示例\r\n");
        OpenDocument("Windows.cs");
        await Task.Delay(350);
        Type("中文");
        await Key(PhysicalKey.KeyS, KeyModifiers.Control);
        Check(File.ReadAllText(windowsPath) == "// 示例\r\n中文", "保留原始 CRLF 并保存中文");
        await click("editorBack", 0);
        var single = new string('a', 4 * 1024 * 1024);
        var singlePath = source.WorkPath("single.txt");
        File.WriteAllText(singlePath, single);
        OpenDocument("single.txt");
        await Task.Delay(450);
        Check(!Input().WordWrap && editor!.Buffer!.Length == single.Length, "恰好 4 MiB 的单行文件完整打开并默认横向滚动");
        Check(Input().Document == editor.Buffer && !editor.Dirty, "长文件使用一份连续文档");
        Type("z");
        await Key(PhysicalKey.KeyS, KeyModifiers.Control);
        Check(editor.Dirty && editor.Error?.Contains("4 MiB") == true && File.ReadAllText(singlePath) == single, "超限保存保留草稿与磁盘原文");
        await click("editorBack", 0);
        await click("discardDocument", 0);
    }
}
#endif
