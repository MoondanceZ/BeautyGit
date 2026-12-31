namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument WorkspaceIcon = BranchIcon(
        "M9 20H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5c1.8 0 2.2 3 4 3h7a2 2 0 0 1 2 2v1" + "M12 21v-3l6.5-6.5a2.12 2.12 0 0 1 3 3L15 21zM17 13l3 3"
    );
    bool showBranches = true,
        showRemotes = true,
        showTags,
        showModules,
        moduleTree,
        showWorktrees;
    string refQuery = "";
    bool FilteringRefs => !string.IsNullOrWhiteSpace(refQuery);
    readonly HashSet<string> searchFolders = new(StringComparer.Ordinal);

    void FilterRefs(string query)
    {
        refQuery = query;
        tagLimit = 60;
        searchFolders.Clear();
    }

    int tagLimit = 60;
    readonly Dictionary<string, HashSet<string>> foldedBranches = new(Projects.Paths);

    HashSet<string> BranchFolders()
    {
        var root = repo!.Root;
        if (!foldedBranches.TryGetValue(root, out var folded))
            foldedBranches[root] = folded = new(StringComparer.Ordinal);
        return folded;
    }

    void RevealBranch(string name)
    {
        var folded = BranchFolders();
        for (var slash = name.IndexOf('/'); slash >= 0; slash = name.IndexOf('/', slash + 1))
            folded.Remove(name[..slash]);
    }

    static Node WorktreeLabel(bool compact) => Box("line worktreeLabel", Icon(L.Share2, 11), compact ? null : T("工作树", "tiny"));

    Node BranchTree(BranchNode[] roots, RemoteTree? remote = null)
    {
        var folded = FilteringRefs ? searchFolders : BranchFolders();
        var pinned = remote == null ? prefs.PinnedBranches.GetValueOrDefault(repo!.Root) ?? [] : [];
        var linked =
            remote == null && data!.Worktrees.Length > 1
                ? data.Worktrees.Where(t => !t.Main && !t.Missing && t.Branch.Length > 0).Select(t => t.Branch).ToHashSet(StringComparer.Ordinal)
                : null;
        var labelWidth = linked is { Count: > 0 } ? LabelWidth("工作树", 11, 400) + 24 : 0;
        IEnumerable<BranchNode> Ordered(BranchNode[] nodes) =>
            pinned.Count == 0
                ? nodes
                : nodes.OrderBy(n =>
                    !n.IsFolder && (n.Path.Equals("master", StringComparison.OrdinalIgnoreCase) || n.Path.Equals("main", StringComparison.OrdinalIgnoreCase)) ? 0
                    : !n.IsFolder && pinned.Contains(n.Path) ? 1
                    : 2
                );
        var foldedByDefault = remote != null && !FilteringRefs;
        var narrow = HostWindow!.ClientSize.Width <= 1250;
        Node Entry(BranchNode node, int depth, bool last)
        {
            var left = Math.Min(5, depth) * (narrow ? 12 : 15);
            var offset = node.IsFolder ? (narrow ? 6 : 10) : (narrow ? 22 : 27);
            var room = sidebarWidth - left - offset - (narrow ? 32 : 44);
            var name = remote == null ? node.Path : remote.Name + "/" + node.Path;
            var key = remote == null ? node.Path : "/folder/" + name;
            var closed = foldedByDefault != folded.Contains(key);
            var containsCurrent = remote == null && closed && data!.Branch.StartsWith(node.Path + "/", StringComparison.Ordinal);
            // Only aggregate the visible subtree so filtered-out branches never mark a folder.
            var marked = linked is { Count: > 0 } && (node.IsFolder ? closed && node.Leaves().Any(linked.Contains) : linked.Contains(node.Path));
            var isPinned = pinned.Contains(node.Path);
            var reserved = node.IsFolder ? (containsCurrent ? 86 : 68) : (isPinned ? 39 : 21);
            var compact = marked && room - reserved - labelWidth < 20;
            var marker = marked ? WorktreeLabel(compact) : null;
            var markerWidth = !marked ? 0 : (compact ? 21 : labelWidth) + 6;
            void Toggle() =>
                Update(() =>
                {
                    if (!folded.Add(key))
                        folded.Remove(key);
                });
            var row = node.IsFolder
                ? Hit(
                    "branchRow branchFolder",
                    Toggle,
                    Icon(closed ? L.ChevronRight : L.ChevronDown, 12, "muted"),
                    Icon(closed ? L.Folder : L.FolderOpen, 15, containsCurrent ? "accent" : "folderInk"),
                    T(
                        marked ? node.Name : BranchLabel(node.Name, room - reserved, prefs.Fonts.UiSize - 1, containsCurrent ? 600 : 500, true),
                        "branchName small wrap" + (containsCurrent ? " strong accent" : " medium")
                    ),
                    T($"({node.Count})", "tiny muted"),
                    Gap(),
                    containsCurrent ? Icon(L.Check, 13, "accent") : null,
                    marker
                )
                : BranchRow(node, isPinned, remote?.Branches[node.Path], room - (narrow ? 19 : 21) - markerWidth, marker);
            row.AriaLabel = name;
            row.Style = $"padding-left:{left + offset}px;";
            var hint =
                remote == null && !node.IsFolder && name != data!.Branch && data.LocalRefs.GetValueOrDefault(name)?.Worktree is { Length: > 0 } path
                    ? $"{name}\n双击打开工作树\n{path}"
                    : name;
            var block = Box("column branchBlock", Hint(hint, row));
            block.Key = key;
            if (!node.IsFolder && depth > 0 && depth <= 5)
            {
                var line = left + offset - 8;
                block.Children.Add(new Div { Class = "branchStem", Style = $"left:{line}px;" + (last ? "height:50%;" : "bottom:0;") });
                block.Children.Add(new Div { Class = "branchElbow", Style = $"left:{line}px;" });
            }
            if (!closed && node.IsFolder)
            {
                var index = 0;
                foreach (var child in Ordered(node.Children))
                    block.Children.Add(Entry(child, depth + 1, ++index == node.Children.Length));
            }
            return block;
        }
        var rootIndex = 0;
        var ordered =
            remote == null
                ? Ordered(roots)
                : roots.OrderBy(n =>
                    !n.IsFolder && (n.Name.Equals("master", StringComparison.OrdinalIgnoreCase) || n.Name.Equals("main", StringComparison.OrdinalIgnoreCase)) ? 0
                    : n.IsFolder ? 1
                    : 2
                );
        return ListBox("stack", ordered.Select(n => Entry(n, remote == null ? 0 : 1, ++rootIndex == roots.Length)));
    }

    Node RemoteGroup(RemoteTree remote)
    {
        var folders = FilteringRefs ? searchFolders : BranchFolders();
        var key = "/remote/" + remote.Name;
        var openByDefault = FilteringRefs || remote.Name == "origin" || data!.RemoteTrees.Length == 1;
        var expanded = openByDefault != folders.Contains(key);
        void Toggle() =>
            Update(() =>
            {
                if (!folders.Add(key))
                    folders.Remove(key);
            });
        var target = new BranchTarget(remote.Name, IsRoot: true);
        var row = Hit(
            "branchRow remoteRoot" + (menuTarget == target ? " branchFocus" : ""),
            Toggle,
            Icon(expanded ? L.ChevronDown : L.ChevronRight, 12, "muted"),
            Icon(L.Cloud, 15, expanded ? "accent" : "muted"),
            T(remote.Name, "branchName small wrap medium"),
            T($"({remote.Branches.Count})", "tiny muted"),
            Gap()
        );
        row.AriaLabel = remote.Name;
        AttachBranchMenu(row, target);
        var group = Box(
            "column branchBlock",
            row,
            !expanded ? null
                : remote.Nodes.Length > 0 ? BranchTree(remote.Nodes, remote)
                : Hit("branchRow emptyRemote", () => FetchRemote(remote.Name), Icon(L.Download, 13, "muted"), T("获取远程分支", "tiny muted"))
        );
        group.Key = key;
        return group;
    }

    Node RepositorySidebar()
    {
        var s = data!;
        var files = ExplorerVisible;
        void Navigate(string id)
        {
            if (id == "files")
            {
                if (ProtectPreferences(() => Navigate(id)))
                    return;
                if (InPreferences)
                    Dismiss();
                ShowExplorer();
                return;
            }
            if (LeaveDocument(() => Navigate(id)) || ProtectPreferences(() => Navigate(id)))
                return;
            HideExplorer();
            if (InPreferences)
                Dismiss();
            CancelPreview();
            if (id == "history")
                ShowHistory();
            else
            {
                StopWarmup();
                page = id;
                SaveNavigation();
                if (id == "stash")
                    OpenStashPage();
                if (id == "work")
                    checkWorkspace = true;
            }
            Invalidate();
        }
        Node Nav(string label, string id, SvgDocument icon, int n = 0)
        {
            var active = !InPreferences && (files ? id == "files" : editor == null && page == id);
            return Hit(
                "nav nav-" + id + (active ? " navHere" : ""),
                () => Navigate(id),
                active ? Box("navMarker") : null,
                Icon(icon, 17),
                T(label, active ? "strong" : "medium"),
                Gap(),
                n > 0 ? CountBadge(n, id == "work") : null
            );
        }
        var nav = Box(
            "navBlock",
            Nav("提交历史", "history", L.Clock),
            Nav("工作区", "work", WorkspaceIcon, s.Changes.Length),
            Nav("储藏", "stash", StashIcon, s.Stashes.Length),
            Nav("文件树", "files", L.FolderOpen)
        );
        PrepareGraph(s.History);
        Div HeaderRow(string label, SvgDocument icon, bool expanded, Action click, Node? action = null, int count = 0, string css = "") =>
            Box(
                "line navGroup",
                Hit(
                    "line grow " + css,
                    click,
                    Icon(expanded ? L.ChevronDown : L.ChevronRight, 13, "muted"),
                    Icon(icon, 15),
                    T(label, "medium groupLabel"),
                    count > 0 ? T($"({count})", "tiny muted groupCount") : null
                ),
                action
            );
        var filtering = FilteringRefs;
        bool Expanded(string id, bool original) => filtering ? !searchFolders.Contains("/group/" + id) : original;
        void Toggle(string id, Action normal) =>
            Update(() =>
            {
                if (!filtering)
                    normal();
                else if (!searchFolders.Add("/group/" + id))
                    searchFolders.Remove("/group/" + id);
            });
        bool localsOpen = Expanded("locals", showBranches),
            remotesOpen = Expanded("remotes", showRemotes),
            tagsOpen = Expanded("tags", showTags),
            modulesOpen = Expanded("modules", showModules),
            treesOpen = Expanded("worktrees", showWorktrees);
        var locals = filtering ? BranchNode.Build(s.Branches.Where(n => Match(n, refQuery))) : s.BranchTree;
        var remotes = filtering
            ? s
                .RemoteTrees.Select(r => new RemoteTree(
                    r.Name,
                    r.Branches.Where(p => Match(p.Value.FullName, refQuery)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)
                ))
                .Where(r => r.Branches.Count > 0 || Match(r.Name, refQuery))
                .ToArray()
            : s.RemoteTrees;
        var tags = filtering ? s.Tags.Where(t => Match(t, refQuery)).ToArray() : s.Tags;
        var trees = s.Worktrees.Where(t => !t.Main && (!filtering || Match(t.Branch, refQuery) || Match(Path.GetFileName(t.Folder), refQuery))).ToArray();
        var modules = filtering ? s.Submodules?.Where(m => Match(m.Path, refQuery) || Match(m.Branch, refQuery)).ToArray() : s.Submodules;
        void ToggleModules()
        {
            Toggle("modules", () => showModules = !showModules);
            if (!modulesOpen)
                RevealGroup(moduleGroup);
        }
        void ToggleWorktrees()
        {
            Toggle("worktrees", () => showWorktrees = !showWorktrees);
            if (!treesOpen)
                RevealGroup(worktreeGroup);
        }
        Node Tag(string tag)
        {
            var focus = locatedTag == tag && page == "history";
            var row = Hit("branchRow tagRow" + (focus ? " branchFocus" : ""), () => NavigateTag(tag), Icon(L.Tag, 13, "gold"), T(tag, "grow small" + (focus ? " strong" : "")));
            row.Key = tag;
            AttachActions(row, menu => TagMenu(tag, menu));
            var onKey = row.OnKeyDown;
            row.OnKeyDown = e =>
            {
                if (dialog == null && !MenuVisible && busy == "")
                {
                    if (e.Key == "Delete")
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                        ConfirmDeleteTag(tag);
                        return;
                    }
                    if (e.HasPrimaryModifier && !e.Modifiers.HasFlag(KeyModifiers.Shift) && e.Key.ToUpperInvariant() == "C")
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                        CopyBranch(tag);
                        return;
                    }
                }
                onKey?.Invoke(e);
            };
            return row;
        }
        var tree = Box(
            "refTree",
            filtering && locals.Length == 0 && remotes.Length == 0 && tags.Length == 0 && trees.Length == 0 && modules is not { Length: > 0 }
                ? T("没有匹配项", "tiny muted navHint")
                : null,
            filtering && locals.Length == 0
                ? null
                : HeaderRow(
                    "本地分支",
                    Graphic("branch"),
                    localsOpen,
                    () => Toggle("locals", () => showBranches = !showBranches),
                    s.Rebase == null ? Tool(L.Plus, "新建分支", () => GitInput("新建并切换", "branch", "新分支名")) : null,
                    locals.Sum(x => x.Count)
                ),
            localsOpen && locals.Length > 0 ? BranchTree(locals) : null,
            filtering && remotes.Length == 0
                ? null
                : HeaderRow(
                    "远程列表",
                    L.Globe,
                    remotesOpen,
                    () => Toggle("remotes", () => showRemotes = !showRemotes),
                    Tool(
                        s.Remotes.Length == 0 ? L.Plus : L.Ellipsis,
                        s.Remotes.Length == 0 ? "添加远程仓库" : "管理远程仓库",
                        () =>
                        {
                            if (s.Remotes.Length == 0)
                                RemoteEditor(null);
                            else
                                ManageRemotes();
                        },
                        "manageRemotes"
                    ),
                    remotes.Length
                ),
            remotesOpen && remotes.Length > 0 ? ListBox("stack", remotes.Select(RemoteGroup))
                : remotesOpen && !filtering ? Hit("branchRow", () => RemoteEditor(null), Icon(L.Plus, 14, "muted"), T("添加远程仓库", "small muted"))
                : null,
            filtering && tags.Length == 0
                ? null
                : HeaderRow(
                    "标签",
                    L.Tag,
                    tagsOpen,
                    () => Toggle("tags", () => showTags = !showTags),
                    s.Head != null ? Tool(L.Plus, "新建标签", CreateTagFromHead) : null,
                    tags.Length
                ),
            tagsOpen && tags.Length > 0 ? ListBox("stack", tags.Take(tagLimit).Select(Tag))
                : tagsOpen && !filtering ? T("暂无标签", "tiny muted navHint")
                : null,
            filtering && modules is not { Length: > 0 }
                ? null
                : SubmoduleGroup(
                    HeaderRow("子模块", L.Package, modulesOpen, ToggleModules, ModuleTools(modules, modulesOpen), modules?.Length ?? 0, "toggleModules"),
                    modulesOpen,
                    modules
                ),
            filtering && trees.Length == 0
                ? null
                : WorktreeGroup(
                    HeaderRow(
                        "工作树",
                        L.Share2,
                        treesOpen,
                        ToggleWorktrees,
                        s.Head != null ? Tool(L.Plus, "新建工作树", () => CreateWorktreeDialog(), "addTree") : null,
                        trees.Length,
                        "toggleTrees"
                    ),
                    treesOpen,
                    trees
                )
        );
        if (tagsOpen && tags.Length > tagLimit)
            GrowAtEnd(tree, () => tagLimit += 60);
        TrackPanel("refs", tree);
        var search = Search("筛选分支、标签等", refQuery, v => Update(() => FilterRefs(v)), "refQuery");
        search.Class += " refSearch";
        // Settings hides the repository toolbar. Keep its branch cell above the same navigation tree.
        var sidebar = Box("sidebar grow", nav, Box("divider"), search, tree);
        sidebar.Key = "repositorySidebar";
        return Box("column repositoryNavigation", InPreferences ? HeadIndicator() : null, sidebar);
    }
}
