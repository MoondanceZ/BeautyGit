namespace BeautyGit;

public sealed partial class MainPage
{
    string fileQuery = "";
    bool fileTree;
    readonly HashSet<string> foldedPaths = [];
    WorkList? workList;
    const int WorkRowPitch = 35;
    static readonly SvgDocument FileListIcon = BranchIcon("M4 6h1m4 0h11M4 12h1m4 0h11M4 18h1m4 0h11");

    sealed record WorkListRow(string Path, int Depth, Change? Item);

    sealed class WorkGroup
    {
        public readonly Change[] Files,
            Visible;
        public readonly List<WorkListRow> Rows = [];
        public readonly string Prefix;
        public readonly int Total;

        public WorkGroup(MainPage owner, IEnumerable<Change> source, string prefix)
        {
            Prefix = prefix;
            var filter = owner.fileQuery.Trim().Replace('\\', '/');
            var all = source.ToArray();
            Total = all.Length;
            Files = filter.Length == 0 ? all : all.Where(c => Match(c.Path, filter) || Match(c.From, filter)).ToArray();
            if (!owner.fileTree)
            {
                Visible = Files;
                foreach (var change in Files)
                    Rows.Add(new(change.Path, 0, change));
                return;
            }
            // Slash sorts before any legal filename character in this key, so
            // children remain together even next to 'src.cs' or 'src-test'.
            HashSet<string> seen = [];
            List<Change> visible = [];
            foreach (var c in Files.OrderBy(x => x.Path.Replace('/', '\0'), StringComparer.Ordinal))
            {
                var depth = 0;
                var hidden = false;
                for (var at = c.Path.IndexOf('/'); at >= 0; at = c.Path.IndexOf('/', at + 1))
                {
                    var path = c.Path[..at];
                    if (seen.Add(path))
                        Rows.Add(new(path, depth, null));
                    if (owner.foldedPaths.Contains(prefix + path))
                    {
                        hidden = true;
                        break;
                    }
                    depth++;
                }
                if (!hidden)
                {
                    Rows.Add(new(c.Path, depth, c));
                    visible.Add(c);
                }
            }
            Visible = [.. visible];
        }
    }

    sealed class WorkList(MainPage owner, Change[] files)
    {
        public readonly Change[] Source = files;
        public int StagedCount => Index.Total;
        public int HiddenStaged => Index.Total - Index.Files.Length;
        public readonly WorkGroup Conflicts = new(owner, files.Where(c => c.Conflict), "!");
        public readonly WorkGroup Changes = new(owner, files.Where(c => c.Unstaged), "-");
        public readonly WorkGroup Index = new(owner, files.Where(c => c.Staged), "+");
        public bool Empty => Conflicts.Files.Length + Index.Files.Length + Changes.Files.Length == 0;
    }

    void FilterFiles(string value, bool tree) =>
        Update(() =>
        {
            fileQuery = value;
            fileTree = tree;
            workList = null;
            foldedPaths.Clear();
            ClearFileSelection();
            if (panelScrolls.TryGetValue("workFiles", out var panel))
                panel.Scroll.JumpTo(0, 0);
        });

    Div WorkToolbar() =>
        Box(
            "line workToolbar",
            Search(Strings.FindFileOrPath, fileQuery, v => FilterFiles(v, fileTree), "fileQuery"),
            Tool(fileTree ? FileListIcon : L.Folder, fileTree ? Strings.WorkListFlatList : Strings.WorkListGroupByFolder, () => FilterFiles(fileQuery, !fileTree), "fileTree"),
            discardBackups.ContainsKey(repo!.Root) ? Tool(L.Undo2, Strings.UndoLastDiscard, OfferUndo, "undoDiscard") : null
        );

    Node FileGroups(Snapshot s, WorkList list)
    {
        var panel = TrackPanel(
            "workFiles",
            Box(
                "fileGroups grow scroll",
                s.Pending is { } pending ? PendingBanner(pending) : null,
                s.Merging && s.Rebase == null
                    ? Box(
                        "line mergeBanner",
                        T(Strings.Merging, "accent grow"),
                        Btn(Strings.Abort, () => ConfirmGit(Strings.AbortMerge, Strings.DiscardConflictResolutionsForThisMerge, "abort"))
                    )
                    : null
            )
        );
        panel.Style = $"min-height:{MinWorkListHeight}px;";
        var scroll = panelScrolls["workFiles"].Scroll;
        double y = scroll.OffsetY,
            height = Math.Max(800, scroll.ViewportSize.Height);
        var top = 0;
        var windowed = false;
        void Add(string title, WorkGroup group, bool index, bool conflict = false)
        {
            var folded = closedGroups.Contains(title);
            int count = group.Rows.Count,
                first = 0,
                end = count;
            top += 33;
            if (!folded && count > 120)
            {
                windowed = true;
                first = Math.Clamp((int)((y - top) / WorkRowPitch) - 32, 0, count);
                end = Math.Clamp((int)((y + height - top) / WorkRowPitch) + 32, first, count);
            }
            panel.Children.Add(ChangeGroup(title, group, first, end, index, conflict));
            if (!folded && count > 0)
                top += WorkRowPitch * count + 1;
        }
        if (list.Conflicts.Files.Length > 0)
            Add(ConflictGroup(s), list.Conflicts, false, true);
        Add(Strings.Unstaged, list.Changes, false);
        Add(Strings.Staged, list.Index, true);
        if (windowed)
            panel.OnScroll = e =>
            {
                if (e.Target == e.CurrentTarget && Math.Abs(e.Offset.Y - y) > 280)
                    Invalidate();
            };
        return panel;
    }

    Node FileWindow(WorkGroup group, int first, int end, Func<Change, Div> row)
    {
        var box = Box("column workRows");
        void Spacer(int count, string key)
        {
            if (count > 0)
                box.Children.Add(new Div { Key = key, Style = $"height:{count * WorkRowPitch - 2}px;flex-shrink:0" });
        }
        Spacer(first, "/before");
        for (var i = first; i < end; i++)
        {
            var line = group.Rows[i];
            Div node;
            if (line.Item != null)
                node = row(line.Item);
            else
            {
                var key = group.Prefix + line.Path;
                var closed = foldedPaths.Contains(key);
                node = Hit(
                    "line dirEntry",
                    () =>
                        Update(() =>
                        {
                            if (!foldedPaths.Add(key))
                                foldedPaths.Remove(key);
                            workList = null;
                            ClearFileSelection();
                        }),
                    Icon(closed ? L.ChevronRight : L.ChevronDown, 13, "muted"),
                    Icon(closed ? L.Folder : L.FolderOpen, 15, "muted"),
                    T(Path.GetFileName(line.Path), "small grow")
                );
                node.Key = "/dir/" + line.Path;
                node.AriaLabel = line.Path;
            }
            if (line.Depth > 0)
                node.Style = $"padding-left:{8 + Math.Min(8, line.Depth) * 12}px";
            box.Children.Add(node);
        }
        Spacer(group.Rows.Count - end, "/after");
        return box;
    }
}
