using AwA.Arc;

namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class LocalEditor(string path)
    {
        static long nextRevision;
        public readonly string Path = path;
        public readonly bool IsImage = ImageFiles.IsRasterImage(path);
        public readonly long Revision = Interlocked.Increment(ref nextRevision);
        public readonly Ref<Element> Find = new();
        public readonly Ref<Element> Replace = new();
        public readonly Ref<Element> LineInput = new();
        public string? LineQuery;
        public bool SearchPanelOpen => Finding || LineQuery != null;
        public string Replacement = "";
        public bool Replacing;
        public CodeEditor? View;
        public EditorBlame? Blame;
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
            Blame?.Dispose();
            Blame = null;
            ClearSearch();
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
        public bool NoMatches => Matches?.Count == 0;
        public EditorMatchIndex? Matches;
        public EditorHit? CurrentHit;
        public ArcSearchMarks? Marks;
        public CancellationTokenSource? FindRead;

        public void CloseSearchPanel()
        {
            LineQuery = null;
            if (!Finding)
                return;
            Finding = Replacing = false;
            ClearSearch();
        }

        public void ClearSearch()
        {
            FindRead?.Cancel();
            FindRead = null;
            FindRefresh?.Dispose();
            FindRefresh = null;
            Marks?.Clear();
            CurrentHit = null;
            Matches = null;
            Pattern = null;
            SearchError = null;
        }

        public EditorSearch? Pattern;
        public bool MatchCase,
            WholeWord,
            UseRegex,
            PreserveCase;
        public string? SearchError;
        public int MatchAt => CurrentHit?.Index ?? -1;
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
        if (!ExplorerVisible)
            ShowExplorer();
        CancelPreview();
        editor = new(path);
        if (!editor.IsImage)
        {
            try
            {
                editor.Document = repo!.OpenDocument(path);
                var file = editor;
                file.Wrap = !LocalEditor.HasLongLine(file.Document.Text);
                file.Buffer = new(new Uri(repo.WorkPath(path)), file.Document.Text, EditorLanguage(path));
                file.Saved = file.Buffer.CaptureTextSnapshot();
                if (
                    data!.Head != null
                    && !data.Changes.Any(c => c.Path == path && c.Index is '?' or 'A')
                    && file.Document.EncodingLabel.StartsWith("utf-8", StringComparison.OrdinalIgnoreCase)
                    && file.Document.LineEnding != "CR"
                )
                    file.Blame = new(repo, file, () => data?.Head);
                file.Buffer.ContentChanged += change => EditDocument(file, change);
            }
            catch (Exception ex)
            {
                editor.Close();
                editor.Error = ex.Message;
            }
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
            if (file.IsImage)
                ReleaseEditorImage();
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
            Strings.SaveChangesToThisFile,
            () => Box("column", T(file.Path, "small wrap"), file.Error == null ? null : T(file.Error, "small error wrap")),
            Strings.Save,
            next: () => Finish(true),
            footer: () => Btn(Strings.DiscardChanges, () => Finish(false), null, "flat error discardDocument"),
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

    void EditDocument(LocalEditor file, EditorDocumentContentChangedEvent change)
    {
        if (file != editor || file.Buffer == null)
            return;
        file.OnChange(change);
        if (!file.Finding)
            file.Marks?.Clear();
        file.Blame?.Move(file.View?.GetPosition()?.LineNumber ?? 1);
        // Keeping Find open must not flatten and scan the whole document per keystroke.
        if (file.Finding && file.Query.Length > 0)
        {
            var pattern = file.Pattern;
            file.ClearSearch();
            file.Pattern = pattern;
            file.FindRefresh = Root?.Clock?.Schedule(TimeSpan.FromMilliseconds(300), () =>
            {
                RefreshSearch(file, false);
                Invalidate();
            });
            if (file.FindRefresh == null)
                RefreshSearch(file, false);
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
        var contrast = palette.Black ? ArcContrastMode.High : ArcContrastMode.Standard;
        if ((ArcThemeManager.Appearance == ArcAppearance.Dark) != palette.Dark || ArcThemeManager.ContrastMode != contrast)
            ArcThemeManager.Apply(theme => theme.Dark(palette.Dark).Contrast(contrast));
        var input = new CodeEditor(file.Buffer!)
        {
            Key = file,
            Borderless = true,
            ShowMinimap = false,
            StickyScroll = false,
            OnCursorPositionChanged = e => file.Blame?.Move(e.Position.LineNumber),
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
                file.Blame?.Move(view.GetPosition()?.LineNumber ?? 1);
                view.TextFocusChanged += focused =>
                {
                    if (!focused && editor == file && file.View == view)
                        SaveOnBlur(file);
                };
            },
        };
        return EditorContext(file, input);
    }

    string? EditorHistoryPath(LocalEditor file, Change? change) => data!.Head == null || change?.Index is '?' or 'A' ? null : change?.From ?? file.Path;

    Node DocumentPane(LocalEditor file)
    {
        void Back()
        {
            if (!LeaveDocument(Invalidate))
                Invalidate();
        }
        var path = file.Path;
        var doc = file.Document;
        var image = file.IsImage ? EnsureEditorImageState(file) : null;
        var hasLoadedImage = image?.After?.Ready == true;
        var imageFailed = image != null && !image.Loading && (image.Error != null || image.After is { Ready: false });
        var zoomToggle = hasLoadedImage ? ImageZoomToggle() : null;
        var change = data!.Changes.FirstOrDefault(c => c.Path == path);
        var historyPath = EditorHistoryPath(file, change);
        var name = Path.GetFileName(path);
        var dir = path[..^name.Length];
        var wide = HistoryWidth - FilesWidth(Panel.WorkFiles) >= 710;
        var location = wide && dir.Length > 0 ? T(FitLabel(dir, 164, prefs.Fonts.UiSize - 1, path: true).Replace("/", "  /  "), "small muted editorPath") : null;
        var toolbar = Box(
            "line editorBar",
            Tool(L.ArrowLeft, Strings.Back, Back, "editorBack"),
            location,
            FileIcon(path),
            FileHint(path, T(name, "small medium editorFilename")),
            file.Dirty ? Box("editorDot") : null,
            change != null ? ExplorerBadge(change) : null,
            Gap(),
            zoomToggle,
            imageFailed ? Tool(L.RefreshCw, Strings.Reload, () => ReloadDocument(file), "reloadDocument") : null,
            doc != null ? Tool(L.Save, Strings.SaveCtrlS, () => SaveDocument(file), "saveDocument" + (file.Dirty ? " accent" : "")) : null,
            doc != null ? Tool(L.Search, Strings.FindCtrlFReplaceCtrlH, () => ToggleFind(file, true)) : null,
            historyPath != null
                ? wide
                    ? LabeledTool(L.Clock, Strings.FileHistory, () => FileHistory(historyPath))
                    : Tool(L.Clock, Strings.FileHistory, () => FileHistory(historyPath))
                : null,
            change != null
                ? wide
                    ? LabeledTool(L.FileCode, Strings.ViewDiff, () => ExplorerDiff(change), "editorDiff")
                    : Tool(L.FileCode, Strings.ViewDiff, () => ExplorerDiff(change), "editorDiff")
                : null,
            Tool(L.ExternalLink, file.IsImage ? Strings.OpenWithDefaultApp : Strings.OpenInNotepad, () => OpenWorkFile(new(path, ' ', ' '), false, defaultApp: file.IsImage))
        );
        var mode = prefs.EditorSave switch
        {
            FileSaveMode.Manual => Strings.ManualSave,
            FileSaveMode.OnBlur => Strings.OnFocusLoss,
            _ => Strings.AutoSave1s,
        };
        return Box(
            "column grow documentPane",
            toolbar,
            file.Error != null
                ? Box(
                    "line editorWarning",
                    T(file.Error, "small wrap error grow"),
                    file.Dirty ? Tool(L.Copy, Strings.CopyEdits, () => RunReadOnly(Strings.CopyEdits, () => CopyToClipboard(file.Text))) : null,
                    Btn(Strings.Reload, () => ReloadDocument(file), L.RefreshCw, "flat reloadDocument")
                )
                : null,
            image != null ? ImageStageBody(image, new FileVersion(path, null), path)
                : doc == null ? Box("empty", Icon(L.File, 32), T(name, "medium"), Btn(Strings.OpenInNotepad, () => OpenWorkFile(new(path, ' ', ' '), false), L.ExternalLink))
                : Box(
                    "column grow editorSurface",
                    DocumentInput(file),
                    file.LineQuery != null ? LineSearch(file)
                        : file.Finding ? DocumentSearch(file)
                        : null
                ),
            doc == null
                ? null
                : Box(
                    "line editorInfo",
                    FileHint(path, T(dir.Length == 0 ? name : dir, "tiny grow")),
                    T(file.Dirty ? Strings.Unsaved : mode, "tiny"),
                    T(doc.EncodingLabel, "tiny"),
                    T(doc.LineEnding, "tiny")
                )
        );
    }
}
