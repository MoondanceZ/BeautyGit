namespace BeautyGit;

public sealed partial class MainPage
{
    bool sideBySide => prefs.ParallelDiff ?? legacyParallel;
    bool legacyParallel,
        focusDiff;

    sealed class DiffState
    {
        public Repository? Repository;
        public FileVersion? Version;
        public string? Source;
        public PatchView? Patch,
            Original;
        public bool IgnoreSpace;
        public PreparedDiff? Prepared;
        public DiffRows? Layout;
        public HunkContext? Context;
        public CancellationTokenSource? ContextRequest;
        public int LoadingHunk = -1;
        public readonly HashSet<int> Selected = [];
        public int Anchor = -1;
        public readonly Ref<Element> Input = new();
        public WeakReference<Element>? BeforeFind;
        public bool FindOpen;
        public LinePrompt? GoTo;
        public string Query = "";
        public int MatchAt;
        public int? FindJump;
        public double? AnchorOffset;
        public readonly List<CodeMatch> Hits = [];
        public ScrollController Scroll = new() { ScrollAnchoring = false };
        public FullFile? Full;
        public bool PreferFull;
        public ScrollController ActiveScroll => Full?.Scroll ?? Scroll;
        public TabPosition.Preview? Resume;
        public int Width;
        public int Current = -1;
        public bool JumpPending;
        public readonly List<int> ChangeRows = [];
        public int Limit = 400;
        public readonly HashSet<int> Collapsed = [];

        public void CloseFull()
        {
            if (Full?.Request is { } request)
                _ = request.CancelAsync();
            Full = null;
        }

        public void ResetFind()
        {
            BeforeFind = null;
            FindOpen = false;
            GoTo = null;
            Hits.Clear();
            FindJump = null;
        }
    }

    sealed class FullFile(FilePreview preview, double diffOffset)
    {
        public readonly ScrollController Scroll = new() { ScrollAnchoring = false };
        public bool Navigated;
        public CancellationTokenSource? Request;
        public bool RevealFirst;
        public readonly double DiffOffset = diffOffset;
        public double? ResumeY;
        public readonly string? Message = preview.Message;
        public readonly string[] Lines = SplitLines(preview.Text);
        public int Limit = 400;

        static string[] SplitLines(string text)
        {
            if (text.Length == 0)
                return [];
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            return (text.EndsWith('\n') ? text[..^1] : text).Split('\n');
        }
    }

    DiffState mainDiff = new();

