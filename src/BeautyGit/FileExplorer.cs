namespace BeautyGit;

public sealed partial class MainPage
{
    sealed record ExplorerEntry(string Path, bool Folder);

    sealed class ExplorerState
    {
        public bool Visible,
            IncludeIgnored;
        public string Query = "";
        public int Limit = 120;
        public readonly HashSet<string> Expanded = [];
        public readonly ScrollController Scroll = new() { ScrollAnchoring = false };
        public CancellationTokenSource? Loading;
        public string? Error;
        public ExplorerIndex? Index;

        public void Release()
        {
            Loading?.Cancel();
            Index = null;
        }
    }

    // Build the hierarchy once off the UI thread. Only create controls for expanded rows.
    sealed class ExplorerIndex
    {
        readonly Dictionary<string, List<ExplorerEntry>> children = [];
        readonly List<ExplorerEntry> files;

        public ExplorerIndex(string[] paths)
        {
            children[""] = [];
            files = new(paths.Length);
            // Git already deduplicates tracked entries. Handle tracked/untracked overlaps
            // without keeping a second hash table of every filename.
            Array.Sort(paths, StringComparer.Ordinal);
            string? previous = null;
            var lookup = children.GetAlternateLookup<ReadOnlySpan<char>>();
            foreach (var path in paths)
            {
                if (path == previous || path.EndsWith('/')) // Git reports nested repositories as one directory.
                    continue;
                previous = path;
                var parent = "";
                for (var i = path.IndexOf('/'); i >= 0; i = path.IndexOf('/', i + 1))
                {
                    if (!lookup.TryGetValue(path.AsSpan(0, i), out var folder, out _))
                    {
                        folder = path[..i];
                        children[folder] = [];
                        children[parent].Add(new(folder, true));
                    }
                    parent = folder;
                }
                var file = new ExplorerEntry(path, false);
                children[parent].Add(file);
                files.Add(file);
            }
            foreach (var list in children.Values)
                list.Sort((a, b) => a.Folder != b.Folder ? b.Folder.CompareTo(a.Folder) : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        }

        public IEnumerable<ExplorerEntry> Rows(ExplorerState state, string parent = "")
        {
            if (state.Query.Length != 0)
            {
                var query = state.Query.Trim().Replace('\\', '/');
                foreach (var file in files)
                    if (Match(file.Path, query))
                        yield return file;
                yield break;
            }
            foreach (var entry in children[parent])
            {
                yield return entry;
                if (entry.Folder && state.Expanded.Contains(entry.Path))
                    foreach (var child in Rows(state, entry.Path))
                        yield return child;
            }
        }
    }

    readonly Dictionary<string, ExplorerState> explorers = new(Projects.Paths);
    bool ExplorerVisible => !home && repo != null && explorers.GetValueOrDefault(repo.Root)?.Visible == true;

    void ReleaseExplorer()
    {
        if (repo != null)
            explorers.GetValueOrDefault(repo.Root)?.Release();
    }

    async void ReloadExplorer()
    {
        if (!ExplorerVisible)
            return;
        var source = repo!;
        var state = explorers[source.Root];
        state.Loading?.Cancel();
        using var read = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        state.Loading = read;
        state.Error = null;
        var ignored = state.IncludeIgnored;
        try
        {
            var index = await Task.Run(async () => new ExplorerIndex(await source.WorkingFiles(ignored, read.Token)), read.Token);
            if (!read.IsCancellationRequested)
                state.Index = index;
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!read.IsCancellationRequested)
                state.Error = ex.Message;
        }
        finally
        {
            if (state.Loading == read)
                state.Loading = null;
            if (IsMounted && repo == source)
                Invalidate();
        }
    }

