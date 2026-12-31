using AwA.Arc;
using Input = AwAUI.UI.Input;

namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class LocalEditor(string path)
    {
        public readonly string Path = path;
        public readonly Ref<Element> Find = new();
        public CodeEditor? View;
        public EditorDocument? Buffer;
        public EditorDocumentSnapshot? Saved;
        string? cachedText;
        public bool Wrap = true;

        // Soft-wrapping multi-megabyte lines rebuilds thousands of visual rows on each edit.
        public static bool HasLongLine(string text)
        {
            const int threshold = 128 * 1024;
            if (text.Length <= threshold)
                return false;
            foreach (var line in text.AsSpan().EnumerateLines())
                if (line.Length > threshold)
                    return true;
            return false;
        }

        public void Close()
        {
            Delay?.Cancel();
            FindRefresh?.Dispose();
            FindRefresh = null;
            Document = null;
            cachedText = null;
            if (View is { IsMounted: true })
                View.TrimMemoryCaches();
            View = null;
            Saved = null;
            Buffer?.Dispose();
            Buffer = null;
        }

        public WorkingDocument? Document;

        // Searching, copying and saving share one string per revision. Normal typing
        // uses the piece tree without requesting a flattened document.
        public string Text =>
            Buffer == null ? ""
            : !Dirty ? Document!.Text
            : cachedText ??= Buffer.GetText();

        public void OnChange(EditorDocumentContentChangedEvent change)
        {
            cachedText = null;
            if (Wrap && change.Changes.Any(c => HasLongLine(c.Text)))
                Wrap = false;
            Dirty = Buffer!.Length != Saved!.Length || !Buffer.CaptureTextSnapshot().ContentEquals(Saved);
        }

        public string Query = "";
        public IDisposable? FindRefresh;
        public bool NoMatches;
        public int MatchAt = -1;
        public bool Finding,
            Conflict,
            Prompt;
        public string? Error;
        public CancellationTokenSource? Delay;
        public bool Dirty;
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
            editor.View?.FocusEditor();
            return;
        }
        if (LeaveDocument(() => OpenDocument(path)))
            return;
        CancelPreview();
        editor = new(path);
        try
        {
            editor.Document = repo!.OpenDocument(path);
            var file = editor;
            file.Wrap = !LocalEditor.HasLongLine(file.Document.Text);
            file.Buffer = new(new Uri(repo.WorkPath(path)), file.Document.Text, EditorLanguage(path));
            file.Saved = file.Buffer.CaptureTextSnapshot();
            file.Buffer.ContentChanged += change => EditDocument(file, change);
        }
        catch (Exception ex)
        {
            editor.Close();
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
            file.Saved = file.Buffer!.CaptureTextSnapshot();
            file.Dirty = false;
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
            file.Close();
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
            file.Close();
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
        file.NoMatches = at < 0;
        if (at >= 0 && file.View is { } input)
        {
            var start = file.Buffer!.GetPositionAt(at);
            var end = file.Buffer.GetPositionAt(at + file.Query.Length);
            input.FocusEditor();
            input.SetSelection(new(start, end), "find");
            input.RevealPositionInCenterIfOutsideViewport(start);
        }
        Invalidate();
    }

    static void RefreshSearch(LocalEditor file)
    {
        file.FindRefresh?.Dispose();
        file.FindRefresh = null;
        file.NoMatches = file.Finding && file.Query.Length > 0 && !file.Text.Contains(file.Query, StringComparison.OrdinalIgnoreCase);
    }

    void ToggleFind(LocalEditor file, bool open)
    {
        file.Finding = open;
        RefreshSearch(file);
        Invalidate();
        Root!.RequestAfterLayout(() =>
        {
            if (!open)
            {
                file.View?.FocusEditor();
                return;
            }
            if (file.Find.Current is not InputElement input)
                return;
            input.Focus(new FocusOptions { PreventScroll = true });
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
        else
            // Let Arc handle Tab, undo/redo and other text commands before app shortcuts.
            return file.View?.HasTextFocus == true;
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
                        RefreshSearch(file);
                    }),
            },
            file.NoMatches ? T("无匹配", "tiny muted") : null,
            Tool(L.ArrowUp, "上一个", () => FindInDocument(file, -1)),
            Tool(L.ArrowDown, "下一个", () => FindInDocument(file, 1)),
            Tool(L.X, "关闭查找", () => ToggleFind(file, false))
        );

    void EditDocument(LocalEditor file, EditorDocumentContentChangedEvent change)
    {
        if (file != editor || file.Buffer == null)
            return;
        file.OnChange(change);
        file.MatchAt = -1;
        // Keeping Find open must not flatten and scan the whole document per keystroke.
        if (file.Finding && file.Query.Length > 0)
        {
            file.FindRefresh?.Dispose();
            file.NoMatches = false;
            file.FindRefresh = Root?.Clock?.Schedule(TimeSpan.FromMilliseconds(300), () =>
            {
                RefreshSearch(file);
                Invalidate();
            });
            if (file.FindRefresh == null)
                RefreshSearch(file);
        }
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

    static string EditorLanguage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".cs" or ".csx" => "csharp",
            ".js" or ".mjs" or ".cjs" => "javascript",
            ".jsx" => "javascriptreact",
            ".ts" or ".mts" or ".cts" => "typescript",
            ".tsx" => "typescriptreact",
            ".vue" or ".html" or ".htm" => "html",
            ".xml" or ".csproj" or ".svg" or ".xaml" or ".props" or ".targets" or ".slnx" => "xml",
            ".py" => "python",
            ".md" => "markdown",
            ".yml" => "yaml",
            ".rs" => "rust",
            ".ps1" => "powershell",
            ".h" or ".hpp" or ".cc" or ".cpp" => "cpp",
            ".sh" or ".bash" => "shell",
            ".rb" => "ruby",
            ".kt" => "kotlin",
            ".bat" or ".cmd" => "bat",
            "" => Path.GetFileName(path) == "Dockerfile" ? "dockerfile" : "plaintext",
            var ext => ext.Length > 1 ? ext[1..] : "plaintext",
        };

    Node DocumentInput(LocalEditor file)
    {
        var font = Family(prefs.Fonts.CodeFamily, true);
        return new CodeEditor(file.Buffer!)
        {
            Key = file,
            Borderless = true,
            ShowMinimap = false,
            ShowLineNumbers = true,
            WordWrap = file.Wrap,
            InsertSpaces = true,
            TabSize = 4,
            FontFamily = [font.Length == 0 ? "Consolas" : font, "Microsoft YaHei UI"],
            FontSize = prefs.Fonts.CodeSize,
            LineHeightPx = Math.Round(
                prefs.Fonts.CodeSize
                    * (
                        prefs.Fonts.Spacing switch
                        {
                            CodeSpacing.Compact => 1.45,
                            CodeSpacing.Relaxed => 2,
                            _ => 1.7,
                        }
                    )
            ),
            Class = "localInput grow",
            InlineStyle = "flex:1;min-height:0;min-width:0;",
            OnReady = view =>
            {
                if (file.View == view)
                    return;
                file.View = view;
                view.TextFocusChanged += focused =>
                {
                    if (!focused && editor == file && file.View == view)
                        SaveOnBlur(file);
                };
            },
        };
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
