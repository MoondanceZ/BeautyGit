namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument ShortcutIcon = BranchIcon(
        "M4 5h16a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2M6 9h.2M10 9h.2M14 9h.2M18 9h.2M6 12h.2M10 12h.2M14 12h.2M18 12h.2M9 15h6"
    );
    static readonly (string Id, string Label, string Default)[] Bindings =
    [
        ("history", "提交历史", "Alt+1"),
        ("work", "工作区", "Alt+2"),
        ("stash", "储藏", "Alt+3"),
        ("files", "文件树", "Alt+4"),
        ("fetch", "获取", "Ctrl+Alt+F"),
        ("pull", "拉取选项", "Ctrl+Alt+L"),
        ("push", "推送选项", "Ctrl+Alt+P"),
        ("branch", "新建分支", "Ctrl+Alt+B"),
        ("reflog", "引用日志", "Ctrl+Alt+R"),
        ("recent", "最近提交说明", "Ctrl+Alt+M"),
    ];

    static string Chord(KeyEvent e)
    {
        var key = e.Key.ToUpperInvariant();
        bool control = e.HasPrimaryModifier,
            alt = e.Modifiers.HasFlag(KeyModifiers.Alt);
        if (e.Modifiers.HasFlag(KeyModifiers.AltGraph) || key.Length != 1 || !char.IsAsciiLetterOrDigit(key[0]) || !alt && !control)
            return "";
        return (control ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (e.Modifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : "") + key;
    }

    static readonly HashSet<string> Reserved =
    [
        "Ctrl+W",
        "Ctrl+P",
        "Ctrl+C",
        "Ctrl+V",
        "Ctrl+A",
        "Ctrl+Z",
        "Ctrl+X",
        "Ctrl+Y",
        "Ctrl+E",
        "Ctrl+F",
        "Ctrl+G",
        "Ctrl+S",
        "Ctrl+Shift+C",
        "Ctrl+Shift+D",
        "Ctrl+Shift+B",
        "Ctrl+Shift+T",
        "Ctrl+Shift+F",
        "Ctrl+Shift+H",
    ];

    Node ShortcutSettings(Preferences form, Action<Action> change)
    {
        var panel = Box(
            "scroll grow shortcutSettings",
            Box(
                "line",
                T("点击按键框后按下含 Ctrl 或 Alt 的组合键，退格清除。", "small muted grow wrap"),
                Btn("恢复默认", () => change(form.Shortcuts.Clear), null, "outline resetKeys")
            )
        );
        foreach (var binding in Bindings)
        {
            var key = form.Shortcuts.GetValueOrDefault(binding.Id, binding.Default);
            var button = Hit("btn outline bindKey", () => { }, T(key == "" ? "未设置" : key, "small"));
            button.Key = binding.Id;
            button.AriaLabel = binding.Label + " 快捷键";
            button.OnClick = e =>
            {
                e.StopPropagation();
                e.CurrentTarget?.Focus();
            };
            button.OnKeyDown = e =>
            {
                if (e.Key is "Tab" or "Escape" || e.IsComposing)
                    return;
                e.PreventDefault();
                e.StopPropagation();
                var value = Chord(e);
                if (value == "" && e.Key is not ("Backspace" or "Delete"))
                    return;
                if (value != "" && (Reserved.Contains(value) || Bindings.Any(b => b.Id != binding.Id && form.Shortcuts.GetValueOrDefault(b.Id, b.Default) == value)))
                {
                    Notify(ToastKind.Warning, "此组合键已被占用");
                    return;
                }
                change(() =>
                {
                    if (value == binding.Default)
                        form.Shortcuts.Remove(binding.Id);
                    else
                        form.Shortcuts[binding.Id] = value;
                });
            };
            panel.Children.Add(Box("line keyRow", T(binding.Label, "small grow"), button));
        }
        return panel;
    }

    bool CustomKey(KeyEvent e)
    {
        if (dialog != null || home || repo == null || merge != null || e.IsComposing || e.IsRepeat)
            return false;
        var key = Chord(e);
        if (key == "" || Reserved.Contains(key))
            return false;
        var id = Bindings.FirstOrDefault(b => prefs.Shortcuts.GetValueOrDefault(b.Id, b.Default) == key).Id;
        if (id == null)
            return false;
        e.PreventDefault();
        e.StopPropagation();
        if (tabRead != null)
            return true;
        if (id is "history" or "work" or "stash" or "recent" && LeaveDocument(() => InvokeShortcut(id)))
            return true;
        InvokeShortcut(id);
        return true;
    }

    void InvokeShortcut(string id)
    {
        if (repo == null || home)
            return;
        if (id is "history" or "work" or "stash" or "recent")
            HideExplorer();
        switch (id)
        {
            case "files":
                ShowExplorer();
                break;
            case "history":
                Update(ShowHistory);
                break;
            case "work":
                OpenWorkView();
                break;
            case "stash":
                Update(() =>
                {
                    CancelPreview();
                    StopWarmup();
                    page = "stash";
                    SaveNavigation();
                    OpenStashPage();
                });
                break;
            case "fetch":
                FetchJob(repo.Root);
                break;
            case "pull":
                PullDialog();
                break;
            case "push":
                PushCurrent();
                break;
            case "branch":
                GitInput("新建并切换", "branch", "新分支名");
                break;
            case "reflog":
                ShowReflog();
                break;
            case "recent":
                OpenWorkView();
                if (data?.Head != null)
                    PriorDrafts();
                break;
        }
    }
}