    Node ExplorerTab(bool files)
    {
        void Select()
        {
            if (files == ExplorerVisible || LeaveDocument(Select))
                return;
            var root = repo!.Root;
            if (!explorers.TryGetValue(root, out var state))
                explorers[root] = state = new();
            state.Visible = files;
            if (files)
                ReloadExplorer();
            else
                state.Release();
            Invalidate();
        }
        var active = files == ExplorerVisible;
        return Hit(
            "line grow explorerTab " + (files ? "showFiles" : "showRefs") + (active ? " activeExplorer" : ""),
            Select,
            Icon(files ? L.FolderOpen : Graphic("branch"), 15),
            T(files ? "文件树" : "分支", "small" + (active ? " medium" : ""))
        );
    }

    Node FileSidebar(Node nav, Node tabs)
    {
        var tree = explorers[repo!.Root];
        var status = new Dictionary<string, Change>(StringComparer.Ordinal);
        HashSet<string> changed = [];
        foreach (var change in data!.Changes)
        {
            status[change.Path] = change;
            for (var i = change.Path.IndexOf('/'); i >= 0; i = change.Path.IndexOf('/', i + 1))
                changed.Add(change.Path[..i]);
        }
        void Filter(string query)
        {
            tree.Query = query;
            tree.Limit = 120;
            tree.Scroll.JumpTo(0, 0);
            Invalidate();
        }
        var search = Search("搜索文件或路径", tree.Query, Filter, "explorerFilter");
        search.Class += " refSearch grow";
        var collapse = Tool(
            CollapseFoldersIcon,
            "全部折叠",
            () =>
            {
                tree.Expanded.Clear();
                Filter("");
            },
            "collapseFolders"
        );
        var ignored = Tool(
            tree.IncludeIgnored ? L.Eye : L.EyeOff,
            tree.IncludeIgnored ? "隐藏忽略文件" : "显示忽略文件",
            () =>
            {
                tree.IncludeIgnored = !tree.IncludeIgnored;
                ReloadExplorer();
                Invalidate();
            },
            tree.IncludeIgnored ? "chosen" : ""
        );
        var items = tree.Index?.Rows(tree).Take(tree.Limit + 1).ToArray() ?? [];
        Node Row(ExplorerEntry entry)
        {
            var path = entry.Path;
            var folder = entry.Folder;
            var expanded = folder && tree.Expanded.Contains(path);
            var indent = tree.Query.Length == 0 ? Math.Min(path.Count(c => c == '/') * (sidebarWidth < 210 ? 11 : 15), sidebarWidth / 3) : 0;
            var selectedFile = !folder && editor?.Path == path;
            var file = status.GetValueOrDefault(path);
            var label = tree.Query.Length == 0 ? Path.GetFileName(path) : FitLabel(path, Math.Max(50, sidebarWidth - (file == null ? 76 : 94)), prefs.Fonts.UiSize - 1, path: true);
            void Select()
            {
                if (!folder)
                    OpenDocument(path);
                else
                    Update(() =>
                    {
                        if (!tree.Expanded.Add(path))
                            tree.Expanded.Remove(path);
                    });
            }
            var row = Hit(
                "line explorerItem " + (folder ? "explorerFolder" : "explorerFile") + (selectedFile ? " chosen" : ""),
                Select,
                folder ? Icon(expanded ? L.ChevronDown : L.ChevronRight, 13, "muted") : null,
                folder ? Icon(expanded ? L.FolderOpen : L.Folder, 15, "muted") : FileIcon(path),
                FileHint(path, T(label, "grow small")),
                folder
                    ? changed.Contains(path)
                        ? Box("editorDot")
                        : null
                    : file == null
                        ? null
                        : ExplorerBadge(file)
            );
            row.Style = $"padding-left:{indent + (folder ? 4 : 23)}px";
            row.Key = (folder ? "dir:" : "file:") + path;
            row.AriaLabel = path;
            if (!folder)
                row.OnDoubleClick = e =>
                {
                    e.StopPropagation();
                    OpenWorkFile(new(path, ' ', ' '), false);
                };
            AttachActions(row, menu => ExplorerMenu(menu, path, folder, file));
            return row;
        }
        var list = ListBox("refTree explorerList", items.Take(tree.Limit).Select(Row));
        list.ScrollController = tree.Scroll;
        if (items.Length > tree.Limit)
            GrowAtEnd(list, () => tree.Limit += 120);
        if (tree.Error != null)
            list.Children.Add(Btn("读取失败，点击重试", ReloadExplorer, L.RefreshCw, "flat error"));
        else if (items.Length == 0)
            list.Children.Add(
                T(
                    tree.Loading != null ? "正在读取文件…"
                        : tree.Query.Length > 0 ? "没有匹配的文件"
                        : "暂无文件",
                    "small muted"
                )
            );
        return Box("sidebar", nav, tabs, Box("line explorerFilter", search, collapse, ignored), list);
    }

