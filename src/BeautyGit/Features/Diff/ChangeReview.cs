namespace BeautyGit;

public sealed partial class MainPage
{
    // Keep only explicit review marks across commits, never a second copy of their diffs.
    readonly Dictionary<(string Root, string Id), HashSet<string>> reviewedFiles = [];
    readonly Ref<Element> reviewSearch = new();
    ChangeReview? changeReview;

    sealed class ChangeReview(CommitDetail detail)
    {
        public readonly CommitDetail Detail = detail;
        public readonly int Max = detail.Files.Select(f => f.Added + f.Deleted).DefaultIfEmpty(1).Max();
        public readonly char[] Kinds = detail.Files.Select(f => f.Status).Distinct().Order().ToArray();
        public string Query = "";
        public char? Kind;
        public bool Tree,
            Largest;
        public bool Filtered => Kind != null || !string.IsNullOrWhiteSpace(Query);
        public readonly HashSet<string> Closed = new(StringComparer.Ordinal);
        public ChangeListing? Cache;
        public ChangeListing List => Cache ??= new(Detail.Files, Query, Kind, Tree, Largest, Closed);

        public void Clear()
        {
            Query = "";
            Kind = null;
            Closed.Clear();
            Cache = null;
        }

        public void Reveal(string path)
        {
            if (Filtered && !List.Contains(path))
                Clear();
            if (Tree && Closed.RemoveWhere(p => path.StartsWith(p + "/", StringComparison.Ordinal)) > 0)
                Cache = null;
        }
    }

    ChangeReview Review(CommitDetail detail)
    {
        if (!ReferenceEquals(changeReview?.Detail, detail))
            changeReview = new(detail);
        return changeReview;
    }

    void SetReview(ChangeReview view, Action change, bool clearFolds = true, bool keepScroll = false) =>
        Update(() =>
        {
            CancelPreview();
            change();
            if (clearFolds)
                view.Closed.Clear();
            view.Cache = null;
            if (keepScroll)
                return;
            changeLimit = InitialChangeLimit;
            revealFile = detailPath != null && view.List.RowOf(detailPath) >= 0;
            if (!revealFile && panelScrolls.TryGetValue("changes", out var p))
                p.Scroll.JumpTo(0, 0);
        });

    void FocusReview()
    {
        CancelPreview();
        Update(() =>
        {
            inspectorCollapsed = false;
            if (detailTab != 1)
            {
                // The overview can still hold a file-tree preview, not a patch.
                detailPath = null;
                detailVersion = null;
                preview = "";
                detailTab = 1;
            }
            focusHistory = false;
        });
        Root!.RequestAfterLayout(() => reviewSearch.Current?.Focus(new FocusOptions { Origin = FocusOrigin.Keyboard }));
    }

    void ReviewStep(Revision revision, ChangeReview view, int direction)
    {
        if (view.List.Step(pendingDelta ?? detailPath, direction) is { } target)
            SelectDelta(revision, target);
    }

    bool ReviewKey(KeyEvent e)
    {
        if (
            dialog != null
            || home
            || page != "history"
            || inspectorCollapsed
            || details == null
            || ViewedCommit == null
            || tabRead != null
            || detailTab == 2
            || selectedCommits.Count >= 2
            || details.Files.Length == 0
        )
            return false;
        var view = Review(details);
        if (detailTab != 1)
            return false;
        else if (e.Modifiers == KeyModifiers.Alt && e.Key is "ArrowDown" or "Down" or "ArrowUp" or "Up")
            ReviewStep(HistoryRows[selected], view, e.Key is "ArrowDown" or "Down" ? 1 : -1);
        else if (e.Key == "Escape" && view.Filtered && !InFocusedHistory && (e.Target is not InputElement || reviewSearch.Current?.IsFocused == true))
            SetReview(view, view.Clear);
        else
            return false;
        e.StopPropagation();
        e.PreventDefault();
        return true;
    }

    static string KindName(char kind) =>
        kind switch
        {
            'A' => Strings.Added,
            'M' => Strings.Modified,
            'D' => Strings.Delete,
            'R' => Strings.Rename,
            'C' => Strings.TagActionsCopy,
            'T' => Strings.TypeChanged,
            _ => kind.ToString(),
        };

