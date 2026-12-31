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
        public readonly Dictionary<string, List<ExplorerEntry>> Children = [];
        public ExplorerEntry[]? Matches;
        public ContentSearch? Content;

        public void Release()
        {
            Loading?.Cancel();
            Content?.Read?.Cancel();
            Content = null;
            Children.Clear();
            Matches = null;
        }

        public IEnumerable<ExplorerEntry> Rows(string parent = "")
        {
            if (Query.Length != 0)
            {
                foreach (var match in Matches ?? [])
                    yield return match;
                yield break;
            }
            if (!Children.TryGetValue(parent, out var entries))
                yield break;
            foreach (var entry in entries)
            {
                yield return entry;
                if (entry.Folder && Expanded.Contains(entry.Path))
                    foreach (var child in Rows(entry.Path))
                        yield return child;
            }
        }

        public void Collapse(string path)
        {
            Expanded.Remove(path);
            var prefix = path + "/";
            foreach (var key in Children.Keys.Where(k => k == path || k.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
                Children.Remove(key);
        }
    }

    // Git may list a whole subtree. Retain just the children of open folders.
    static async Task<Dictionary<string, List<ExplorerEntry>>> ReadFolders(Repository source, string folder, HashSet<string> expanded, bool ignored, CancellationToken token)
    {
        Dictionary<string, List<ExplorerEntry>> children = new() { [folder] = [] };
        HashSet<string> folders = [];
        void Visit(ReadOnlySpan<char> path)
        {
            if (path.Length <= folder.Length || path[^1] == '/')
                return;
            var parent = folder;
            var start = folder.Length == 0 ? 0 : folder.Length + 1;
            while (true)
            {
                var slash = path[start..].IndexOf('/');
                if (slash < 0)
                    break;
                var prefix = path[..(start + slash)];
                if (!folders.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(prefix, out var dir))
                {
                    dir = prefix.ToString();
                    folders.Add(dir);
                    children[parent].Add(new(dir, true));
                    if (expanded.Contains(dir))
                        children[dir] = [];
                }
                if (!children.ContainsKey(dir))
                    return;
                parent = dir;
                start += slash + 1;
            }
            children[parent].Add(new(path.ToString(), false));
        }
        await source.ReadWorkingFiles(folder, ignored, Visit, token);
        foreach (var list in children.Values)
            list.Sort((a, b) => a.Folder != b.Folder ? b.Folder.CompareTo(a.Folder) : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        return children;
    }

    readonly Dictionary<string, ExplorerState> explorers = new(Projects.Paths);
    bool ExplorerVisible => !home && repo != null && explorers.GetValueOrDefault(repo.Root)?.Visible == true;

    void ReleaseExplorer()
    {
        if (repo != null)
            explorers.GetValueOrDefault(repo.Root)?.Release();
    }

    void ReloadExplorer() => LoadExplorer("");

    async void LoadExplorer(string folder)
    {
        if (!ExplorerVisible)
            return;
        var source = repo!;
        var state = explorers[source.Root];
        // A fast second expansion may supersede a pending sibling read.
        if (state.Loading != null || state.Error != null)
            folder = "";
        state.Loading?.Cancel();
        using var read = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        state.Loading = read;
        state.Error = null;
        var ignored = state.IncludeIgnored;
        try
        {
            if (state.Query.Length != 0)
            {
                var query = state.Query.Trim().Replace('\\', '/');
                await Task.Delay(90, read.Token);
                List<ExplorerEntry> matches = [];
                await source.ReadWorkingFiles(
                    "",
                    ignored,
                    path =>
                    {
                        if (!path.IsEmpty && path[^1] != '/' && path.Contains(query, StringComparison.OrdinalIgnoreCase))
                            matches.Add(new(path.ToString(), false));
                    },
                    read.Token
                );
                if (!read.IsCancellationRequested)
                    state.Matches = matches.ToArray();
            }
            else
            {
                var expanded = new HashSet<string>(state.Expanded);
                var children = await Task.Run(() => ReadFolders(source, folder, expanded, ignored, read.Token), read.Token);
                if (read.IsCancellationRequested)
                    return;
                if (folder.Length == 0)
                    state.Children.Clear();
                foreach (var (key, entries) in children)
                    state.Children[key] = entries;
            }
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

    ExplorerState ShowExplorer()
    {
        focusHistory = false;
        focusDiff = false;
        var root = repo!.Root;
        if (!explorers.TryGetValue(root, out var state))
            explorers[root] = state = new();
        if (!state.Visible)
        {
            state.Visible = true;
            ReloadExplorer();
        }
        Invalidate();
        return state;
    }

    void HideExplorer()
    {
        if (!ExplorerVisible)
            return;
        var state = explorers[repo!.Root];
        state.Visible = false;
        state.Release();
        Invalidate();
    }

    Node FileSidebar(int width)
    {
        var tree = explorers[repo!.Root];
        if (tree.Content != null)
            return WorkspaceSearchPane(width, tree, tree.Content);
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
            tree.Matches = null;
            ReloadExplorer();
            tree.Limit = 120;
            tree.Scroll.JumpTo(0, 0);
            Invalidate();
        }
        var search = Search("筛选文件或路径", tree.Query, Filter, "explorerFilter", icon: L.File);
        search.Class += " refSearch grow";
        var collapse = Tool(
            CollapseFoldersIcon,
            "全部折叠",
            () =>
            {
                tree.Expanded.Clear();
                tree.Children.Clear();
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
        var items = tree.Rows().Take(tree.Limit + 1).ToArray();
        Node Row(ExplorerEntry entry)
        {
            var path = entry.Path;
            var folder = entry.Folder;
            var expanded = folder && tree.Expanded.Contains(path);
            var indent = tree.Query.Length == 0 ? Math.Min(path.Count(c => c == '/') * 15, width / 3) : 0;
            var selectedFile = !folder && editor?.Path == path;
            var file = status.GetValueOrDefault(path);
            var label = tree.Query.Length == 0 ? Path.GetFileName(path) : FitLabel(path, Math.Max(50, width - (file == null ? 76 : 94)), prefs.Fonts.UiSize - 1, path: true);
            void Select()
            {
                if (!folder)
                    OpenDocument(path);
                else
                    Update(() =>
                    {
                        if (tree.Expanded.Add(path))
                            LoadExplorer(path);
                        else
                        {
                            tree.Collapse(path);
                            if (tree.Loading != null)
                                ReloadExplorer();
                        }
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
        var contents = Tool(L.Search, "搜索文件内容 (Ctrl + Shift + F)", () => OpenWorkspaceSearch(false), "openWorkspaceSearch");
        return Box("column grow explorerBody", Box("line explorerFilter", search, contents, collapse, ignored), list);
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
        HideExplorer();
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
