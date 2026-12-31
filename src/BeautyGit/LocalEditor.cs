namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class LocalEditor(string path)
    {
        public readonly string Path = path;
        public readonly Ref<Element> Input = new(),
            Find = new();
        public WorkingDocument? Document;
        public string Query = "";
        public int MatchAt = -1;
        public bool Finding,
            Conflict,
            Prompt;
        public string? Error;
        public CancellationTokenSource? Delay;
        public List<InputHighlightSpan>? Colors;

        // The native input lays out and retains undo data for its entire value.
        // Keep only the active section in that control. Join once on save or search.
        const int FullLimit = 64 * 1024;
        const int SectionSize = 24 * 1024;
        string[] sections = [""];
        string? full;
        public int Page { get; private set; }
        public int Pages => sections.Length;
        public object InputKey { get; private set; } = new();
        public string Value => sections[Page];
        public string Text => full ??= string.Concat(sections);
        public bool Dirty { get; private set; }

        bool MatchesSavedText()
        {
            var remaining = Document!.Text.AsSpan();
            foreach (var section in sections)
            {
                if (!remaining.StartsWith(section.AsSpan(), StringComparison.Ordinal))
                    return false;
                remaining = remaining[section.Length..];
            }
            return remaining.IsEmpty;
        }

        public void Save()
        {
            Document!.Save(Text);
            Dirty = false;
        }

        public void Load(string text, int match = -1)
        {
            full = text;
            if (text.Length <= FullLimit)
                sections = [text];
            else
            {
                List<string> parts = [];
                for (var start = 0; start < text.Length; )
                {
                    var end = Math.Min(text.Length, start + SectionSize);
                    if (end < text.Length)
                    {
                        var newline = text.LastIndexOf('\n', end - 1, SectionSize / 2);
                        if (newline >= 0)
                            end = newline + 1;
                        if (char.IsHighSurrogate(text[end - 1]))
                            end--;
                        // Keep a search result together even when it straddles a break.
                        if (match >= start && match < end && end < match + Query.Length)
                            end = match > start ? match : match + Query.Length;
                    }
                    parts.Add(text[start..end]);
                    start = end;
                }
                sections = [.. parts];
            }
            SelectPage(0);
        }

        public void SelectPage(int page)
        {
            Page = page;
            InputKey = new();
            Colors = null;
        }

        public int Locate(int offset, int length = 0)
        {
            var page = 0;
            var local = offset;
            while (page + 1 < Pages && local >= sections[page].Length)
                local -= sections[page++].Length;
            if (length > 0 && local + length > sections[page].Length && length <= SectionSize)
            {
                Load(Text, offset);
                return Locate(offset);
            }
            if (page != Page)
                SelectPage(page);
            return local;
        }

        public void Replace(string value)
        {
            sections[Page] = value;
            full = Pages == 1 ? value : null;
            Dirty = !MatchesSavedText();
            Colors = null;
        }

        public bool NeedsSplit => Value.Length > FullLimit;
        public int Start => sections.Take(Page).Sum(s => s.Length);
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
            editor.Load(editor.Document.Text);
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
            file.Save();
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
        if (at >= 0)
            SelectDocumentText(file, file.Locate(at, file.Query.Length), file.Query.Length);
        else
            Invalidate();
    }

    void SelectDocumentText(LocalEditor file, int start, int length = 0)
    {
        Invalidate();
        Root!.RequestAfterLayout(() =>
        {
            if (editor != file || file.Input.Current is not InputElement input)
                return;
            input.Focus(new FocusOptions { PreventScroll = true });
            input.SetSelectionRange(start, Math.Min(start + length, input.Value.Length));
        });
    }

    void GoToSection(LocalEditor file, int page, bool end = false)
    {
        if (page < 0 || page >= file.Pages)
            return;
        if (file.Page != page)
            file.SelectPage(page);
        SelectDocumentText(file, end ? file.Value.Length : 0);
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
        else if (file.Pages > 1 && file.Input.Current?.IsFocused == true && key.Modifiers == KeyModifiers.Control && key.PhysicalKey is PhysicalKey.Home or PhysicalKey.End)
            GoToSection(file, key.PhysicalKey == PhysicalKey.Home ? 0 : file.Pages - 1, key.PhysicalKey == PhysicalKey.End);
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
        file.Replace(WorkingDocument.Normalize(text));
        if (file.NeedsSplit)
        {
            var caret = file.Start + ((file.Input.Current as InputElement)?.SelectionFocus ?? 0);
            file.Load(file.Text);
            SelectDocumentText(file, file.Locate(Math.Min(caret, file.Text.Length)));
        }
        file.MatchAt = -1;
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
        // AwAUI's highlighted TextArea allocates in proportion to text length
        // times span count. Fall back to plain text before building a large layout.
        var text = file.Value;
        if (file.Pages > 1 || text.Length > 16 * 1024)
            return [];
        var budget = Math.Min(384, 900_000 / Math.Max(1, text.Length));
        List<InputHighlightSpan> spans = [];
        var highlighter = new SourceHighlighter(file.Path);
        var offset = 0;
        foreach (var line in text.Split('\n'))
        {
            if (line.Length <= 4096)
                foreach (var t in highlighter.Highlight(line))
                {
                    if (spans.Count == budget)
                        return [];
                    spans.Add(new(offset + t.Start, offset + t.End, null, TokenColors[t.Kind]));
                }
            offset += line.Length + 1;
        }
        return spans;
    }

    Node DocumentInput(LocalEditor file)
    {
        var input = new TextArea
        {
            Key = file.InputKey,
            Ref = file.Input,
            Class = "editorText localInput",
            Value = file.Value,
            AriaLabel = file.Path,
            HighlightSpans = file.Colors ??= EditorColors(file),
            OnInput = e => EditDocument(file, e.Value),
            OnBlur = _ => SaveOnBlur(file),
        };
        // Match each gutter row to its soft-wrapped line, sharing a single scroll viewport.
        var content = EditorContent("editorContent localContent", input);
        if (file.Pages == 1 && file.Value.AsSpan().Count('\n') < 2000)
        {
            var lines = file.Value.Split('\n');
            var gutter = ListBox(
                "column editorGutter",
                lines.Select((line, i) => Box("line numberRow", T((i + 1).ToString(), "lineIndex"), T(line.Length == 0 ? "\u200B" : line, "grow wrap lineMeasure")))
            );
            gutter.AriaHidden = true;
            content.Children = [gutter, input];
        }
        var scroll = Box("column editorScroll documentScroll grow", content);
        scroll.Key = file.InputKey;
        return scroll;
    }

    Node SectionNavigation(LocalEditor file) =>
        Box(
            "line sectionNav",
            Tool(L.ChevronsLeft, "首段 (Ctrl + Home)", () => GoToSection(file, 0)),
            Tool(L.ChevronLeft, "上一段", () => GoToSection(file, file.Page - 1), "prevSection"),
            T($"分段编辑  {file.Page + 1} / {file.Pages}", "tiny"),
            Tool(L.ChevronRight, "下一段", () => GoToSection(file, file.Page + 1), "nextSection"),
            Tool(L.ChevronsRight, "末段 (Ctrl + End)", () => GoToSection(file, file.Pages - 1, true), "lastSection")
        );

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
                    file.Pages > 1 ? SectionNavigation(file) : null,
                    FileHint(path, T(dir.Length == 0 ? name : dir, "tiny grow")),
                    T(file.Dirty ? "未保存" : mode, "tiny"),
                    T(doc.EncodingLabel, "tiny"),
                    T(doc.LineEnding, "tiny")
                )
        );
    }
}
