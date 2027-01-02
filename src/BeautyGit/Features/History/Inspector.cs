namespace BeautyGit;

public sealed partial class MainPage
{
    CommitDetail? details;
    int detailTab;
    bool expanded,
        inspectorCollapsed,
        focusHistory;
    bool InFocusedHistory => focusHistory && !home && page == "history" && selected >= 0 && details != null && detailPath != null && detailTab != 0;
    DiffState? treeDiff;
    bool revealFile;
    string? detailPath;
    FileVersion? detailVersion;
    string preview = "",
        treeDir = "",
        treeQuery = "";
    string[]? treePaths;
    int treeLimit = 150,
        changeLimit = 24;
    int InitialChangeLimit => Math.Max(24, (int)((HostWindow?.ClientSize.Height ?? 900) * .73 / 29) + 6);

    void ClearInspector(bool cancelPreview = true)
    {
        if (cancelPreview)
            CancelPreview();
        ResetSelection();
        selected = -1;
        details = null;
        detailTab = 0;
        detailPath = null;
        detailVersion = null;
        preview = treeDir = treeQuery = "";
        treePaths = null;
        treeLimit = 150;
        ClearTreeBlame(disable: true);
        treeDiff = null;
        focusHistory = revealFile = false;
        watchedFiles = null;
        watchedRow = null;
        changeReview = null;
        changeLimit = InitialChangeLimit;
    }

    // Use the same fonts as the view. Code-unit counts cannot predict how much
    // space a mixture of Latin, CJK and punctuation will need.
    int TextWidth(string text, int size = 13, int weight = 400)
    {
        var style = new AwAUI.Text.ParagraphStyle
        {
            WhiteSpace = AwAUI.Text.WhiteSpace.Pre,
            TextStyle = new AwAUI.Text.TextStyle
            {
                FontFamilies = Family(prefs.Fonts.UiFamily, false) is { Length: > 0 } face ? [face, "Segoe UI", "Microsoft YaHei UI"] : ["Segoe UI", "Microsoft YaHei UI"],
                FontSize = size,
                FontWeight = new AwAUI.Graphics.Text.FontWeight(weight),
            },
        };
        return (int)Math.Ceiling(Root!.TextEngine!.CreateLayout(text, style, float.PositiveInfinity).MaxIntrinsicWidth);
    }

    static Text MessageText(string value, string css)
    {
        static int RunEnd(string text, int start)
        {
            var end = start + 1;
            while (end < text.Length && text[end] == '`')
                end++;
            return end;
        }

        Text? rich = null;
        var plain = 0;
        for (var start = value.IndexOf('`'); start >= 0; )
        {
            var content = RunEnd(value, start);
            var length = content - start;
            var next = content;
            // Match whole runs of the same length on one line. Double ticks can enclose a literal single tick.
            for (var pos = content; length <= 2 && pos < value.Length; )
            {
                var offset = value.AsSpan(pos).IndexOfAny('`', '\r', '\n');
                if (offset < 0 || value[pos + offset] != '`')
                    break;
                var close = pos + offset;
                pos = RunEnd(value, close);
                if (pos - close != length)
                    continue;

                rich ??= new Text { Class = css + " richMessage" };
                if (start > plain)
                    rich.Children.Add(new TextNode(value[plain..start]));
                // Keep the markers in the selectable text so copying preserves the original message.
                rich.Children.Add(new Span(value[start..content]) { Class = "codeMarker" });
                rich.Children.Add(new Span(value[content..close]) { Class = "messageCode" });
                rich.Children.Add(new Span(value[close..pos]) { Class = "codeMarker" });
                plain = next = pos;
                break;
            }
            start = value.IndexOf('`', next);
        }
        if (rich == null)
            return T(value, css);
        if (plain < value.Length)
            rich.Children.Add(new TextNode(value[plain..]));
        return rich;
    }