    Node ReviewToolbar(Revision revision, ChangeReview view)
    {
        var search = Search(Strings.FilterFilesOrPaths, view.Query, value => SetReview(view, () => view.Query = value), "reviewQuery");
        var input = (Input)search.Children[1];
        input.Ref = reviewSearch;
        input.Class += " reviewInput";
        input.AriaLabel = Strings.FilterChangedFilesOrPaths;
        input.OnKeyDown = e =>
        {
            if (e.IsComposing || e.Modifiers != KeyModifiers.None)
                return;
            if (e.Key is "ArrowUp" or "Up" or "ArrowDown" or "Down")
                ReviewStep(revision, view, e.Key is "ArrowDown" or "Down" ? 1 : -1);
            else if (e.Key == "Enter")
            {
                var list = view.List;
                var path = pendingDelta ?? detailPath;
                if (path != null && list.Contains(path))
                {
                    view.Reveal(path);
                    Update(() => revealFile = true);
                }
                else
                    ReviewStep(revision, view, 1);
            }
            else
                return;
            e.PreventDefault();
            e.StopPropagation();
        };
        var collapsed = view.Closed.Count > 0;
        void Fold() =>
            SetReview(
                view,
                () =>
                {
                    if (collapsed)
                        view.Closed.Clear();
                    else
                        view.Closed.UnionWith(view.List.Folders);
                },
                false
            );
        void Options(MenuItems menu)
        {
            void Type(char? kind, string title) =>
                menu.Add("type" + (kind?.ToString() ?? "All"), view.Kind == kind ? L.Check : L.File, title, () => SetReview(view, () => view.Kind = kind));
            Type(null, Strings.AllTypes);
            foreach (var kind in view.Kinds)
                Type(kind, KindName(kind));
            menu.Divider();
            menu.Add("mostChanged", view.Largest ? L.Check : L.ArrowDownWideNarrow, Strings.MostChangedLinesFirst, () =>
                SetReview(view, () => view.Largest = !view.Largest, false)
            );
            if (view.Filtered)
                menu.Add("clearFilter", L.X, Strings.ClearFilter, () => SetReview(view, view.Clear));
            menu.Divider();
            menu.Add("previousFile", L.ArrowUp, Strings.PreviousFile, () => ReviewStep(revision, view, -1), "Alt+↑", view.List.Files.Count > 0);
            menu.Add("nextFile", L.ArrowDown, Strings.NextFile, () => ReviewStep(revision, view, 1), "Alt+↓", view.List.Files.Count > 0);
        }
        var anchor = new Ref<Element>();
        var options = Hit(
            "tool reviewOptions" + (view.Kind != null || view.Largest ? " chosen" : ""),
            () =>
            {
                if (anchor.Current is { } button)
                    OpenActions(button.BoundingRect.Center, Options);
            },
            Icon(view.Largest ? L.ArrowDownWideNarrow : L.SlidersHorizontal, 15)
        );
        options.Ref = anchor;
        options.AriaLabel = Strings.FilterSortAndJumpToFile;
        return Box(
            "line reviewToolbar",
            search,
            Tool(view.Tree ? L.List : L.Folder, view.Tree ? Strings.FlatList : Strings.GroupByFolder, () => SetReview(view, () => view.Tree = !view.Tree), "reviewTree"),
            view.Tree && view.List.Folders.Count > 0 ? Tool(L.ChevronsUpDown, collapsed ? Strings.ExpandAllFolders : Strings.CollapseAllFolders, Fold, "reviewFold") : null,
            Hint(options.AriaLabel, options)
        );
    }

    Node ReviewMark(Revision revision, FileDelta file)
    {
        var key = (repo!.Root, revision.Id);
        var marked = reviewedFiles.TryGetValue(key, out var set) && set.Contains(file.Path);
        var label = marked ? Strings.MarkUnreviewed : Strings.MarkReviewed;
        var btn = Hit(
            "clear reviewMark" + (marked ? " marked" : ""),
            () =>
                Update(() =>
                {
                    if (!reviewedFiles.TryGetValue(key, out var marks))
                        reviewedFiles[key] = marks = new(StringComparer.Ordinal);
                    if (!marks.Add(file.Path))
                        marks.Remove(file.Path);
                    if (marks.Count == 0)
                        reviewedFiles.Remove(key);
                }),
            Icon(marked ? L.CircleCheck : L.Circle, 14)
        );
        btn.AriaLabel = label + " " + file.Path;
        return Hint(label, btn);
    }

