namespace BeautyGit;

public sealed partial class MainPage
{
    void OpenLinked(string path)
    {
        Dismiss();
        SelectTab(path);
    }

    void LinkedList(bool modules)
    {
        if (modules)
            ReadView((source, ct) => source.Submodules(ct), ShowModules);
        else
            ReadView((source, ct) => source.Worktrees(ct), ShowWorktrees);
    }

    async Task LinkedAction(bool modules, Func<Task> action)
    {
        await WithRefresh(action);
        if (modules)
            ShowModules(await repo!.Submodules(lifetime.Token));
        else
            ShowWorktrees(await repo!.Worktrees(lifetime.Token));
    }

    void ShowModules(SubmoduleInfo[] modules)
    {
        void Confirm(SubmoduleInfo item, bool sync)
        {
            string label =
                sync ? "同步地址"
                : item.Head == null ? "初始化子模块"
                : "更新子模块";
            Show(
                label,
                () =>
                    Box(
                        "form",
                        T(item.Path, "strong wrap"),
                        T(sync ? "根据 .gitmodules 更新本地远程地址。" : $"检出父仓库记录的版本 {item.Target[..8]}。需要时会从远程下载。", "wrap small")
                    ),
                label,
                () => LinkedAction(true, () => repo!.UpdateSubmodule(item, sync, lifetime.Token)),
                returnTo: () => ShowModules(modules)
            );
        }
        void Add()
        {
            string url = "",
                path = "";
            Show(
                "添加子模块",
                () =>
                    Box(
                        "form",
                        Field("仓库地址", Txt("https://…", url, s => Update(() => url = s), "moduleUrl")),
                        Field("仓库内的相对路径", Txt("libs/common", path, s => Update(() => path = s), "modulePath")),
                        T("添加成功后会暂存子模块和 .gitmodules。", "muted small wrap")
                    ),
                "添加",
                () => LinkedAction(true, () => repo!.AddSubmodule(url, path, lifetime.Token)),
                () => url.Trim() != "" && path.Trim() != "",
                returnTo: () => ShowModules(modules)
            );
        }
        Node Row(SubmoduleInfo item)
        {
            bool ready = item.Head != null;
            string status =
                item.Conflict ? "存在冲突"
                : !ready ? "未初始化"
                : item.Head == item.Target ? "已同步 · " + item.Target[..8]
                : item.Head![..8] + " → " + item.Target[..8];
            return Box(
                "line linkedRow",
                Icon(L.Package, 16, "muted"),
                Box("column grow", T(item.Path, "medium small wrap"), T(status, item.Conflict ? "tiny error" : "tiny muted")),
                ready ? Tool(L.FolderOpen, "打开子模块", () => OpenLinked(repo!.WorkPath(item.Path)), "openModule") : null,
                ready ? Tool(L.RefreshCw, "同步地址", () => Confirm(item, true), "syncModule") : null,
                item.Conflict ? null : Btn(ready ? "更新" : "初始化", () => Confirm(item, false), null, "outline updateModule")
            );
        }
        Show(
            $"子模块 · {modules.Length}",
            () =>
                modules.Length == 0
                    ? Box("empty linkedEmpty", Icon(L.Package, 24, "muted"), T("此仓库没有子模块", "muted small"))
                    : ListBox("column linkedList", modules.Select(Row)),
            footer: () => Btn("添加子模块", Add, L.Plus, "flat addModule")
        );
    }

    void ShowWorktrees(WorktreeInfo[] trees)
    {
        void Change(WorktreeInfo item, string operation)
        {
            bool remove = operation == "remove";
            string caption =
                remove ? "删除工作树"
                : operation == "lock" ? "锁定工作树"
                : "解锁工作树";
            string hint =
                remove ? "将删除这个工作树的目录，保留分支。有本地文件或更改时会停止。"
                : operation == "lock" ? "锁定后可防止 Git 清理此工作树。"
                : "解锁后，Git 可正常移除或清理该工作树。";
            Show(
                caption,
                () => Box("form", T(item.Folder, "strong wrap"), T(hint, "small wrap")),
                caption,
                () => LinkedAction(false, () => repo!.ManageWorktree(item, operation, lifetime.Token)),
                returnTo: () => ShowWorktrees(trees)
            );
        }
        void Create()
        {
            string name = "",
                path = "";
            void Browse() => Run("选择工作树目录", async () =>
                {
                    var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = "选择空目录作为工作树" });
                    if (folder?.Path is { Length: > 0 } value)
                        path = value;
                });
            Show(
                "新建工作树",
                () =>
                    Box(
                        "form",
                        Field("分支", Txt("已有分支或新分支名称", name, v => Update(() => name = v), "treeBranch")),
                        Field(
                            "工作树目录",
                            Box("line", Box("grow", Txt("选择空目录或填写完整路径", path, v => Update(() => path = v), "treeFolder")), Tool(L.FolderOpen, "选择工作树目录", Browse))
                        ),
                        T(
                            name.Trim() == "" ? "输入已有的本地分支，或从当前 HEAD 创建新分支。"
                                : data!.LocalRefs.ContainsKey(name.Trim()) ? "将检出已有分支 " + name.Trim()
                                : "将从当前 HEAD 创建新分支 " + name.Trim(),
                            "small muted wrap"
                        )
                    ),
                "创建",
                () => LinkedAction(false, () => repo!.CreateWorktree(name, path.Trim(), !data!.LocalRefs.ContainsKey(name.Trim()), lifetime.Token)),
                () => name.Trim() != "" && path.Trim() != "",
                returnTo: () => ShowWorktrees(trees)
            );
        }
        Node Row(WorktreeInfo item)
        {
            bool open = tabs.Contains(item.Folder, Projects.Paths);
            string label = item.Branch == "" ? "分离 HEAD" : item.Branch;
            if (item.Main)
                label += " · 主工作树";
            if (item.Current)
                label += " · 当前";
            if (item.Missing)
                label += " · 路径不可用";
            if (item.Locked)
                label += " · 已锁定";
            return Box(
                "line linkedRow",
                Icon(Graphic("branch"), 16, item.Current ? "accent" : "muted"),
                Box("column grow", T(label, "medium small wrap"), T(item.Folder, "tiny muted wrap")),
                item.Current || item.Missing ? null : Tool(L.FolderOpen, "在标签页打开", () => OpenLinked(item.Folder), "openTree"),
                item.Main || item.Missing
                    ? null
                    : Tool(item.Locked ? L.LockOpen : L.Lock, item.Locked ? "解锁" : "锁定", () => Change(item, item.Locked ? "unlock" : "lock"), "lockTree"),
                item.Main || item.Current || item.Missing || item.Locked
                    ? null
                    : Tool(
                        L.Trash2,
                        open ? "请先关闭对应标签页" : "删除工作树",
                        () =>
                        {
                            if (open)
                                Notify(ToastKind.Info, "请先关闭对应的工作树标签页。");
                            else
                                Change(item, "remove");
                        },
                        "removeTree"
                    )
            );
        }
        Show($"工作树 · {trees.Length}", () => ListBox("column linkedList", trees.Select(Row)), footer: () => Btn("新建工作树", Create, L.Plus, "flat addTree"));
    }
}
