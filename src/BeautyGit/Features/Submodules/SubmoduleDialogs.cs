namespace BeautyGit;

public sealed partial class MainPage
{
    async Task ChangeModules(Func<Task> change, string message, string? reveal = null)
    {
        await ChangeRepository(
            title,
            change,
            ct =>
            {
                showModules = true;
                if (reveal != null)
                {
                    FilterRefs("");
                    var folders = BranchFolders();
                    for (var i = reveal.IndexOf('/'); i >= 0; i = reveal.IndexOf('/', i + 1))
                        folders.Remove("/module/" + reveal[..i]);
                }
                RevealGroup(moduleGroup);
                return Task.CompletedTask;
            },
            success: message
        );
    }

    void AddModule()
    {
        string url = "",
            path = "",
            branch = "";
        var suggest = true;
        void SetUrl(string value) =>
            Update(() =>
            {
                url = value;
                if (suggest)
                    path = LaunchCommand.InferCloneFolderName(value) ?? "";
            });
        void SetPath(string value) =>
            Update(() =>
            {
                path = value;
                suggest = false;
            });
        Show(
            "添加子模块",
            () =>
                Box(
                    "form",
                    Field("仓库地址", Txt("https://…", url, SetUrl, "moduleUrl", submit: true)),
                    Field("仓库内的相对路径", Txt("libs/common", path, SetPath, "modulePath", submit: true)),
                    Field("跟踪分支（可选）", Txt("使用远程默认分支", branch, s => Update(() => branch = s), "moduleBranch", submit: true)),
                    T("添加成功后会暂存子模块和 .gitmodules。", "muted small wrap")
                ),
            "添加",
            () => ChangeModules(() => repo!.AddSubmodule(url, path, lifetime.Token, branch), "已添加子模块", path.Trim().Replace('\\', '/')),
            () => url.Trim() != "" && path.Trim() != ""
        );
    }

    void ConfirmModules(SubmoduleInfo[] modules, bool sync = false)
    {
        var single = modules.Length == 1;
        var first = modules[0];
        var available = modules.Where(m => sync ? m.Head != null && m.Url != "" : m.CanUpdate).ToHashSet();
        var selected = new HashSet<SubmoduleInfo>(available);
        if (selected.Count == 0)
        {
            Notify(ToastKind.Info, single ? $"{first.Path} · {ModuleStatus(first)}，请先检查子模块。" : "没有可更新的子模块，请先处理本地修改或异常。");
            return;
        }

        var recursive = false;
        var remote = false;
        var init = single && first.Head == null;
        var label =
            sync ? "同步仓库地址"
            : init ? "初始化子模块"
            : "更新子模块";
        Node Row(SubmoduleInfo item)
        {
            var text = item.Path + "  ·  " + ModuleStatus(item);
            if (!available.Contains(item))
                return T(text + "，已跳过", "small muted wrap");
            return Option("moduleChoice", text, selected.Contains(item), () =>
                Update(() =>
                {
                    if (!selected.Add(item))
                        selected.Remove(item);
                })
            );
        }
        string VersionHint() =>
            remote ? "父仓库会显示版本变更，需要另行暂存。"
            : single ? $"默认检出父仓库记录的 {first.Target[..8]}，按需下载。"
            : "默认按父仓库记录初始化并检出，按需下载。";

        Show(
            label,
            () =>
                Box(
                    "form",
                    single
                        ? T(first.Path, "strong wrap")
                        : Box(
                            "column moduleSelection",
                            Box(
                                "line",
                                T($"已选择 {selected.Count} / {modules.Length} 个子模块", "small strong grow"),
                                modules.Length > 3
                                    ? Btn(
                                        selected.Count == available.Count ? "取消全选" : "全选",
                                        () =>
                                            Update(() =>
                                            {
                                                if (selected.Count == available.Count)
                                                    selected.Clear();
                                                else
                                                    selected.UnionWith(available);
                                            }),
                                        null,
                                        "flat"
                                    )
                                    : null
                            ),
                            ListBox("column moduleChoices", modules.Select(Row))
                        ),
                    single && first.Url is { Length: > 0 } address ? T(address, "tiny muted wrap") : null,
                    !sync && single && first.Head != null && first.Head != first.Target
                        ? T("当前提交 " + first.Head[..8] + "  ·  父仓库记录 " + first.Target[..8], "small muted wrap")
                        : null,
                    Box(
                        "column moduleOptions",
                        Option("recursiveModules", "递归处理嵌套子模块", recursive, () => Update(() => recursive = !recursive)),
                        sync ? null : Option("remoteModules", "更新到远程跟踪分支的最新提交", remote, () => Update(() => remote = !remote), note: VersionHint())
                    ),
                    sync ? T("根据 .gitmodules 同步本地远程地址，保留当前检出的版本。", "small muted wrap") : null
                ),
            sync ? "同步"
                : init ? "初始化"
                : "更新",
            () =>
                ChangeModules(
                    () => repo!.UpdateSubmodules(modules.Where(selected.Contains).ToArray(), sync, recursive, remote, lifetime.Token),
                    sync ? "已同步仓库地址"
                        : init ? "已初始化子模块"
                        : $"已更新 {selected.Count} 个子模块"
                ),
            () => selected.Count > 0
        );
    }