    Node Subject(Revision r, bool active, int graphWidth)
    {
        var row = Box("line grow subject");
        var located = active ? locatedReference : null;
        var labels = r
            .Labels.OrderBy(label => label.Tag)
            .ThenByDescending(label =>
                label.Current ? 3
                : label.Reference == located ? 2
                : label.Remote ? 0
                : 1
            )
            .ToArray();
        var extraDate = prefs.CommitTimeFormat == CommitTimeFormat.Absolute ? (NarrowWindow ? 64 : 48) : 0;
        var available = HistoryWidth - graphWidth - (NarrowWindow ? 282 : 384) - extraDate;
        var size = Math.Max(11, prefs.Fonts.UiSize - 2);
        int remaining = available,
            shown = 0;
        foreach (var value in labels)
        {
            // Keep the primary ref intact. Only add another if it fits beside the subject.
            var width = LabelWidth(value.Name, size, value.Current ? 600 : 500) + 34;
            var more = shown + 1 < labels.Length ? 26 : 0;
            var room = remaining - more - (shown == 0 ? 48 : 144 + 8 * ExtraFontSize);
            if (shown > 0 && width > room)
                break;
            var icon =
                value.Reference == "HEAD" ? DetachIcon
                : value.Tag ? L.Tag
                : value.Current ? L.Check
                : value.Remote ? L.Cloud
                : Graphic("branch");
            var pill = Box("line refPill" + (value.Current ? " headBadge" : ""), Icon(icon, 12), T(value.Name, value.Current ? "strong" : "medium"));
            if (width > room)
                pill.Style = $"max-width:{Math.Max(80, room)}px;overflow-x:auto;scrollbar-width:thin";
            pill.AriaLabel = value.Name;
            // The commit row owns selection and the context menu, including clicks on its refs.
            row.Children.Add(Hint(value.Display, pill));
            remaining -= width;
            shown++;
        }
        if (labels.Length > shown)
            row.Children.Add(Hint(string.Join("\n", labels.Skip(shown).Select(x => x.Display)), T("+" + (labels.Length - shown), "tiny muted")));
        var prefix = r.Subject.IndexOfAny([':', '：']);
        if (prefix > 0 && prefix < 24 && !active && available > 320 && remaining >= 144 && !r.Subject.AsSpan(0, prefix).Contains('`'))
        {
            row.Children.Add(T(r.Subject[..(prefix + 1)], "strong prefix"));
            row.Children.Add(MessageText(r.Subject[(prefix + 1)..].TrimStart(), "grow"));
        }
        else
            row.Children.Add(Hint(r.Subject, MessageText(r.Subject, "grow" + (active ? " strong" : ""))));
        return row;
    }

    Node CopyButton(string text, string label) => Tool(L.Copy, label, () => RunReadOnly(label, () => CopyToClipboard(text)));

