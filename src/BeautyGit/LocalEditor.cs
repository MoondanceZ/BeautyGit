namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class LocalEditor(string path)
    {
        public readonly string Path = path;
        public readonly Ref<Element> Input = new(),
            Find = new();
        public WorkingDocument? Document;
        public string Text = "",
            Query = "";
        public int MatchAt = -1;
        public bool Finding,
            Conflict,
            Prompt;
        public string? Error;
        public CancellationTokenSource? Delay;
        public bool Dirty => Document != null && Text != Document.Text;
        public List<InputHighlightSpan>? Colors;
    }

    LocalEditor? editor;

    void OpenDocument(string path)
    {
        if (InPreferences)
        {
            if (ProtectPreferences(() => OpenDocument(path)))
                return;
            Dismiss();
        }
        if (tabRead != null || busy != "" || dialog != null)
            return;
        if (editor?.Path == path)
        {
            editor.Input.Current?.Focus();
            return;
        }
        if (LeaveDocument(() => OpenDocument(path)))
            return;
        CancelPreview();
        editor = new(path);
        try
        {
            editor.Document = repo!.OpenDocument(path);
            editor.Text = editor.Document.Text;
        }
        catch (Exception ex)
        {
            editor.Error = ex.Message;
        }
        Invalidate();
    }

    void ReloadDocument(LocalEditor file)
    {
        if (LeaveDocument(() => OpenDocument(file.Path)))
            return;
        OpenDocument(file.Path);
    }

    bool SaveDocument(LocalEditor file)
    {
        if (file != editor || file.Document == null)
            return false;
        file.Delay?.Cancel();
        if (!file.Dirty)
            return true;
        try
        {
            file.Document.Save(file.Text);
            file.Error = null;
            file.Conflict = false;
            checkWorkspace = true;
            Invalidate();
            return true;
        }
        catch (Exception ex)
        {
            file.Error = ex.Message;
            file.Conflict = ex is FileChangedException;
            Invalidate();
            return false;
        }
    }

    async void DelaySave(LocalEditor file)
    {
        file.Delay?.Cancel();
        if (!file.Dirty || file.Conflict || file.Prompt || prefs.EditorSave != FileSaveMode.Delayed)
            return;
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        file.Delay = wait;
        try
        {
            await Task.Delay(1000, wait.Token);
            if (editor == file && !wait.IsCancellationRequested && prefs.EditorSave == FileSaveMode.Delayed)
                SaveDocument(file);
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested) { }
        finally
        {
            if (file.Delay == wait)
                file.Delay = null;
        }
    }

    void OnEditorWindowBlur(AwAUI.UI.Window _) => SaveOnBlur(editor);

    void SaveOnBlur(LocalEditor? file)
    {
        if (file is { Dirty: true, Prompt: false, Conflict: false } && prefs.EditorSave == FileSaveMode.OnBlur)
            SaveDocument(file);
    }

    // Return true while the requested navigation is waiting for a decision.
    bool LeaveDocument(Action resume)
    {
        if (editor is not { } file)
            return false;
        SaveOnBlur(file);
        if (!file.Dirty)
        {
            editor = null;
            Invalidate();
            return false;
        }
        if (file.Prompt)
            return true;
        file.Prompt = true;
        file.Delay?.Cancel();
        void Finish(bool save)
        {
            if (save && !SaveDocument(file))
                return;
            editor = null;
            Dismiss();
            resume();
        }
        Show(
            "要保存文件更改吗？",
            () => Box("column", T(file.Path, "small wrap"), file.Error == null ? null : T(file.Error, "small error wrap")),
            "保存",
            next: () => Finish(true),
            footer: () => Btn("放弃更改", () => Finish(false), null, "flat error discardDocument"),
            returnTo: () =>
            {
                file.Prompt = false;
                if (editor == file)
                    DelaySave(file);
                Invalidate();
            }
        );
        return true;
    }

    void FindInDocument(LocalEditor file, int direction)
    {
        if (file.Query.Length == 0)
            return;
        var text = file.Text;
        var at = file.MatchAt;
        if (direction > 0)
        {
            at = text.IndexOf(file.Query, Math.Min(text.Length, at + 1), StringComparison.OrdinalIgnoreCase);
            if (at < 0)
                at = text.IndexOf(file.Query, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            at = at <= 0 ? -1 : text.LastIndexOf(file.Query, at - 1, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
                at = text.LastIndexOf(file.Query, StringComparison.OrdinalIgnoreCase);
        }
        file.MatchAt = at;
        if (at >= 0 && file.Input.Current is InputElement input)
        {
            input.Focus(new FocusOptions { PreventScroll = true });
            input.SetSelectionRange(at, at + file.Query.Length);
        }
        Invalidate();
    }

    void ToggleFind(LocalEditor file, bool open)
    {
        file.Finding = open;
        Invalidate();
        Root!.RequestAfterLayout(() =>
        {
            if ((open ? file.Find : file.Input).Current is not InputElement input)
                return;
            input.Focus(new FocusOptions { PreventScroll = true });
            if (open)
                input.SelectAll();
        });
    }

    bool EditorKey(KeyEvent key)
    {
        if (editor is not { Document: not null } file || dialog != null || merge != null)
            return false;
        if (key.Modifiers == KeyModifiers.Control && key.Key.Equals("s", StringComparison.OrdinalIgnoreCase))
            SaveDocument(file);
        else if (key.Modifiers == KeyModifiers.Control && key.Key.Equals("f", StringComparison.OrdinalIgnoreCase))
            ToggleFind(file, true);
        else if (file.Finding && key.Key == "Escape")
            ToggleFind(file, false);
        else if (file.Finding && (key.Key == "F3" || key.Key == "Enter" && file.Find.Current?.IsFocused == true))
            FindInDocument(file, key.Modifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
        else if (key.PhysicalKey == PhysicalKey.Tab && key.Modifiers == KeyModifiers.None && file.Input.Current is InputElement { IsFocused: true } input)
            input.ReplaceRange(input.SelectionStart, input.SelectionEnd, "    ", true);
        else
            return false;
        key.PreventDefault();
        key.StopPropagation();
        return true;
    }

    Node DocumentSearch(LocalEditor file) =>
        Box(
            "line editorSearch",
            Icon(L.Search, 15, "muted"),
            new Input
            {
                Ref = file.Find,
                Class = "searchInput",
                Placeholder = "查找文件内容",
                Value = file.Query,
                OnInput = e =>
                    Update(() =>
                    {
                        file.Query = e.Value;
                        file.MatchAt = -1;
                    }),
            },
            file.Query.Length > 0 && !file.Text.Contains(file.Query, StringComparison.OrdinalIgnoreCase) ? T("无匹配", "tiny muted") : null,
            Tool(L.ArrowUp, "上一个", () => FindInDocument(file, -1)),
            Tool(L.ArrowDown, "下一个", () => FindInDocument(file, 1)),
            Tool(L.X, "关闭查找", () => ToggleFind(file, false))
        );

    void EditDocument(LocalEditor file, string text)
    {
        if (file != editor)
            return;
        file.Text = WorkingDocument.Normalize(text);
        file.MatchAt = -1;
        file.Colors = null;
        if (!file.Conflict)
            file.Error = null;
        if (!file.Dirty)
        {
            file.Error = null;
            file.Conflict = false;
        }
        DelaySave(file);
        Invalidate();
    }

    static List<InputHighlightSpan> EditorColors(LocalEditor file)
    {
        List<InputHighlightSpan> spans = [];
        var highlighter = new SourceHighlighter(file.Path);
        var offset = 0;
        foreach (var line in file.Text.Split('\n'))
        {
            if (line.Length <= 4096)
                foreach (var t in highlighter.Highlight(line))
                    spans.Add(new(offset + t.Start, offset + t.End, null, TokenColors[t.Kind]));
            offset += line.Length + 1;
        }
        return spans;
    }

    Node DocumentInput(LocalEditor file)
    {
        var input = new TextArea
        {
            Key = file,
            Ref = file.Input,
            Class = "editorText localInput",
            Value = file.Text,
            AriaLabel = file.Path,
            HighlightSpans = file.Colors ??= EditorColors(file),
            OnInput = e => EditDocument(file, e.Value),
            OnBlur = _ => SaveOnBlur(file),
        };
        // Match each gutter row to its soft-wrapped line, sharing a single scroll viewport.
        var content = EditorContent("editorContent localContent", input);
        var lines = file.Text.Split('\n');
        if (lines.Length <= 2000)
        {
            var gutter = ListBox(
                "column editorGutter",
                lines.Select((line, i) => Box("line numberRow", T((i + 1).ToString(), "lineIndex"), T(line.Length == 0 ? "\u200B" : line, "grow wrap lineMeasure")))
            );
            gutter.AriaHidden = true;
            content.Children = [gutter, input];
        }
        var scroll = Box("column editorScroll documentScroll grow", content);
        scroll.Key = file;
        return scroll;
    }

    Node DocumentPane(LocalEditor file)
    {
        void Back()
        {
            if (!LeaveDocument(Invalidate))
                Invalidate();
        }
        var path = file.Path;
        var doc = file.Document;
        var change = data!.Changes.FirstOrDefault(c => c.Path == path);
        var canHistory = data.Head != null && change?.Index is not ('?' or 'A');
        var name = Path.GetFileName(path);
        var dir = path[..^name.Length];
        var wide = panelWindowWidth - sidebarWidth - projectsWidth >= 710;
        var location = wide && dir.Length > 0 ? T(FitLabel(dir, 164, prefs.Fonts.UiSize - 1, path: true).Replace("/", "  /  "), "small muted editorPath") : null;
        var toolbar = Box(
            "line editorBar",
            Tool(L.ArrowLeft, "返回", Back, "editorBack"),
            location,
            FileIcon(path),
            FileHint(path, T(name, "small medium editorFilename")),
            file.Dirty ? Box("editorDot") : null,
            change != null ? ExplorerBadge(change) : null,
            Gap(),
            doc != null ? Tool(L.Save, "保存 (Ctrl + S)", () => SaveDocument(file), "saveDocument" + (file.Dirty ? " accent" : "")) : null,
            doc != null ? Tool(L.Search, "查找 (Ctrl + F)", () => ToggleFind(file, true)) : null,
            canHistory
                ? wide
                    ? LabeledTool(L.Clock, "文件历史", () => FileHistory(change?.From ?? path))
                    : Tool(L.Clock, "文件历史", () => FileHistory(change?.From ?? path))
                : null,
            change != null
                ? wide
                    ? LabeledTool(L.FileCode, "查看差异", () => ExplorerDiff(change), "editorDiff")
                    : Tool(L.FileCode, "查看差异", () => ExplorerDiff(change), "editorDiff")
                : null,
            Tool(L.ExternalLink, "用记事本打开", () => OpenWorkFile(new(path, ' ', ' '), false))
        );
        var mode = prefs.EditorSave switch
        {
            FileSaveMode.Manual => "手动保存",
            FileSaveMode.OnBlur => "失焦保存",
            _ => "自动保存 · 1 秒",
        };
        return Box(
            "column grow documentPane",
            toolbar,
            file.Finding ? DocumentSearch(file) : null,
            file.Error != null
                ? Box(
                    "line editorWarning",
                    T(file.Error, "small wrap error grow"),
                    file.Dirty ? Tool(L.Copy, "复制编辑内容", () => Run("复制编辑内容", () => CopyToClipboard(file.Text))) : null,
                    Btn("重新加载", () => ReloadDocument(file), L.RefreshCw, "flat reloadDocument")
                )
                : null,
            doc == null
                ? Box("empty", Icon(L.File, 32), T(name, "medium"), Btn("用记事本打开", () => OpenWorkFile(new(path, ' ', ' '), false), L.ExternalLink))
                : DocumentInput(file),
            doc == null
                ? null
                : Box(
                    "line editorInfo",
                    FileHint(path, T(dir.Length == 0 ? name : dir, "tiny grow")),
                    T(file.Dirty ? "未保存" : mode, "tiny"),
                    T(doc.EncodingLabel, "tiny"),
                    T(doc.LineEnding, "tiny")
                )
        );
    }
}
