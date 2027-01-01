namespace BeautyGit;

public sealed partial class MainPage
{
    readonly Ref<Element> moduleGroup = new();

    void ToggleModuleLayout() => Update(() => moduleTree = !moduleTree);

    void ModuleMenu(MenuItems items, SubmoduleInfo[] modules)
    {
        items.Add("addModule", L.Plus, Strings.AddSubmodule, AddModule);
        if (modules.Length == 0)
            return;
        items.Add("updateModules", L.Download, FilteringRefs ? Strings.UpdateMatchingSubmodules : Strings.UpdateSubmodules, () => ConfirmModules(modules));
        var ready = modules.Where(m => m.Head != null && m.Url != "").ToArray();
        items.Add("syncModules", L.RefreshCw, FilteringRefs ? Strings.SyncMatchingURLs : Strings.SyncURLs, () => ConfirmModules(ready, true), enabled: ready.Length != 0);
        if (modules.Any(m => m.Path.Contains('/')))
        {
            items.Divider();
            items.Add("moduleLayout", moduleTree ? L.List : L.Folder, moduleTree ? Strings.ListView : Strings.FolderView, ToggleModuleLayout);
        }
    }

    Node ModuleTools(SubmoduleInfo[]? modules, bool expanded)
    {
        var add = Tool(L.Plus, Strings.AddSubmodule, AddModule, "addModule");
        if (modules is not { Length: > 0 })
            return add;
        var layout = expanded && modules.Any(m => m.Path.Contains('/'));
        var room = sidebarWidth - (NarrowWindow ? 113 : 142) - 6 * ExtraFontSize - modules.Length.ToString().Length * 7;
        if (room < (layout ? 72 : 48))
        {
            var anchor = new Ref<Element>();
            var more = Hit(
                "tool moduleMore",
                () =>
                {
                    if (anchor.Current is { } button)
                        OpenActions(button.BoundingRect.Center, items => ModuleMenu(items, modules));
                },
                Icon(L.Ellipsis, 16)
            );
            more.Ref = anchor;
            more.AriaLabel = Strings.SubmoduleActions;
            return room < 48 ? Hint(Strings.SubmoduleActions, more) : Box("line moduleTools", Hint(Strings.SubmoduleActions, more), add);
        }
        return Box(
            "line moduleTools",
            layout ? Tool(moduleTree ? L.List : L.Folder, moduleTree ? Strings.ListView : Strings.FolderView, ToggleModuleLayout, "moduleLayout") : null,
            Tool(L.RefreshCw, FilteringRefs ? Strings.UpdateMatchingSubmodules : Strings.UpdateSubmodules, () => ConfirmModules(modules), "updateModules"),
            add
        );
    }

    Node SubmoduleGroup(Div header, bool expanded, SubmoduleInfo[]? modules)
    {
        AttachActions(header, items => ModuleMenu(items, modules ?? []));
        var group = Box("column worktreeGroup", header);
        group.Ref = moduleGroup;
        if (!expanded)
            return group;
        if (modules == null)
            group.Children.Add(T(Strings.CannotLoadSubmodulesCheckGitmodulesAndPress, "tiny muted navHint wrap"));
        else if (modules.Length == 0)
            group.Children.Add(T(Strings.NoSubmodules, "tiny muted navHint emptyModules"));
        else if (!moduleTree)
        {
            for (var i = 0; i < modules.Length; i++)
                group.Children.Add(ModuleRow(modules[i], modules[i].Path, 0, i == modules.Length - 1));
        }
        else
        {
            var folded = FilteringRefs ? searchFolders : BranchFolders();
            var lookup = modules.ToDictionary(m => m.Path, StringComparer.Ordinal);
            void Fill(Div parent, BranchNode[] nodes, int depth)
            {
                foreach (var node in nodes)
                {
                    if (!node.IsFolder)
                    {
                        parent.Children.Add(ModuleRow(lookup[node.Path], node.Name, depth, node == nodes[^1]));
                        continue;
                    }
                    var key = "/module/" + node.Path;
                    var closed = folded.Contains(key);
                    void Toggle() =>
                        Update(() =>
                        {
                            if (!folded.Add(key))
                                folded.Remove(key);
                        });
                    var left = 10 + ModuleIndent(depth);
                    var row = Hit(
                        "branchRow branchFolder moduleEntry moduleFolder",
                        Toggle,
                        Icon(closed ? L.ChevronRight : L.ChevronDown, 12, "muted"),
                        Icon(closed ? L.Folder : L.FolderOpen, 15, "folderInk"),
                        T(BranchLabel(node.Name, sidebarWidth - left - 103, prefs.Fonts.UiSize - 1, 500, true), "branchName small medium wrap"),
                        T($"({node.Count})", "tiny muted")
                    );
                    row.Style = $"padding-left:{left}px;";
                    row.AriaLabel = node.Path;
                    BindLinkedKeys(row, moduleGroup);
                    var block = Box("column branchBlock", Hint(node.Path, row));
                    block.Key = key;
                    if (!closed)
                        Fill(block, node.Children, depth + 1);
                    parent.Children.Add(block);
                }
            }
            Fill(group, BranchNode.Build(lookup.Keys), 0);
        }
        return group;
    }

    int ModuleIndent(int depth) => Math.Min(depth, sidebarWidth < 240 ? 3 : 5) * 12;

