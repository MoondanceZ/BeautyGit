namespace BeautyGit;

public sealed partial class MainPage
{
    void OpenLinked(string path)
    {
        Dismiss();
        SelectTab(path);
    }

    void OpenSubmodules() => ReadView((source, ct) => source.Submodules(ct), ShowModules);

    async Task UpdateModules(Func<Task> action)
    {
        await WithRefresh(action);
        ShowModules(await repo!.Submodules(lifetime.Token));
    }

    void ShowModules(SubmoduleInfo[] modules)
    {
        void Confirm(SubmoduleInfo item, bool sync)
        {
            var label =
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
                () => UpdateModules(() => repo!.UpdateSubmodule(item, sync, lifetime.Token)),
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
                () => UpdateModules(() => repo!.AddSubmodule(url, path, lifetime.Token)),
                () => url.Trim() != "" && path.Trim() != "",
                returnTo: () => ShowModules(modules)
            );
        }
        Node Row(SubmoduleInfo item)
        {
            var ready = item.Head != null;
            var status =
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
}
