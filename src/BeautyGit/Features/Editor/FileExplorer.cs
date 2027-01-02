namespace BeautyGit;

public sealed partial class MainPage
{
    sealed record ExplorerEntry(string Path, bool Folder);

    sealed class ExplorerState
    {
        public bool Visible,
            IncludeIgnored;
        public string Query = "",
            Exclude = "";
        public WorkspacePathFilter Scope = new("", "");
        public bool Details;
        public int Limit = 120;
        public readonly HashSet<string> Expanded = [];
        public readonly ScrollController Scroll = new() { ScrollAnchoring = false };
        public CancellationTokenSource? Loading { get; private set; }
        string loadingFolder = "";
        readonly HashSet<string> pending = [];
        public string? Error;
        public readonly Dictionary<string, List<ExplorerEntry>> Children = [];
        public ExplorerEntry[]? Matches;
        public ContentSearch? Content;

        public void Release()
        {
            CancelReads();
            Content?.Read?.Cancel();
            Content = null;
            Children.Clear();
            Matches = null;
        }

        void CancelReads()
        {
            pending.Clear();
            if (Loading != null)
                _ = Loading.CancelAsync();
        }

        public CancellationTokenSource? BeginRead(string folder, CancellationToken lifetime)
        {
            // A refresh covers all expanded folders. Sibling expansions only need their own subtree.
            if (folder.Length == 0)
                CancelReads();
            else if (Loading != null)
            {
                pending.Add(folder);
                return null;
            }
            Error = null;
            loadingFolder = folder;
            return Loading = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        }

        public string? FinishRead()
        {
            Loading = null;
            loadingFolder = "";
            while (pending.Count > 0)
            {
                var next = pending.First();
                pending.Remove(next);
                if (!Children.ContainsKey(next) && IsOpen(next))
                    return next;
            }
            return null;
        }