    // A file switch may already have a preview read in flight. Keep this read
    // independent and publish only while this exact full view is still selected.
    async Task OpenFullFile(DiffState state, TabPosition.Preview? resume = null)
    {
        var repository = state.Repository!;
        var version = state.Version!;
        var offset = resume?.DiffY ?? state.Scroll.OffsetY;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var ct = request.Token;
        var pending = state.Full = new(new("", Strings.LoadingFullFile), offset) { Request = request };
        state.ResetFind();
        FilePreview result;
        try
        {
            result = await Task.Run(() => repository.ReadFile(version, ct), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            result = new("", ex.Message);
        }
        if (!IsMounted || state.Full != pending)
            return;
        if (result.Message == Strings.EmptyFile && state.Patch!.Deleted > 0)
            result = new("");
        state.Full = new(result, offset)
        {
            ResumeY = resume?.Y,
            Limit = Math.Clamp(resume?.FullLimit ?? 400, 400, 20000),
            RevealFirst = resume == null && state.Current < 0,
        };
        if (repo == repository && resume == null && state.Current >= 0 && result.Message == null)
            RevealChange(state, state.Current);
        Invalidate();
    }

    Node DiffFileName(string path, string caption)
    {
        var name = Path.GetFileName(path);
        void CopyName() => RunReadOnly(Strings.CopyFileName, () => CopyToClipboard(name, Strings.FileNameCopied));
        var button = Hit("diffName", CopyName, T(caption, "small strong"));
        button.AriaLabel = Strings.DiffViewerCopyFileName + name;
        button.OnKeyDown += e =>
        {
            if (e.Modifiers != KeyModifiers.Control || e.PhysicalKey != PhysicalKey.KeyC)
                return;
            e.PreventDefault();
            e.StopPropagation();
            CopyName();
        };
        return Hint(path + Strings.ClickToCopyFileName, button);
    }

    static readonly SvgDocument SpaceIcon = BranchIcon(
        "M3 5.5h18M11 12h9.8M3 18.5h13M2.95 12a.55 .55 0 1 0 1.1 0a.55 .55 0 1 0 -1.1 0ZM6.75 12a.55 .55 0 1 0 1.1 0a.55 .55 0 1 0 -1.1 0Z"
    );
    static readonly SvgDocument IgnoreSpaceIcon = BranchIcon("M3 5.5h18M3 12h9.8M3 18.5h13");
    const string DiffFrame = "M4 3h16a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2Z";
    static readonly SvgDocument InlineIcon = BranchIcon(DiffFrame + "M5 8h4M5 16h4M7 14v4M13 8h6M13 16h6");
    static readonly SvgDocument ParallelIcon = BranchIcon(DiffFrame + "M12 3v18M5 12h4M15 12h4M17 10v4");
    static readonly SvgDocument SplitIcon = SvgDocument.Parse(
        """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><rect x="3" y="3" width="18" height="18" rx="3" fill="none" stroke="currentColor" stroke-width="1.7"/><path d="M12 3V21" stroke="currentColor" stroke-width="1.7"/></svg>"""
    );

    Dictionary<SourceKind, Color> TokenColors => palette.Dark ? NightTokens : DayTokens;

    static readonly Dictionary<SourceKind, Color> NightTokens = new()
    {
        [SourceKind.Comment] = Color.Parse("#9ab4bd"),
        [SourceKind.Literal] = Color.Parse("#77dfc2"),
        [SourceKind.Keyword] = Color.Parse("#d5acff"),
        [SourceKind.Number] = Color.Parse("#ffb477"),
        [SourceKind.Name] = Color.Parse("#8bc3ff"),
        [SourceKind.Tag] = Color.Parse("#ff96b6"),
        [SourceKind.Property] = Color.Parse("#f2ce8c"),
    };

    static readonly Dictionary<SourceKind, Color> DayTokens = new()
    {
        [SourceKind.Comment] = Color.Parse("#697d82"),
        [SourceKind.Literal] = Color.Parse("#007766"),
        [SourceKind.Keyword] = Color.Parse("#8b36bc"),
        [SourceKind.Number] = Color.Parse("#b44f0b"),
        [SourceKind.Name] = Color.Parse("#1762bd"),
        [SourceKind.Tag] = Color.Parse("#a02b50"),
        [SourceKind.Property] = Color.Parse("#875916"),
    };

    Text SourceLine(string source, SourceHighlighter? syntax = null, string css = "sourceLine")
    {
        var value = source.Replace("\t", "    ");
        var line = T(value.Length == 0 ? " " : value, css);
        var tokens = (syntax ?? new SourceHighlighter("sample.ts")).Highlight(value);
        if (tokens.Count > 0)
            line.HighlightSpans = tokens.ConvertAll(t => new TextHighlightSpan(t.Start, t.End, null, TokenColors[t.Kind]));
        return line;
    }

    void ToggleSpace(DiffState state) =>
        Update(() =>
        {
            // Use real line numbers as the reading anchor. Whitespace-only hunks may disappear.
            var old = state.Layout;
            var scroll = state.ActiveScroll;
            int? line = null;
            var before = false;
            double offset = 0;
            if (old != null && scroll.Element is { } panel && scroll.OffsetY > 0)
            {
                for (var i = old.Start; i < old.End && old.ElementIndex(i) < panel.Children.Count; i++)
                {
                    var rect = panel.Children[old.ElementIndex(i)].BoundingRect;
                    if (rect.Bottom <= panel.BoundingRect.Top)
                        continue;
                    var row = old.Rows[i];
                    line = row.Right?.After ?? row.Left?.After;
                    before = line == null;
                    if (before)
                        line = row.Left?.Before;
                    if (line == null)
                        continue;
                    offset = rect.Top - panel.BoundingRect.Top;
                    break;
                }
            }
            state.IgnoreSpace = !state.IgnoreSpace;
            state.Patch = state.IgnoreSpace ? state.Original!.WithoutWhitespace() : state.Original;
            state.Layout = null;
            state.Current = -1;
            state.JumpPending = false;
            state.ResetFind();
            state.Selected.Clear();
            state.Anchor = -1;
            state.Collapsed.Clear();
            if (line != null && state.Patch!.Hunks.Length > 0)
            {
                var layout = state.Layout = new DiffRows(state, sideBySide, prefs.Fonts);
                var at = layout.Rows.FindIndex(row => (before ? row.Left?.Before : row.Right?.After ?? row.Left?.After) >= line);
                var target = at < 0 ? layout.Rows.Count - 1 : at;
                state.FindJump = target;
                state.AnchorOffset = offset;
            }
        });

    Node DiffView(FileVersion version, string source, Change? file = null, DiffState? state = null, bool history = false, Div? workToolbar = null)
    {
        state ??= mainDiff;
        var path = version.Path;
        var collapsedHunks = state.Collapsed;
        var changed = state.Repository != repo || state.Version != version || state.Source != source || state.Patch == null;
        var bookmark = state.Resume?.File == version ? state.Resume : null;
        if (changed)
        {
            if (state.ContextRequest != null)
                _ = state.ContextRequest.CancelAsync();
            state.ContextRequest = null;
            state.LoadingHunk = -1;
            state.Context = null;
            state.Repository = repo;
            state.Version = version;
            state.CloseFull();
            state.Current = -1;
            state.JumpPending = false;
            state.Scroll = new() { ScrollAnchoring = false };
            var prepared = state.Prepared?.Source == source ? state.Prepared : null;
            state.Original = prepared?.Patch ?? PatchView.Parse(source);
            state.Patch = state.IgnoreSpace ? state.Original.WithoutWhitespace() : state.Original;
            state.Prepared = null;
            state.Source = source;
            state.Layout = !state.IgnoreSpace && prepared?.Layout?.Path == path ? prepared.Layout : null;
            state.Selected.Clear();
            state.Anchor = -1;
            state.ResetFind();
            state.Query = "";
            collapsedHunks.Clear();
            state.Limit = 400;
            if (state.Resume is { } resume && version == resume.File)
            {
                state.Limit = Math.Clamp(resume.Limit, 400, 20000);
                if (resume.Current >= 0 && resume.Current < state.Patch.Changes.Length)
                    state.Current = resume.Current;
                collapsedHunks.UnionWith(resume.Collapsed.Where(i => i >= 0 && i < state.Patch.Hunks.Length));
                if (collapsedHunks.Count > 0)
                    state.Layout = null;
            }
            state.Resume = null;
        }
        if (TryImageDiffView(version, state, file, history, workToolbar) is { } imageView)
            return imageView;
        if (changed || state.PreferFull != prefs.FullFileDiff)
        {
            state.PreferFull = prefs.FullFileDiff;
            if (state.PreferFull || prefs.ParallelDiff == null && bookmark?.Full == true)
                _ = OpenFullFile(state, bookmark?.Full == true ? bookmark : null);
            else if (state.Full != null)
            {
                state.ResetFind();
                state.CloseFull();
            }
        }
        var diff = state.Patch!;
        var full = state.Full;
        state.ChangeRows.Clear();
        void ShowDiff(bool side) =>
            Update(
                () =>
                {
                    CancelPreview();
                    var switched = sideBySide != side;
                    if (switched || state.Full != null)
                        state.ResetFind();
                    prefs.ParallelDiff = side;
                    state.PreferFull = prefs.FullFileDiff = false;
                    var previous = state.Full;
                    state.CloseFull();
                    if (state.Current >= 0 && (switched || previous?.Navigated == true))
                        RevealChange(state, state.Current);
                    else if (previous != null)
                        Root!.RequestAfterLayout(() =>
                        {
                            if (IsMounted && ReferenceEquals(state.Patch, diff) && state.Full == null)
                                state.Scroll.JumpTo(0, previous.DiffOffset);
                        });
                },
                true
            );
        void ShowFile()
        {
            if (state.Full != null)
            {
                ShowDiff(sideBySide);
                return;
            }
            state.PreferFull = prefs.FullFileDiff = true;
            prefs.ParallelDiff = sideBySide;
            _ = OpenFullFile(state);
            Save();
            Invalidate();
        }
        var location = version.Tree switch
        {
            null => Strings.WorkingTree,
            FileVersion.Index => Strings.Index,
            var id => id[..Math.Min(8, id.Length)],
        };
        var origin = version.Deleted ? Strings.BeforeDeletion + location : location;
        var counts = full == null && diff.Hunks.Length > 0;
        var canJump = diff.Changes.Length > 0 && full?.Message == null;
        var original = state.Original ?? diff;
        var hasDiff = original.Hunks.Length > 0;
        var zoom =
            file != null
                ? Tool(focusDiff ? RestoreCodeIcon : FocusCodeIcon, focusDiff ? Strings.ExitFocusMode : Strings.ExpandDiff, () => Update(() => focusDiff = !focusDiff), "zoomDiff")
            : history ? HistoryZoom()
            : null;
        var copy = file == null ? CopyButton(path, Strings.CopyFilePath) : null;
        // Reserve the same row for all views, even when the counter or filter changes.
        var width = state.Width > 0 ? state.Width : 600;
        var meta = hasDiff ? 44 + 8 * (original.Added.ToString().Length + original.Deleted.ToString().Length) : 0;
        var icons = (zoom != null ? 36 : 0) + (copy != null ? 36 : 0);
        var available = width - icons - Math.Max(meta, version.Deleted ? 129 : 75);
        var tiny = Math.Max(11, prefs.Fonts.UiSize - 2);
        var count = original.Changes.Length;
        var navWidth = count > 0 ? 72 + LabelWidth($"{count} / {count}", tiny, 400) : 0;
        var tools = navWidth + 94 + (hasDiff ? 43 : 0);
        var stacked = available < tools + 148;
        if (stacked && workToolbar != null)
            workToolbar.Class += " stackedHead";
        static Node Mode(string css, SvgDocument icon, string hint, bool active, Action click)
        {
            var button = Hit("modeBtn " + css + (active ? " modeOn" : ""), click, Icon(icon, 18));
            button.AriaLabel = hint;
            return Hint(hint, button);
        }
        var navigation = canJump ? ChangeNavigation(state) : null;
        var spaces =
            hasDiff && full?.Message == null
                ? Mode(
                    "whitespaceMode",
                    state.IgnoreSpace ? IgnoreSpaceIcon : SpaceIcon,
                    state.IgnoreSpace ? Strings.WhitespaceHiddenClickToShow : Strings.IgnoreWhitespacePreviewOnly,
                    state.IgnoreSpace,
                    () => ToggleSpace(state)
                )
                : null;
        var modes = Box(
            "modes",
            Mode("fullMode", L.FileText, full == null ? Strings.ViewFullFile + origin : Strings.BackToDiff, full != null, ShowFile),
            Mode("inlineMode", InlineIcon, Strings.Inline, full == null && !sideBySide, () => ShowDiff(false)),
            Mode("parallelMode", ParallelIcon, Strings.SideBySide, full == null && sideBySide, () => ShowDiff(true))
        );
        var controls = Box(
            "line diffControls",
            navigation,
            stacked ? Gap()
                : canJump ? Box("controlDivider")
                : null,
            spaces,
            spaces != null ? Box("controlDivider") : null,
            modes
        );
        var nameWidth = available - (stacked ? 44 : tools + 54);
        var labels =
            history && details != null ? HistoryLabels(details.Files)
            : file != null && data != null ? WorkLabels(data.Changes)
            : null;
        var caption = labels != null && labels.TryGetValue(path, out var unique) ? unique : Path.GetFileName(path);
        if ((history && InFocusedHistory || file != null && focusDiff) && LabelWidth(path, prefs.Fonts.UiSize - 1, 600) <= nameWidth)
            caption = path;
        var name = FitLabel(caption, nameWidth, prefs.Fonts.UiSize - 1, 600);
        var heading = Box(
            "line grow diffHeading",
            FileIcon(path),
            DiffFileName(path, name),
            full != null && version.Deleted ? T(Strings.DiffViewerBeforeDeletion, "tiny muted deletedOrigin") : null,
            full != null ? T(location, "tiny muted mono") : null,
            counts ? T("+" + diff.Added, "addedText mono") : null,
            counts ? T("−" + diff.Deleted, "deletedText mono") : null
        );
        var head = stacked ? Box("compareHead stackedHead", Box("line titleRow", heading, copy, zoom), controls) : Box("compareHead", heading, controls, copy, zoom);
        var headRef = new Ref<Element>();
        head.Ref = headRef;
        Root!.RequestAfterLayout(() =>
        {
            if (!IsMounted || headRef.Current is not { } bar)
                return;
            var measured = (int)bar.BoundingRect.Width;
            if (measured > 0 && state.Width != measured)
            {
                state.Width = measured;
                Invalidate();
            }
        });
        if (full == null && diff.Hunks.Length == 0)
        {
            if (state.IgnoreSpace && state.Original is { Hunks.Length: > 0 })
                return Box(
                    "column grow",
                    head,
                    Box(
                        "empty",
                        T(Strings.NoDifferencesWhenIgnoringWhitespace, "muted"),
                        Btn(Strings.ShowWhitespaceChanges, () => ToggleSpace(state), null, "outline restoreSpace")
                    )
                );
            var binary = source.Contains("Binary files") || source.StartsWith("二进制");
            return Box(
                "column grow",
                head,
                binary || source.Length == 0
                    ? Box(
                        "empty",
                        Icon(L.File, 28),
                        T(
                            binary ? Strings.BinaryFileTextDiffUnavailable
                                : prefs.IgnoreCrAtEol ? Strings.NoDifferencesWhenIgnoringCRLFAndLF
                                : Strings.NoTextDifferences,
                            "muted"
                        )
                    )
                    : Document(source, false, path)
            );
        }
        if (full?.ResumeY is { } y)
        {
            full.ResumeY = null;
            Root!.RequestAfterLayout(() =>
            {
                if (IsMounted && state == mainDiff && state.Full == full)
                    JumpToOffset(full.Scroll, y);
            });
        }
        return Box(
            "column grow",
            head,
            state.FindOpen ? FindBar(state) : null,
            full == null && file != null && state.Selected.Count > 0 ? LineActions(state, file) : null,
            CodeBody(state, file)
        );
    }
}