    Node ReviewSummary(Revision r, ChangeReview view)
    {
        var list = view.List;
        var count = view.Detail.Files.Length;
        var kind = view.Kind is { } k ? KindName(k) + " " : "";
        var summary = $"{kind}{list.Files.Count} / {count}";
        var left = view.Filtered
            ? Hint(Strings.ClearFilter, Hit("line grow clearReview", () => SetReview(view, view.Clear), T(summary, "tiny accent"), Icon(L.X, 12, "accent")))
            : Hint(
                Strings.FilesLinesAddedRemoved(count, view.Detail.Added, view.Detail.Deleted),
                Box("line grow reviewStats", T("+" + view.Detail.Added, "tiny addedText"), T("−" + view.Detail.Deleted, "tiny deletedText"))
            );
        if (!prefs.ShowReviewMarks)
            return Box("line reviewSummary", left);
        var done = reviewedFiles.GetValueOrDefault((repo!.Root, r.Id))?.Count ?? 0;
        return Box(
            "line reviewSummary",
            left,
            Hint(Strings.ReviewedOfFilesThisSessionClickA(done, count), T(Strings.Reviewed(done, count), done > 0 ? "tiny accent" : "tiny muted"))
        );
    }

    Div ReviewRow(Revision r, ChangeReview view, ChangeListing.Row row, Dictionary<string, string> labels, int width)
    {
        var indent = Math.Min(12 * row.Depth, Math.Max(0, width - 151));
        if (row.File is not { } file)
        {
            var closed = view.Closed.Contains(row.Path);
            var dir = Hit(
                "line dirEntry reviewDir",
                () =>
                    SetReview(
                        view,
                        () =>
                        {
                            if (!view.Closed.Add(row.Path))
                                view.Closed.Remove(row.Path);
                        },
                        false,
                        keepScroll: true
                    ),
                Icon(closed ? L.ChevronRight : L.ChevronDown, 13, "muted"),
                Icon(closed ? L.Folder : L.FolderOpen, 14, "muted"),
                Hint(row.Path, T(Path.GetFileName(row.Path), "small grow")),
                T(row.Count.ToString(), "tiny muted")
            );
            dir.Key = "/dir/" + row.Path;
            dir.AriaLabel = row.Path + "/";
            dir.Style = $"padding-left:{3 + indent}px";
            AttachTreeEntryMenu(dir, r, row.Path, true);
            return dir;
        }
        var path = file.Path;
        // The optional review button occupies 22 px plus the 5 px row gap.
        var contentWidth = width - indent - (prefs.ShowReviewMarks ? 27 : 0);
        var compact = contentWidth < 203 + 8 * ExtraFontSize;
        var available = contentWidth - (compact ? 62 : 81);
        var size = prefs.Fonts.UiSize - 1;
        var label = Path.GetFileName(path);
        if (!view.Tree && labels.TryGetValue(path, out var unique))
        {
            // For duplicate basenames keep the extension and shorten the directory first.
            var slash = unique.LastIndexOf('/');
            var room = slash > 0 ? available - LabelWidth(unique[slash..], size, 400) : 0;
            label = room >= size * 2 ? FitLabel(unique[..slash], room, size, path: true) + unique[slash..] : unique;
        }
        var name = FileHint(path, T(FitLabel(label, available, size), "small grow"));
        var node = Hit(
            "deltaRow reviewFile" + ((pendingDelta ?? detailPath) == path ? " chosen" : ""),
            () => SelectDelta(r, file),
            Box("deltaKind kind" + file.Status, T(file.Status.ToString(), "medium")),
            compact ? null : FileIcon(path),
            name,
            prefs.ShowReviewMarks ? ReviewMark(r, file) : null
        );
        node.Style = $"padding-left:{4 + indent}px";
        node.Key = path;
        node.AriaLabel = path;
        AttachCommitFileMenu(node, r, file);
        PrepareOnHover(node, new(null, false, r.Id, file, repo!.IgnoreCrAtEol));
        return node;
    }

    Node ReviewPane(Revision r, ChangeReview view)
    {
        var width = FilesWidth(Panel.HistoryFiles);
        var list = view.List;
        var labels = HistoryLabels(view.Detail.Files);
        if (revealFile && detailPath != null)
            changeLimit = Math.Max(changeLimit, list.RowOf(detailPath) + 1);
        var files = ListBox("scroll deltaFiles grow", list.Rows.Take(changeLimit).Select(row => ReviewRow(r, view, row, labels, width)));
        files.Key = r.Id;
        TrackPanel("changes", files);
        if (list.Rows.Count == 0)
            files.Children.Add(T(Strings.NoMatchingChanges, "tiny muted wrap"));
        else if (list.Rows.Count > changeLimit)
            GrowAtEnd(files, () => changeLimit += 100);
        RevealFileRow(files);
        var pane = Box("browserPane reviewPane", ReviewToolbar(r, view), ReviewSummary(r, view), files);
        pane.Style = $"width:{width}px";
        return pane;
    }
}
