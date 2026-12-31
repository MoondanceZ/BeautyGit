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
        File.WriteAllText(source.WorkPath("src/Startup.cs"), "// startup\n");
        var initial = "using System;\n\nnamespace Aurora.Hubs;\n\npublic class AdminHub\n{\n    // 工作区文件\n    public string Name => \"Aurora\";\n}\n";
        File.WriteAllText(path, initial);
        await source.Stage(null);
        await source.Commit("初始化项目");
        File.WriteAllText(source.WorkPath("src/Hubs/ChatHub.cs"), "// new\n");
        await Open(source.Root);
        HostWindow!.Resize(new Size(1440, 900));
        await Task.Delay(400);
        await click("showFiles", 0);
        var tree = explorers[source.Root];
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
        await capture("editor");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root!.Input.DispatchTextInput("AdminHub");
        await Key(PhysicalKey.Enter);
        Check(Input().GetSelection() is { } selection && selection.EndColumn - selection.StartColumn == 8, "Ctrl+F 查找");
        await Key(PhysicalKey.Escape);
        await click("editorBack", 0);
        PreferencesPage(0);
        await Task.Delay(300);
        var appearance = Find("appearance");
        var scroll = appearance.ScrollController ?? appearance.GetScrollContainer()!;
        scroll.JumpTo(0, Math.Clamp(Find("saveChoices").BoundingRect.Top - appearance.BoundingRect.Top - 105, 0, scroll.MaxOffset.Y));
        await capture("settings");
        await click("editorSaveManual", 0);
        await Key(PhysicalKey.KeyS, KeyModifiers.Control);
        Check(prefs.EditorSave == FileSaveMode.Manual && Preferences.Load(SettingsPath).EditorSave == FileSaveMode.Manual, "设置页保存手动模式");
        if (InPreferences)
            Dismiss();
        HostWindow.Resize(new Size(1080, 660));
        await Task.Delay(400);
        await FileRow(name);
        Input().FocusEditor();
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
        await click("showRefs", 0);
        await click("discardDocument", 0);
        Check(editor == null && !ExplorerVisible && File.ReadAllText(path) == saved + "c", "放弃修改并返回分支");
        Check(tree.Children.Count == 0 && tree.Matches == null, "离开文件树释放缓存");
        prefs.EditorSave = FileSaveMode.OnBlur;
        await click("showFiles", 0);
        await FileRow(name);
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
        var search = walk(Find("explorerFilter")).OfType<InputElement>().Single();
        search.Focus();
        Root!.Input.DispatchTextInput("hubs/admin");
        await Ready();
        Check(walk(Find("explorerList")).Count(e => e.HasClass("explorerFile")) == 1, "跨目录按路径筛选");
        File.WriteAllText(path, "// " + string.Concat(Enumerable.Repeat("中文行和长文本测试 ", 24)) + "\n// next\n");
        await FileRow(name);
        await capture("wrap");
        Check(Input().WordWrap && Input().ShowLineNumbers && editor!.Buffer!.LineCount == 3, "长行折行与行号");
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
        view.SetPosition(new(99998, 1), "test");
        view.RevealLineInCenter(99998);
        await Task.Delay(400);
        Check(buffer.LineCount == 100001 && view.GetLineTokenSpans(99998, true).Select(t => t.Foreground).Distinct().Count() > 1, "十万行代码末尾保留语法高亮");
        await capture("long");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root!.Input.DispatchTextInput("missingMarker");
        Check(editor.NoMatches, "长文档查找提示无匹配");
        Type("missing");
        Type("Marker");
        Check(editor.FindRefresh != null, "查找栏打开时连续编辑延后扫描全文");
        await Task.Delay(460);
        Check(editor.FindRefresh == null && !editor.NoMatches, "停止输入后重新检查匹配");
        await Key(PhysicalKey.Escape);
        await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        if (editor.Dirty)
            await Key(PhysicalKey.KeyZ, KeyModifiers.Control);
        Check(!editor.Dirty && editor.Text == code, "关闭查找并撤销长文档输入");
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