    void SelectDelta(Revision r, FileDelta f)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        ReadDiff(
            new(null, false, r.Id, f, repo!.IgnoreCrAtEol),
            result =>
            {
                var text = result.Source;
                performance.Record(Strings.HistoricalDiff, started);
                Review(details!).Reveal(f.Path);
                revealFile = true;
                mainDiff.Prepared = result;
                detailVersion = FileVersion.At(r, f);
                detailTab = 1;
                detailPath = f.Path;
                preview = text.Length == 0 && !prefs.IgnoreCrAtEol ? Strings.OnlyFileAttributesChanged : text;
            },
            () => pendingDelta = f.Path
        );
    }

    void InspectTab(int tab, Revision r, CommitDetail detail)
    {
        if (inspectorCollapsed)
        {
            Update(() => inspectorCollapsed = false);
            if (detailTab == tab)
                return;
        }
        CancelPreview();
        if (tab != 2)
            ClearTreeBlame(disable: true);
        if (detailTab == tab)
        {
            Invalidate();
            return;
        }
        if (tab == 1)
        {
            var file = detailPath == null ? detail.Files.FirstOrDefault() : detail.Files.FirstOrDefault(f => f.Path == detailPath);
            if (file != null)
            {
                SelectDelta(r, file);
                return;
            }
            // Keep an unchanged file selected. The list still exposes every changed file.
            Update(() =>
            {
                detailVersion = null;
                detailTab = 1;
                preview = "";
            });
            return;
        }
        if (tab == 2)
        {
            var path = detailPath;
            var paths = treePaths;
            ReadView(
                async (source, ct) =>
                {
                    var files = paths ?? await source.Files(r.Id, ct);
                    if (path == null || !files.Contains(path, StringComparer.Ordinal))
                        return (files, text: "");
                    return (files, text: await source.PreviewFile(r.Id, path, ct));
                },
                result =>
                {
                    treePaths = result.files;
                    if (path != null && result.text.Length > 0)
                    {
                        var visible =
                            path.StartsWith(treeDir, StringComparison.Ordinal)
                            && (string.IsNullOrWhiteSpace(treeQuery) ? !path[treeDir.Length..].Contains('/') : Match(path[treeDir.Length..], treeQuery));
                        if (!visible)
                        {
                            treeDir = path[..(path.LastIndexOf('/') + 1)];
                            treeQuery = "";
                            treeLimit = 150;
                        }
                        revealFile = true;
                    }
                    detailTab = 2;
                    preview = result.text;
                }
            );
            return;
        }
        Update(() => detailTab = tab);
    }

    void ToggleHistoryFocus() =>
        Update(() =>
        {
            if (!focusHistory)
                restoreHistoryY = historyScroll.OffsetY;
            focusHistory = !focusHistory;
        });

    bool treeBlame;
    string? treeBlameCommit,
        treeBlamePath,
        treeBlameActive,
        treeBlameError;
    BlameLine[]? treeBlameLines;
    int treeBlameLimit = 200;

    void ClearTreeBlame(bool disable = false)
    {
        if (disable)
            treeBlame = false;
        treeBlameCommit = null;
        treeBlamePath = null;
        treeBlameActive = null;
        treeBlameError = null;
        treeBlameLines = null;
        treeBlameLimit = 200;
    }

    void LoadTreeBlame(Revision r, string path)
    {
        treeBlameCommit = r.Id;
        treeBlamePath = path;
        treeBlameError = null;
        treeBlameLines = null;
        treeBlameActive = null;
        treeBlameLimit = 200;
        ReadView(
            async (source, ct) =>
            {
                try
                {
                    return (Lines: (BlameLine[]?)await source.BlameAt(r.Id, path, ct), Error: (string?)null);
                }
                catch (Exception ex)
                {
                    return (Lines: (BlameLine[]?)null, Error: ex.Message);
                }
            },
            result =>
            {
                treeBlameCommit = r.Id;
                treeBlamePath = path;
                treeBlameLines = result.Lines;
                treeBlameError = result.Error;
                treeBlameActive = result.Lines?.FirstOrDefault()?.Id;
                detailPath = path;
            },
            () => pendingDelta = path
        );
    }

    void OpenBlameInFileTree(string head, string path, BlameLine[] lines, string? activeCommit) =>
        QueryRepository(async token =>
        {
            var current = repo!;
            var files = await current.Files(head, token);
            token.ThrowIfCancellationRequested();
            if (!files.Contains(path, StringComparer.Ordinal))
                throw new InvalidOperationException(Strings.FileMissingFromThisCommitSTree);
            var info = await ReadDetail(current, head, token);
            token.ThrowIfCancellationRequested();
            await GoToCommit(head, token);
            details = info;
            treePaths = files;
            treeDir = path.Contains('/') ? path[..(path.LastIndexOf('/') + 1)] : "";
            treeQuery = "";
            treeLimit = 150;
            detailTab = 2;
            detailPath = path;
            detailVersion = null;
            preview = "";
            revealFile = true;
            treeBlame = true;
            treeBlameCommit = head;
            treeBlamePath = path;
            treeBlameLines = lines;
            treeBlameActive = activeCommit ?? lines.FirstOrDefault()?.Id;
            treeBlameError = null;
            treeBlameLimit = 200;
            Invalidate();
        });

    void ToggleTreeBlame(Revision r, string path)
    {
        if (treeBlame)
        {
            ClearTreeBlame(disable: true);
            if (preview.Length > 0)
            {
                Invalidate();
                return;
            }
            ReadView(
                (source, ct) => source.PreviewFile(r.Id, path, ct),
                text =>
                {
                    preview = text;
                    detailPath = path;
                },
                () => pendingDelta = path
            );
            return;
        }
        treeBlame = true;
        LoadTreeBlame(r, path);
    }

    Node HistoryFile(Revision r)
    {
        if (pendingDelta != null)
            return ReadingFile(pendingDelta);
        if (detailTab == 1 && details is { } d && d.Files.Length > 0 && (detailPath == null || Review(d).Filtered && !Review(d).List.Contains(detailPath)))
            return Box(
                "empty",
                Icon(L.FileText, 22),
                T(Strings.SelectAFileToViewItsDiff, "muted"),
                Review(d).List.Files.Count == 0 ? Btn(Strings.ClearFilter, () => SetReview(Review(d), Review(d).Clear)) : null
            );
        if (detailPath == null)
            return Box("empty", Icon(L.FileText, 22), T(detailTab == 2 ? Strings.SelectAFileToPreview : Strings.NoFileChanges, "muted"));
        if (detailTab == 1 && detailVersion != null)
            return DiffView(detailVersion, preview, history: true);
        var missing = detailTab == 1 || !treeBlame && preview.Length == 0;
        var isImage = ImageFiles.IsRasterImage(detailPath);
        var treeImageVersion = isImage && !missing ? new FileVersion(detailPath, r.Id) : null;
        var treeImage = treeImageVersion != null ? EnsureTreeImageState(treeImageVersion) : null;
        var canZoomImage = treeImage?.After?.Ready == true;
        var canBlame = detailTab == 2 && !missing && !isImage;
        var showingBlame = canBlame && treeBlame;
        var width = InFocusedHistory ? panelWindowWidth : HistoryWidth - FilesWidth(detailTab == 1 ? Panel.HistoryFiles : Panel.Tree);
        var captionReserve =
            canZoomImage ? 174
            : canBlame ? 136
            : 102;
        return Box(
            "column grow",
            Box(
                "fileCaption",
                Hint(detailPath, T(FitLabel(detailPath, width - captionReserve, prefs.Fonts.UiSize - 1, 500, true), "grow small medium")),
                canZoomImage ? ImageZoomToggle() : null,
                canBlame
                    ? Tool(BlameIcon, showingBlame ? Strings.ExitBlame : Strings.Blame, () => ToggleTreeBlame(r, detailPath), "treeBlameBtn" + (showingBlame ? " modeOn" : ""))
                    : null,
                CopyButton(detailPath, Strings.CopyFilePath),
                missing ? null : HistoryZoom()
            ),
            missing ? Box("empty", Icon(L.FileText, 22), T(detailTab == 1 ? Strings.FileUnchangedInThisCommit : Strings.DeletedInThisVersion, "muted small"))
                : isImage ? ImageTreeBody(treeImageVersion!, treeImage)
                : showingBlame ? TreeBlameBody(r, detailPath)
                : TreeDocument(r)
        );
    }

    Node TreeBlameBody(Revision r, string path)
    {
        if (treeBlameError != null && treeBlameCommit == r.Id && treeBlamePath == path)
            return Box("empty", Icon(L.FileText, 22), T(treeBlameError, "muted small"));
        if (treeBlameLines == null || treeBlameCommit != r.Id || treeBlamePath != path)
            return ReadingFile(path);
        return BlameCanvas(
            treeBlameLines,
            treeBlameLines,
            path,
            treeBlameLimit,
            () => Update(() => treeBlameLimit += 200),
            treeBlameActive,
            _ => { },
            id =>
            {
                if (treeBlameActive != id)
                    Update(() => treeBlameActive = id);
            },
            OpenFileCommit,
            r.Id + ":" + path,
            embedded: true
        );
    }

    static readonly SvgDocument FocusCodeIcon = BranchIcon("M3 9V3h6m6 0h6v6m0 6v6h-6m-6 0H3v-6");
    static readonly SvgDocument RestoreCodeIcon = BranchIcon("M3 9h6V3m6 0v6h6m0 6h-6v6m-6 0v-6H3");

    Node HistoryZoom() =>
        Tool(
            InFocusedHistory ? RestoreCodeIcon : FocusCodeIcon,
            InFocusedHistory ? Strings.ExitFocusMode
                : detailTab == 1 ? Strings.ExpandDiff
                : Strings.ZoomIn,
            ToggleHistoryFocus,
            "zoomHistory"
        );

    Node TreeDocument(Revision r)
    {
        var version = new FileVersion(detailPath!, r.Id);
        if (treeDiff?.Version != version || treeDiff.Source != preview)
        {
            treeDiff = new DiffState
            {
                Version = version,
                Source = preview,
                Patch = new("", [], 0, 0),
                Full = new(new(preview), 0),
            };
            panelScrolls["treeDocument"] = (version, treeDiff.ActiveScroll);
        }
        return Box("column grow", treeDiff.FindOpen ? FindBar(treeDiff) : null, CodeBody(treeDiff, null));
    }

    Node InspectorToggle() =>
        Tool(
            inspectorCollapsed ? L.ChevronUp : L.ChevronDown,
            inspectorCollapsed ? Strings.ExpandPanel : Strings.CollapsePanel,
            () => Update(() => inspectorCollapsed = !inspectorCollapsed),
            "toggleInspector"
        );

    Node InspectorSize() =>
        Tool(
            expanded && !inspectorCollapsed ? L.Minimize2 : L.Maximize2,
            expanded && !inspectorCollapsed ? Strings.RestoreHeight : Strings.Maximize,
            () =>
                Update(() =>
                {
                    expanded = inspectorCollapsed || !expanded;
                    inspectorCollapsed = false;
                }),
            "resizeInspector"
        );

    // Keep the lower pane mounted while Git reads the file statistics. Showing
    // only metadata from the selected row avoids displaying the previous commit.
    Node PendingInspector(Revision r) =>
        Box(
            "inspector"
                + (
                    inspectorCollapsed ? " foldedInspector"
                    : expanded ? " tall"
                    : ""
                ),
            Box(
                "detailHeader",
                Box("detailTab under", T(Strings.Details, "accent strong")),
                Box("detailTab", T(Strings.InspectorChanges, "medium")),
                Box("detailTab", T(Strings.FileTree, "medium")),
                Gap(),
                InspectorSize(),
                InspectorToggle()
            ),
            inspectorCollapsed ? null : CommitOverview(r, null)
        );

    Node Inspector(Revision r, CommitDetail d)
    {
        Node Tab(string label, int n) =>
            Hit(
                "detailTab" + (detailTab == n ? " under" : "") + " inspect" + n,
                () => InspectTab(n, r, d),
                T(label, detailTab == n ? "accent strong" : "medium"),
                n == 1 ? CountBadge(d.Files.Length) : null
            );
        return Box(
            "inspector"
                + (
                    inspectorCollapsed ? " foldedInspector"
                    : expanded ? " tall"
                    : detailTab == 1 ? " extended codeInspector"
                    : detailTab != 0 ? " extended"
                    : ""
                ),
            Box(
                "detailHeader",
                Tab(Strings.Details, 0),
                Tab(Strings.InspectorChanges, 1),
                Tab(Strings.FileTree, 2),
                Gap(),
                detailTab != 1
                    ? Btn(
                        Strings.ViewDiff,
                        () =>
                        {
                            expanded = true;
                            InspectTab(1, r, d);
                        },
                        L.FileCode,
                        "flat viewDiff"
                    )
                    : Btn(
                        Strings.FullPatch,
                        () => ReadView(async (source, ct) => FullPatch.Parse(await source.Patch(r.Id, ct: ct), d.Files, ct), patch => OpenPatch(r, patch, detailPath)),
                        L.FileText,
                        "flat openFullPatch"
                    ),
                Box("vline"),
                InspectorSize(),
                InspectorToggle()
            ),
            inspectorCollapsed ? null
                : detailTab == 0 ? CommitOverview(r, d)
                : Box("body", detailTab == 1 ? DeltaPane(r, d) : TreePane(r), Splitter(detailTab == 1 ? Panel.HistoryFiles : Panel.Tree), HistoryFile(r))
        );
    }

    Node CommitOverview(Revision r, CommitDetail? d)
    {
        var body = Box(
            "messageBody scroll grow",
            MessageText(r.Subject, "wrap small strong commitSubject"),
            d is { Body.Length: > 0 } ? MessageText(d.Body, "wrap small muted commitBody") : null
        );
        body.Key = r.Id;
        TrackPanel("message", body);
        var meta = Box("commitMeta", T(Strings.Commit, "tiny muted"), T(r.Short, "mono"), CopyButton(r.Id, Strings.CopyFullCommitHash));
        if (r.Parents.Length > 0)
        {
            meta.Children.Add(Box("vline"));
            meta.Children.Add(T(Strings.InspectorParent, "tiny muted"));
            foreach (var hash in r.Parents.Take(2))
            {
                var index = Array.FindIndex(HistoryRows, x => x.Id == hash);
                meta.Children.Add(
                    Hint(
                        index >= 0 ? Strings.ViewParent : Strings.CopyParentHash,
                        Hit(
                            "line parentLink",
                            () =>
                            {
                                if (index >= 0)
                                {
                                    if (VisibleHistory(HistoryRows).BinarySearch(index) < 0)
                                    {
                                        NavigateCommit(hash);
                                        return;
                                    }
                                    PickCommit(hash, KeyModifiers.None, index);
                                }
                                else
                                    RunReadOnly(Strings.CopyParentHash, () => CopyToClipboard(hash, Strings.ParentHashCopied));
                            },
                            T(hash[..8], "accent mono")
                        )
                    )
                );
            }
        }
        var message = Box(
            "messagePane",
            Box("line person", prefs.DetailAvatars ? Avatar(r, 40) : null, Box("column grow", T(r.Author, "strong"), T(r.Mail, "tiny muted")), DetailTime(r.When.LocalDateTime)),
            body,
            meta
        );
        SizeMessage(message);
        return Box(
            "body",
            message,
            Splitter(Panel.Message),
            d != null
                ? DeltaPane(r, d)
                : Box("changePane grow", singleRequest != null ? null : Box("empty", Btn(Strings.Retry, () => PickCommit(r.Id, KeyModifiers.None), L.RefreshCw)))
        );
    }

    Node DetailTime(DateTime when)
    {
        var box = Box("line detailDate", T(CommitTime.Format(when, prefs.CommitTimeFormat), "tiny muted"));
        return prefs.CommitTimeFormat == CommitTimeFormat.Absolute ? box : Hint(CommitTime.Full(when), box);
    }

    static Node DeltaMeter(FileDelta f, int max)
    {
        if (f.Binary)
            return T(Strings.Binary, "tiny muted");
        var total = f.Added + f.Deleted;
        var width = total == 0 ? 0 : Math.Clamp((int)Math.Ceiling(6 * Math.Sqrt((double)total / max)), 1, 6);
        if (f.Added > 0 && f.Deleted > 0)
            width = Math.Max(2, width);
        var plus =
            f.Added == 0 ? 0
            : f.Deleted == 0 ? width
            : Math.Clamp((int)Math.Round((double)f.Added * width / total), 1, width - 1);
        var meter = ListBox(
            "deltaMeter",
            Enumerable
                .Range(0, 6)
                .Select(i =>
                    Box(
                        "meterBit"
                            + (
                                i < plus ? " ins"
                                : i < width ? " del"
                                : ""
                            )
                    )
                )
        );
        var totals = $"+{f.Added} −{f.Deleted}";
        meter.Children.Add(T(totals, "tiny muted meterTotals"));
        return Hint(totals, meter);
    }

    Node DeltaPane(Revision r, CommitDetail d)
    {
        var review = Review(d);
        if (detailTab == 1)
            return ReviewPane(r, review);
        var overview = HistoryWidth - MessageWidth;
        var compact = overview < 410 + 16 * ExtraFontSize;
        var labels = HistoryLabels(d.Files);
        int size = prefs.Fonts.UiSize - 1,
            tiny = Math.Max(11, size - 1);
        // Exclude margins, scrollbar, file icons and row gaps. Give the
        // filename (including a distinguishing directory) first choice.
        var available = overview - (NarrowWindow ? 90 : 114);
        var max = review.Max;
        Node Row(FileDelta f)
        {
            var duplicate = labels.TryGetValue(f.Path, out var unique);
            var name = unique ?? Path.GetFileName(f.Path);
            var width = available - (f.Binary ? 3 * tiny : Math.Max(compact ? 29 : 46, LabelWidth($"+{f.Added} −{f.Deleted}", tiny, 400)));
            var caption = FitLabel(name, width, size);
            var path = f.Previous == null ? f.Path : f.Path + Strings.InspectorWas + f.Previous;
            var directory =
                f.Previous != null ? Strings.Was + f.Previous
                : duplicate ? ""
                : Path.GetDirectoryName(f.Path)?.Replace('\\', '/') ?? "";
            var room = width - LabelWidth(caption, size, 400);
            var extra = caption == name && room >= tiny * 4 ? FitLabel(directory, room, tiny, path: true) : "";
            var status = f.Status.ToString();
            var row = Hit(
                "deltaRow" + (compact ? " compactMeter" : "") + (detailPath == f.Path ? " chosen" : ""),
                () => SelectDelta(r, f),
                Box("deltaKind kind" + status, T(status, "medium")),
                FileIcon(f.Path),
                FileHint(path, T(caption, "small fileBase")),
                extra is "" or "…" ? Gap() : FileHint(path, T(extra, "tiny muted grow")),
                DeltaMeter(f, max)
            );
            row.Key = f.Path;
            row.AriaLabel = f.Path;
            AttachCommitFileMenu(row, r, f);
            return row;
        }
        var files = ListBox("scroll deltaFiles grow", d.Files.Take(changeLimit).Select(Row));
        files.Key = r.Id;
        TrackPanel("changes", files);
        if (d.Files.Length > changeLimit)
            GrowAtEnd(files, () => changeLimit += 100);
        return Box(
            "changePane grow",
            Box(
                "deltaSummary",
                T(Strings.FilesChanged(d.Files.Length), "strong small grow"),
                T("+" + d.Added, "addedText mono"),
                T("−" + d.Deleted, "deletedText mono"),
                d.Files.Length > 1 ? Tool(L.Search, Strings.FilterChangedFiles, FocusReview, "openReview") : null
            ),
            files
        );
    }

    ScrollController? watchedFiles;
    Element? watchedRow;
    double previousHeight,
        rowTop,
        rowBottom;

    void RevealFileRow(Div list)
    {
        var scroll = list.ScrollController!;
        var path = detailPath;
        var reveal = revealFile;
        revealFile = false;
        Root!.RequestAfterLayout(() =>
        {
            if (!IsMounted || detailPath != path || scroll.Element is not { } panel)
                return;
            var row = path == null ? null : panel.Children.FirstOrDefault(x => x.AriaLabel == path);
            if (row != watchedRow || scroll != watchedFiles)
                previousHeight = 0;
            watchedFiles = scroll;
            watchedRow = row;
            FollowFileRow(reveal);
        });
    }

    void FollowFileRow(bool reveal = false)
    {
        if (watchedFiles is not { } scroll || scroll.Element is not { } panel || watchedRow is not { } row || row.Parent != panel || detailPath != row.AriaLabel)
            return;
        var area = panel.BoundingRect;
        if (area.Height <= 0 || !reveal && Math.Abs(previousHeight - area.Height) < .5)
            return;
        // A resize must not undo an intentional scroll away from the selected file.
        var wasVisible = previousHeight > 0 && rowTop >= scroll.OffsetY - 1 && rowBottom <= scroll.OffsetY + previousHeight + 1;
        var rect = row.BoundingRect;
        previousHeight = area.Height;
        rowTop = scroll.OffsetY + rect.Top - area.Top;
        rowBottom = rowTop + rect.Height;
        if (!reveal && !wasVisible)
            return;
        double delta = rect.Top < area.Top ? rect.Top - area.Top : Math.Max(0, rect.Bottom - area.Bottom);
        if (Math.Abs(delta) > .5)
            scroll.JumpTo(0, Math.Clamp(scroll.OffsetY + delta, 0, scroll.MaxOffset.Y));
    }

    Div TreeDocument()
    {
        var document = Document(preview, false, detailPath);
        document.Key = detailPath;
        return TrackPanel("treeDocument", document);
    }

    Node TreePane(Revision r)
    {
        void Go(string dir) =>
            Update(() =>
            {
                CancelPreview();
                treeDir = dir;
                treeQuery = "";
                treeLimit = 150;
                detailPath = null;
                preview = "";
            });
        var names = treePaths!.Where(p => p.StartsWith(treeDir, StringComparison.Ordinal)).Select(p => p[treeDir.Length..]);
        var search = !string.IsNullOrWhiteSpace(treeQuery);
        static string ChildName(string name)
        {
            var separator = name.IndexOf('/');
            return separator < 0 ? name : name[..(separator + 1)];
        }
        var children = search ? names.Where(n => Match(n, treeQuery)) : names.Select(ChildName).Distinct().OrderByDescending(n => n.EndsWith('/'));
        if (revealFile && detailPath != null && detailPath.StartsWith(treeDir, StringComparison.Ordinal))
        {
            var selectedName = detailPath[treeDir.Length..];
            var index = children.Index().FirstOrDefault(item => item.Item == selectedName).Index;
            treeLimit = Math.Max(treeLimit, index + 1);
        }
        var visible = children.Take(treeLimit + 1).ToArray();
        var labels = search ? FileLabels.Disambiguate(visible) : null;
        Node Entry(string name)
        {
            var path = treeDir + name;
            var folder = name.EndsWith('/');
            void Open()
            {
                if (folder)
                {
                    Go(path);
                    return;
                }
                if (treeBlame && !ImageFiles.IsRasterImage(path))
                {
                    LoadTreeBlame(r, path);
                    return;
                }
                ClearTreeBlame();
                ReadView(
                    (source, ct) => source.PreviewFile(r.Id, path, ct),
                    text =>
                    {
                        preview = text;
                        detailPath = path;
                    },
                    () => pendingDelta = path
                );
            }
            var width = FilesWidth(Panel.Tree) - (folder ? 78 : 58);
            var label =
                labels != null && labels.TryGetValue(name, out var distinct)
                    ? FitLabel(distinct, width, prefs.Fonts.UiSize - 1)
                    : FitLabel(name.TrimEnd('/'), width, prefs.Fonts.UiSize - 1, path: search);
            var row = Hit(
                "treeEntry" + (detailPath == path ? " chosen" : ""),
                Open,
                folder ? Icon(L.Folder, 15, "muted") : FileIcon(name),
                FileHint(path, T(label, "grow small")),
                folder ? Icon(L.ChevronRight, 12, "muted") : null
            );
            row.Key = path;
            row.AriaLabel = path;
            AttachTreeEntryMenu(row, r, path, folder);
            return row;
        }
        var list = ListBox("scroll grow treeEntries", visible.Take(treeLimit).Select(Entry));
        list.Key = treeDir + "#" + treeQuery;
        TrackPanel("files", list);
        if (visible.Length > treeLimit)
            GrowAtEnd(list, () => treeLimit += 150);
        if (visible.Length == 0)
            list.Children.Add(T(search ? Strings.NoMatchesInThisScope : Strings.NoFiles, "muted small wrap"));
        RevealFileRow(list);
        void WholeVersion() =>
            Update(() =>
            {
                CancelPreview();
                treeDir = "";
                treeLimit = 150;
                revealFile = detailPath != null && Match(detailPath, treeQuery);
            });
        var pane = Box(
            "browserPane",
            Box(
                "line treeTop",
                treeDir == "" ? null : Tool(L.ArrowLeft, Strings.ParentFolder, () => Go(treeDir[..(treeDir.TrimEnd('/').LastIndexOf('/') + 1)])),
                Search(
                    treeDir == "" ? Strings.SearchRevisionFiles : treeDir,
                    treeQuery,
                    q =>
                        Update(() =>
                        {
                            treeLimit = 150;
                            treeQuery = q;
                        }),
                    "treeSearch"
                )
            ),
            search && treeDir != ""
                ? Box(
                    "column treeScope",
                    Hint(treeDir, T(FitLabel(treeDir, FilesWidth(Panel.Tree) - 30, Math.Max(11, prefs.Fonts.UiSize - 2), path: true), "tiny muted")),
                    Btn(Strings.SearchEntireRevision, WholeVersion, null, "flat accent entireTree")
                )
                : null,
            list
        );
        pane.Style = $"width:{FilesWidth(Panel.Tree)}px";
        return pane;
    }
}
