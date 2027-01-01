namespace BeautyGit;

public sealed partial class MainPage
{
    readonly Ref<Element> moduleGroup = new();

    void ToggleModuleLayout() => Update(() => moduleTree = !moduleTree);

    void ModuleMenu(MenuItems items, SubmoduleInfo[] modules)
    {
        items.Add("addModule", L.Plus, "添加子模块", AddModule);
        if (modules.Length == 0)
            return;
        items.Add("updateModules", L.Download, FilteringRefs ? "更新匹配的子模块" : "更新子模块", () => ConfirmModules(modules));
        var ready = modules.Where(m => m.Head != null && m.Url != "").ToArray();
        items.Add("syncModules", L.RefreshCw, FilteringRefs ? "同步匹配的仓库地址" : "同步仓库地址", () => ConfirmModules(ready, true), enabled: ready.Length != 0);
        if (modules.Any(m => m.Path.Contains('/')))
        {
            items.Divider();
            items.Add("moduleLayout", moduleTree ? L.List : L.Folder, moduleTree ? "切换为列表" : "按目录显示", ToggleModuleLayout);
        }
    }

    Node ModuleTools(SubmoduleInfo[]? modules, bool expanded)
    {
        var add = Tool(L.Plus, "添加子模块", AddModule, "addModule");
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
            more.AriaLabel = "子模块操作";
            return room < 48 ? Hint("子模块操作", more) : Box("line moduleTools", Hint("子模块操作", more), add);
        }
        return Box(
            "line moduleTools",
            layout ? Tool(moduleTree ? L.List : L.Folder, moduleTree ? "切换为列表" : "按目录显示", ToggleModuleLayout, "moduleLayout") : null,
            Tool(L.RefreshCw, FilteringRefs ? "更新匹配的子模块" : "更新子模块", () => ConfirmModules(modules), "updateModules"),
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
            group.Children.Add(T("无法读取子模块，请检查 .gitmodules 后按 F5 重试", "tiny muted navHint wrap"));
        else if (modules.Length == 0)
            group.Children.Add(T("暂无子模块", "tiny muted navHint emptyModules"));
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
        m.Conflict ? "存在冲突"
        : m.Broken ? "目录异常"
        : m.Url == "" ? "缺少地址"
        : m.Head == null ? "未初始化"
        : m.Dirty ? "有本地修改"
        : m.Head != m.Target ? "版本不同"
        : "已同步";

    Node ModuleRow(SubmoduleInfo item, string name, int depth, bool last)
    {
        var ready = item.Head != null;
        var error = item.Conflict || item.Broken || item.Url == "";
        var indent = ModuleIndent(depth);
        var status = ModuleStatus(item);
        var hint = item.Path + "\n" + status;
        if (!item.Conflict)
            hint += "\n父仓库记录  " + item.Target;
        if (ready)
            hint += "\n当前版本  " + item.Head;
        if (item.Branch != "")
            hint += "\n跟踪分支  " + item.Branch;
        hint +=
            ready ? "\n双击打开 · 右键管理"
            : item.CanUpdate ? "\n双击初始化 · 右键管理"
            : "\n右键查看操作";
        var path = item.Broken || item.Conflict ? item.Path : repo!.WorkPath(item.Path);

        void Copy(string label, string value) => RunReadOnly("复制" + label, () => CopyToClipboard(value));
        void CopyPath() => Copy("子模块路径", path);
        void Open()
        {
            if (ready && Directory.Exists(path) && Path.Exists(Path.Combine(path, ".git")))
                SelectTab(path);
            else if (!ready && item.CanUpdate)
                ConfirmModules([item]);
            else
                Notify(ToastKind.Info, "请检查子模块状态，按 F5 刷新后重试。");
        }
        void Menu(MenuItems items)
        {
            if (ready)
            {
                items.Add("openModule", L.FolderOpen, tabs.Contains(path, Projects.Paths) ? "切换到子模块" : "在新标签页打开", Open, "双击");
                items.Add("moduleFolderOpen", L.Folder, "在文件资源管理器中打开", () => OpenRepoFolder(path));
            }
            items.Add("updateModule", L.Download, ready ? "更新子模块" : "初始化子模块", () => ConfirmModules([item]), ready ? null : "双击", item.CanUpdate);
            if (ready)
                items.Add("syncModule", L.RefreshCw, "同步仓库地址", () => ConfirmModules([item], true), enabled: item.Url != "");
            items.Add("moduleHistory", L.Clock, "查看变更历史", () => FileHistory(item.Path));
            items.Divider();
            if (!item.Conflict && !item.Broken)
            {
                items.Add("setModuleUrl", L.Link, "修改仓库地址", () => ManageModule(item, ModuleAction.SetUrl));
                items.Add("setModuleBranch", Graphic("branch"), "设置跟踪分支", () => ManageModule(item, ModuleAction.SetBranch));
                if (ready)
                    items.Add("moveModule", L.Pencil, "移动或重命名", () => ManageModule(item, ModuleAction.Move));
                items.Divider();
            }
            items.Sub("copyModule", L.Copy, "复制", (add, _) =>
            {
                void Field(string key, string label, string value) => add(key, L.Copy, label, () => Copy(label, value));
                if (!item.Broken && !item.Conflict)
                    add("copyModulePath", L.Copy, "完整路径", CopyPath, "Ctrl+C");
                Field("relativePath", "相对路径", item.Path);
                if (item.Url != "")
                    Field("url", "仓库地址", item.Url);
                if (item.Branch != "")
                    Field("branch", "跟踪分支", item.Branch);
                if (!item.Conflict)
                    Field("target", "父仓库记录的提交", item.Target);
                if (ready)
                    Field("head", "当前提交", item.Head!);
            });
            if (item.Conflict || item.Broken)
                return;
            items.Divider();
            if (ready)
                items.Add("deinitModule", L.Minus, "取消初始化", () => ManageModule(item, ModuleAction.Deinit));
            items.Add("delete", L.Trash2, "移除子模块", () => ManageModule(item, ModuleAction.Remove));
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