    void ManageModule(SubmoduleInfo item, ModuleAction action)
    {
        var move = action == ModuleAction.Move;
        var edit = action is ModuleAction.SetUrl or ModuleAction.SetBranch || move;
        if (move || !edit)
        {
            var path = repo!.WorkPath(item.Path);
            if (tabs.Any(t => Projects.Paths.Equals(t, path) || t.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                Notify(ToastKind.Info, "请先关闭此子模块及其嵌套仓库的标签页。");
                return;
            }
            if (item.Dirty || item.Head != null && item.Head != item.Target)
            {
                Notify(ToastKind.Info, "子模块有本地修改或版本不同，请先检查并处理。");
                return;
            }
        }

        var (title, field, placeholder, initial, hint, caption, success) = action switch
        {
            ModuleAction.SetUrl => ("修改仓库地址", "仓库地址", "https://…", item.Url, "将修改 .gitmodules 并同步本地地址。请检查变更后再暂存。", "保存", "已修改仓库地址"),
            ModuleAction.SetBranch => (
                "设置跟踪分支",
                "远程分支名",
                "留空使用远程默认分支",
                item.Branch,
                "仅影响更新到远程最新提交时使用的分支。输入 . 表示跟随父仓库的同名分支。",
                "保存",
                "已设置跟踪分支"
            ),
            ModuleAction.Move => (
                "移动或重命名子模块",
                "仓库内的新路径",
                "libs/common",
                item.Path,
                "请使用已有父目录下的新路径。Git 会暂存路径和 .gitmodules 的变更。",
                "移动",
                "已移动子模块"
            ),
            ModuleAction.Deinit => ("取消初始化", "", "", "", "将清空本地子模块目录并移除本地注册信息，保留父仓库中的引用。之后可重新初始化。", "取消初始化", "已取消初始化"),
            _ => ("移除子模块", "", "", "", "将移除子模块目录及父仓库中的引用，并暂存删除操作。如只想清理本地目录，请用“取消初始化”。", "移除", "已移除子模块"),
        };
        var value = initial;
        Show(
            title,
            () =>
                Box(
                    "form",
                    T(item.Path, "strong wrap"),
                    edit ? Field(field, Txt(placeholder, value, s => Update(() => value = s), "moduleValue", submit: true)) : null,
                    T(hint, "small muted wrap")
                ),
            caption,
            () => ChangeModules(() => repo!.ManageSubmodule(item, action, value, lifetime.Token), success, move ? value.Trim().Replace('\\', '/') : null),
            () => !edit || value.Trim() != initial && (action == ModuleAction.SetBranch || value.Trim().Length > 0)
        );
    }
}
