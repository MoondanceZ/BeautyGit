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
        await FileRow("src");
        await FileRow("src/Hubs");
        await FileRow(name);
        InputElement Input() => (InputElement)Find("localInput");
        void Type(string value)
        {
            var field = Input();
            field.Focus();
            field.SetSelectionRange(field.Value.Length, field.Value.Length);
            Root!.Input.DispatchTextInput(value);
        }
        Check(editor?.Text == initial && Input().HighlightSpans?.Count > 0, "打开文件、语法高亮");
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
        Check(Input().SelectedText == "AdminHub", "Ctrl+F 查找");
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
        Input().Focus();
        Input().SetSelectionRange(0, 0);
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
        Check(explorers[source.Root].Index == null, "离开文件树后释放索引");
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
        await Task.Delay(180);
        Check(walk(Find("explorerList")).Count(e => e.HasClass("explorerFile")) == 1, "跨目录按路径筛选");
        File.WriteAllText(path, "// " + string.Concat(Enumerable.Repeat("中文行和长文本测试 ", 24)) + "\n// next\n");
        await FileRow(name);
        await capture("wrap");
        var numbers = walk(Find("editorGutter")).Where(e => e.HasClass("lineIndex")).ToArray();
        Check(numbers[1].BoundingRect.Top - numbers[0].BoundingRect.Top > 60, "长行自动折行并预留行号高度");
        await click("editorDiff", 0);
        Check(editor == null && InWork && picked?.Path == name, "打开工作区差异");
        var dense = string.Concat(Enumerable.Repeat("int count = 42;\n", 600));
        File.WriteAllText(path, dense);
        OpenDocument(name);
        await Task.Delay(350);
        Check(Input().Value == dense && Input().HighlightSpans?.Count is null or 0, "高密度代码跳过高开销着色");
        await click("editorBack", 0);
        var longText = new string('a', 24 * 1024 - 1) + "🎉" + new string('b', 70000) + "正文末尾";
        File.WriteAllText(path, longText);
        OpenDocument(name);
        await Task.Delay(350);
        Check(editor!.Pages > 2 && Input().Value == longText[..longText.IndexOf("🎉", StringComparison.Ordinal)], "长行分段不拆开代理对");
        var first = Input().Value;
        Type("A");
        await click("nextSection", 0);
        Check(Input().Value.StartsWith("🎉", StringComparison.Ordinal), "下一段保留完整字符");
        Type("B");
        var expected = longText.Insert(first.Length + 24 * 1024, "B").Insert(first.Length, "A");
        await click("prevSection", 0);
        Check(Input().Value == first + "A" && File.ReadAllText(path) == longText, "跨段保留手动保存草稿");
        await capture("sections");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root!.Input.DispatchTextInput("正文末尾");
        await Key(PhysicalKey.Enter);
        Check(Input().SelectedText == "正文末尾", "全文查找跳到末段");
        await Key(PhysicalKey.Escape);
        await Key(PhysicalKey.Home, KeyModifiers.Control);
        Check(editor.Page == 0, "Ctrl+Home 回到首段");
        await Key(PhysicalKey.End, KeyModifiers.Control);
        Check(editor.Page == editor.Pages - 1, "Ctrl+End 跳到末段");
        Type("C");
        await Key(PhysicalKey.KeyS, KeyModifiers.Control);
        Check(!editor.Dirty && File.ReadAllText(path) == expected + "C", "保存多段编辑且不丢失中间文本");
        await Key(PhysicalKey.KeyF, KeyModifiers.Control);
        Root!.Input.DispatchTextInput("A🎉");
        await Key(PhysicalKey.Enter);
        Check(Input().SelectedText == "A🎉" && editor.Text == expected + "C" && !editor.Dirty, "跨段查找选中完整结果且不改变原文");
        await Key(PhysicalKey.Escape);
        await click("editorBack", 0);
    }
}
#endif