    static string ModuleStatus(SubmoduleInfo m) =>
        m.Conflict ? Strings.Conflicts
        : m.Broken ? Strings.InvalidFolder
        : m.Url == "" ? Strings.MissingURL
        : m.Head == null ? Strings.NotInitialized
        : m.Dirty ? Strings.LocalChanges
        : m.Head != m.Target ? Strings.DifferentRevision
        : Strings.UpToDate;

    Node ModuleRow(SubmoduleInfo item, string name, int depth, bool last)
    {
        var ready = item.Head != null;
        var error = item.Conflict || item.Broken || item.Url == "";
        var indent = ModuleIndent(depth);
        var status = ModuleStatus(item);
        var hint = item.Path + "\n" + status;
        if (!item.Conflict)
            hint += Strings.RecordedInParent + item.Target;
        if (ready)
            hint += Strings.CurrentRevision + item.Head;
        if (item.Branch != "")
            hint += Strings.TrackingBranch + item.Branch;
        hint +=
            ready ? Strings.DoubleClickToOpenRightClickTo
            : item.CanUpdate ? Strings.DoubleClickToInitializeRightClickTo
            : Strings.RightClickForActions;
        var path = item.Broken || item.Conflict ? item.Path : repo!.WorkPath(item.Path);

        void Copy(string label, string value) => RunReadOnly(Strings.CopyLabel(label), () => CopyToClipboard(value));
        void CopyPath() => Copy(Strings.SubmodulePath, path);
        void Open()
        {
            if (ready && Directory.Exists(path) && Path.Exists(Path.Combine(path, ".git")))
                SelectTab(path);
            else if (!ready && item.CanUpdate)
                ConfirmModules([item]);
            else
                Notify(ToastKind.Info, Strings.CheckSubmoduleStatusAndPressF5To);
        }
        void Menu(MenuItems items)
        {
            if (ready)
            {
                items.Add("openModule", L.FolderOpen, tabs.Contains(path, Projects.Paths) ? Strings.SwitchToSubmodule : Strings.OpenInNewTab, Open, Strings.DoubleClick);
                items.Add("moduleFolderOpen", L.Folder, Strings.OpenInFileExplorer, () => OpenRepoFolder(path));
            }
            items.Add(
                "updateModule",
                L.Download,
                ready ? Strings.UpdateSubmodules : Strings.InitializeSubmodule,
                () => ConfirmModules([item]),
                ready ? null : Strings.DoubleClick,
                item.CanUpdate
            );
            if (ready)
                items.Add("syncModule", L.RefreshCw, Strings.SyncURLs, () => ConfirmModules([item], true), enabled: item.Url != "");
            items.Add("moduleHistory", L.Clock, Strings.ViewChangeHistory, () => FileHistory(item.Path));
            items.Divider();
            if (!item.Conflict && !item.Broken)
            {
                items.Add("setModuleUrl", L.Link, Strings.EditURL, () => ManageModule(item, ModuleAction.SetUrl));
                items.Add("setModuleBranch", Graphic("branch"), Strings.SetTrackingBranch, () => ManageModule(item, ModuleAction.SetBranch));
                if (ready)
                    items.Add("moveModule", L.Pencil, Strings.MoveOrRename, () => ManageModule(item, ModuleAction.Move));
                items.Divider();
            }
            items.Sub("copyModule", L.Copy, Strings.TagActionsCopy, (add, _) =>
            {
                void Field(string key, string label, string value) => add(key, L.Copy, label, () => Copy(label, value));
                if (!item.Broken && !item.Conflict)
                    add("copyModulePath", L.Copy, Strings.FullPath, CopyPath, "Ctrl+C");
                Field("relativePath", Strings.RelativePath, item.Path);
                if (item.Url != "")
                    Field("url", Strings.RepositoryURL, item.Url);
                if (item.Branch != "")
                    Field("branch", Strings.LinkedRepositoriesTrackingBranch, item.Branch);
                if (!item.Conflict)
                    Field("target", Strings.CommitRecordedInParent, item.Target);
                if (ready)
                    Field("head", Strings.CurrentCommit, item.Head!);
            });
            if (item.Conflict || item.Broken)
                return;
            items.Divider();
            if (ready)
                items.Add("deinitModule", L.Minus, Strings.Deinitialize, () => ManageModule(item, ModuleAction.Deinit));
            items.Add("delete", L.Trash2, Strings.RemoveSubmodule, () => ManageModule(item, ModuleAction.Remove));
        }

        var detail = error ? status : status + " · " + (item.Head ?? item.Target)[..8];
        var row = Hit(
            "branchRow moduleEntry moduleRow",
            Open,
            Icon(
                error ? L.CircleAlert : L.Package,
                14,
                error ? "error"
                    : ready ? "accent"
                    : "muted"
            ),
            Box(
                "column grow treeDetails",
                T(BranchLabel(name, sidebarWidth - indent - 94, prefs.Fonts.UiSize - 1, 400, true), "small branchName wrap"),
                T(
                    detail,
                    "tiny treeLocation "
                        + (
                            error ? "error"
                            : item.Dirty || ready && item.Head != item.Target ? "gold"
                            : "muted"
                        )
                )
            )
        );
        row.Style = $"padding-left:{26 + indent}px;";
        BindLinkedRow(row, hint, Open, CopyPath, Menu, moduleGroup);
        var block = Box(
            "column branchBlock",
            Hint(hint, row),
            new Div { Class = "branchStem treeStem" + (last ? " treeLast" : ""), Style = $"left:{16 + indent}px;" },
            new Div { Class = "branchElbow treeStem", Style = $"left:{16 + indent}px;" }
        );
        block.Key = item.Path;
        return block;
    }
}