    static readonly SvgDocument CollapseFoldersIcon = BranchIcon("M8 3h11a2 2 0 0 1 2 2v11M5 7h10a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V9a2 2 0 0 1 2-2Zm2 7h6");

    static Node ExplorerBadge(Change file)
    {
        var kind =
            file.Conflict ? "!"
            : file.Index == '?' ? "?"
            : (file.Unstaged ? file.Tree : file.Index).ToString();
        return Box("deltaKind " + (kind == "?" ? "untrackedKind" : "kind" + kind), T(kind, "medium"));
    }

    void ExplorerDiff(Change file)
    {
        if (LeaveDocument(() => ExplorerDiff(file)))
            return;
        OpenWorkView();
        FilterFiles("", fileTree);
        ClearFileSelection();
        ViewChange(file, !file.Unstaged && file.Staged);
    }

    void ExplorerMenu(MenuItems menu, string path, bool folder, Change? change)
    {
        var file = change ?? new Change(path, ' ', ' ');
        if (!folder)
        {
            menu.Add("openLocal", L.FileCode, "打开文件", () => OpenDocument(path));
            menu.Add("editLocal", L.ExternalLink, "用记事本打开", () => OpenWorkFile(file, false));
        }
        menu.Add("showLocal", L.FolderOpen, "在文件资源管理器中显示", () => OpenWorkFile(file, true));
        menu.Divider();
        if (data!.Head is { } head && (folder || file.Index is not ('?' or 'A')))
        {
            var original = file.From ?? path;
            menu.Add("localHistory", L.Clock, folder ? "目录内容变更历史" : "文件历史", () => FileHistory(original, folder));
            if (!folder)
                menu.Add("localBlame", BlameIcon, "逐行追溯 (HEAD)", () => BlameView(head, original));
        }
        if (!folder && change != null)
        {
            menu.Add("localDiff", L.FileCode, change.Conflict ? "解决冲突" : "查看差异", () => ExplorerDiff(change));
            menu.Divider();
            if (change.Unstaged)
            {
                menu.Add("stageLocal", L.Plus, "暂存", () => StageTarget(new([change], false)), enabled: editor?.Path != path || !editor.Dirty);
                menu.Add("discardLocal", L.Undo2, change.Index == '?' ? "移至回收站" : "丢弃更改", () =>
                {
                    void Discard() => ReviewFiles([change], WorkAction.Discard);
                    if (editor?.Path != path || !LeaveDocument(Discard))
                        Discard();
                });
            }
            if (change.Staged)
                menu.Add("unstageLocal", L.Minus, "取消暂存", () => StageTarget(new([change], true)));
        }
        menu.Divider();
        menu.Add("localName", L.Copy, "复制名称", () => Run("复制名称", () => CopyToClipboard(Path.GetFileName(path))));
        menu.Add("localPath", L.Copy, "复制相对路径", () => CopyFilePaths([file], false));
        menu.Add("localFull", FullPathIcon, "复制完整路径", () => CopyFilePaths([file], true));
    }
}