        public IEnumerable<ExplorerEntry> Rows(string parent = "")
        {
            if (!Scope.Empty)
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

        public void Collapse(string path = "")
        {
            if (path.Length == 0)
                Expanded.Clear();
            else
                Expanded.Remove(path);
            var prefix = path + "/";
            // The root listing and any in-flight refresh are shared by all folders.
            bool Below(string key) => key.Length > 0 && (path.Length == 0 || key == path || key.StartsWith(prefix, StringComparison.Ordinal));
            pending.RemoveWhere(Below);
            if (Loading != null && Below(loadingFolder))
                _ = Loading.CancelAsync();
            foreach (var key in Children.Keys.Where(Below).ToArray())
                Children.Remove(key);
        }

        public bool IsOpen(string path)
        {
            // A closed parent remembers which descendants to expand next time.
            var open = Expanded.GetAlternateLookup<ReadOnlySpan<char>>();
            for (var end = path.Length; end > 0; end = path.LastIndexOf('/', end - 1))
                if (!open.Contains(path.AsSpan(0, end)))
                    return false;
            return true;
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
        token.ThrowIfCancellationRequested();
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
        using var read = state.BeginRead(folder, lifetime.Token);
        if (read == null)
            return;
        var ignored = state.IncludeIgnored;
        try
        {
            if (!state.Scope.Empty)
            {
                var scope = state.Scope;
                await Task.Delay(90, read.Token);
                List<ExplorerEntry> matches = [];
                await source.ReadWorkingFiles(
                    "",
                    ignored,
                    path =>
                    {
                        if (!path.IsEmpty && path[^1] != '/' && scope.Matches(path))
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
                    if (state.IsOpen(key))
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
            {
                var next = state.FinishRead();
                if (IsMounted && repo == source && ExplorerVisible)
                {
                    if (next != null)
                        LoadExplorer(next);
                    if (!read.IsCancellationRequested)
                        Invalidate();
                }
            }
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
        var search = tree.Content ??= new();
        return WorkspaceSearchPane(width, tree, search);
    }

    Node ExplorerRows(int width, ExplorerState tree)
    {
        var status = new Dictionary<string, Change>(StringComparer.Ordinal);
        HashSet<string> changed = [];
        foreach (var change in data!.Changes)
        {
            status[change.Path] = change;
            for (var i = change.Path.IndexOf('/'); i >= 0; i = change.Path.IndexOf('/', i + 1))
                changed.Add(change.Path[..i]);
        }
        var items = tree.Rows().Take(tree.Limit + 1).ToArray();
        Node Row(ExplorerEntry entry)
        {
            var path = entry.Path;
            var folder = entry.Folder;
            var expanded = folder && tree.Expanded.Contains(path);
            var indent = tree.Scope.Empty ? Math.Min(path.Count(c => c == '/') * 15, width / 3) : 0;
            var selectedFile = !folder && editor?.Path == path;
            var file = status.GetValueOrDefault(path);
            var label = tree.Scope.Empty ? Path.GetFileName(path) : FitLabel(path, Math.Max(50, width - (file == null ? 76 : 94)), prefs.Fonts.UiSize - 1, path: true);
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
                            tree.Collapse(path);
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
                    OpenWorkFile(new(path, ' ', ' '), false, defaultApp: ImageFiles.IsRasterImage(path));
                };
            AttachActions(row, menu => ExplorerMenu(menu, path, folder, file));
            return row;
        }
        var list = ListBox("refTree explorerList", items.Take(tree.Limit).Select(Row));
        list.ScrollController = tree.Scroll;
        if (items.Length > tree.Limit)
            GrowAtEnd(list, () => tree.Limit += 120);
        if (tree.Error != null)
            list.Children.Add(Btn(Strings.ReadFailedClickToRetry, ReloadExplorer, L.RefreshCw, "flat error"));
        else if (items.Length == 0)
            list.Children.Add(
                T(
                    tree.Loading != null ? Strings.LoadingFile
                        : !tree.Scope.Empty ? Strings.NoMatchingFiles
                        : Strings.NoFiles,
                    "small muted"
                )
            );
        return list;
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
        var isImage = !folder && ImageFiles.IsRasterImage(path);
        if (!folder)
        {
            menu.Add("openLocal", L.FileCode, Strings.OpenFile, () => OpenDocument(path));
            menu.Add("editLocal", L.ExternalLink, isImage ? Strings.OpenWithDefaultApp : Strings.OpenInNotepad, () => OpenWorkFile(file, false, defaultApp: isImage));
        }
        menu.Add("showLocal", L.FolderOpen, Strings.ShowInFileExplorer, () => OpenWorkFile(file, true));
        menu.Divider();
        if (data!.Head is { } head && (folder || file.Index is not ('?' or 'A')))
        {
            var original = file.From ?? path;
            menu.Add("localHistory", L.Clock, folder ? Strings.FolderHistory : Strings.FileHistory, () => FileHistory(original, folder));
            if (!folder && !isImage)
                menu.Add("localBlame", BlameIcon, Strings.BlameHEAD, () => BlameView(head, original));
        }
        if (!folder && change != null)
        {
            menu.Add("localDiff", L.FileCode, change.Conflict ? Strings.ResolveConflicts : Strings.ViewDiff, () => ExplorerDiff(change));
            menu.Divider();
            if (change.Unstaged)
            {
                menu.Add("stageLocal", L.Plus, Strings.Stage, () => StageTarget(new([change], false)), enabled: editor?.Path != path || !editor.Dirty);
                menu.Add("discardLocal", L.Undo2, change.Index == '?' ? Strings.Recycle : Strings.FileExplorerDiscardChanges, () =>
                {
                    void Discard() => ReviewFiles([change], WorkAction.Discard);
                    if (editor?.Path != path || !LeaveDocument(Discard))
                        Discard();
                });
            }
            if (change.Staged)
                menu.Add("unstageLocal", L.Minus, Strings.Unstage, () => StageTarget(new([change], true)));
        }
        menu.Divider();
        menu.Add("localName", L.Copy, Strings.CopyName, () => RunReadOnly(Strings.CopyName, () => CopyToClipboard(Path.GetFileName(path))));
        menu.Add("localPath", L.Copy, Strings.CopyRelativePath, () => CopyFilePaths([file], false));
        menu.Add("localFull", FullPathIcon, Strings.CopyFullPath, () => CopyFilePaths([file], true));
    }
}
