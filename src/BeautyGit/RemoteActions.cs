namespace BeautyGit;

public sealed partial class MainPage
{
    void FetchRemote(string remote) => FetchJob(repo!.Root, remote);

    void RemoteMenu(string remote, MenuItem Item, Action Divider)
    {
        Item("fetch", L.Download, "获取 (fetch)  " + remote, () => FetchRemote(remote));
        Item("prune", L.Trash2, "清理失效的远程引用", () =>
            NetworkOperation("清理远程引用", $"清理本机记录中已经在 {remote} 删除的分支。远程仓库保持不变。", (source, ct) => source.PruneRemote(remote, ct))
        );
        Divider();
        Item("editRemote", L.Pencil, "编辑 " + remote + " 的名称和地址", () => RemoteEditor(remote));
        Item("addRemote", L.Plus, "添加远程仓库", () => RemoteEditor(null));
        Item("delete", L.Trash2, "移除远程仓库 " + remote, () => RemoveRemote(remote));
        Divider();
        Item("address", L.Globe, "查看远程地址", () =>
            Run("读取远程地址", async () =>
            {
                var address = await repo!.RemoteAddress(remote);
                Show("远程仓库", () => Box("form", T(remote, "strong wrap"), Box("line", T(address, "wrap grow"), CopyButton(address, "复制地址"))));
            })
        );
        Item("copy", L.Copy, "复制远程名称", () => CopyBranch(remote), "Ctrl+C");
    }

    void RemoteBranchMenu(RemoteRef branch, MenuItem Item, Action Divider)
    {
        var s = data!;
        var name = branch.FullName;
        var ready = s.Rebase == null && s.Pending == null;
        var integrate = ready && !s.Merging && s.Head != null && s.LocalRefs.ContainsKey(s.Branch);
        var local = branch.TrackedLocal(s);
        if (ready)
        {
            var checkout =
                local == null ? "检出 (checkout)  " + name
                : local == s.Branch ? "当前分支已跟踪 " + name
                : s.LocalRefs[local].Worktree.Length > 0 ? "打开工作树 " + local
                : "检出 (checkout)  " + local + "  ←  " + name;
            Item("switch", L.Check, checkout, () => CheckoutRemote(branch), "双击", local != s.Branch);
            Item("worktree", L.FolderPlus, "检出 " + name + " 为新工作树", () => RemoteWorktree(branch));
            Divider();
        }
        if (integrate)
        {
            Item("pull", L.Download, $"拉取 (pull)  {name} 至 {s.Branch}", () => PullDialog(branch));
            Item("merge", MergeIcon, $"合并 (merge)  {name} 至 {s.Branch}", () => PreviewMerge(name, true));
            Item("rebase", RebaseIcon, $"变基 (rebase)  {s.Branch} 至 {name}", () => PreviewRebase(name, false, true));
            Divider();
            Item("interactive", L.ArrowUpDown, $"交互式变基  {s.Branch} 至 {name}", () => PreviewRebase(name, true, true), enabled: branch.Tip != s.Head);
            Divider();
        }
        if (s.Head != null)
            Item("compare", SwitchIcon, "与当前 HEAD 比较", () => CompareBranch(name, "HEAD", s.Branch, true));
        Item("compareRef", SplitIcon, "与其他分支或标签比较", () => ChooseReference(name, false, true));
        Divider();
        Item("describe", L.SquarePen, "编辑 " + name + " 的描述", () => DescribeBranch(name, true));
        if (ready)
        {
            Item("delete", L.Trash2, "删除远程分支 " + name, () => DeleteRemote(branch), "Delete");
            Divider();
            Item("new", Graphic("branch"), "新建分支", () => EditBranch(name, "new", "新建分支", true));
            Item("tag", L.Tag, "新建标签", () => CreateTagDialog(Repository.BranchReference(name, true), name, L.Cloud));
        }
        Divider();
        Item("archive", L.Archive, "存档 (archive)", () => ExportBranch(name, true));
        Divider();
        Item("copy", L.Copy, "复制分支名", () => CopyBranch(name), "Ctrl+C");
    }

    void DeleteRemote(RemoteRef branch) =>
        Show(
            "删除远程分支",
            () =>
                Box(
                    "form",
                    T(branch.FullName, "strong wrap"),
                    T($"将从服务器 {branch.Remote} 删除分支 {branch.Name}，其他成员也会受影响。本地分支会保留。", "wrap"),
                    T("如果服务器上的分支已更新，Git 会拒绝此次删除。", "small muted wrap")
                ),
            "删除远程分支",
            () => QueueNetwork("删除远程分支", (source, ct) => source.DeleteRemoteBranch(branch, ct))
        );

    void CheckoutRemote(RemoteRef branch)
    {
        if (busy != "" || data!.Rebase != null)
            return;
        if (ProtectPreferences(() => CheckoutRemote(branch)))
            return;
        if (InPreferences)
            Dismiss();
        if (branch.TrackedLocal(data) is { } local)
        {
            if (local == data.Branch)
            {
                NavigateBranch(branch.FullName, true);
                return;
            }
            var worktree = data.LocalRefs[local].Worktree;
            if (worktree.Length > 0)
                SelectTab(worktree);
            else
                SwitchBranch(local);
            return;
        }
        NewTrackingBranch(branch, null);
    }

    void RemoteWorktree(RemoteRef branch) => Run("选择工作树目录", async () =>
        {
            var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = "选择空目录作为工作树" });
            if (folder?.Path is { Length: > 0 } path)
                NewTrackingBranch(branch, path);
        });

    void NewTrackingBranch(RemoteRef branch, string? folder)
    {
        var s = data!;
        var exists = s.LocalRefs.ContainsKey(branch.Name);
        var name = exists ? branch.Name + "-" + branch.Remote.Replace('/', '-') : branch.Name;
        Show(
            folder == null ? "检出远程分支" : "创建工作树",
            () =>
                Box(
                    "form",
                    Box("line", Icon(L.Cloud, 16), T(branch.FullName, "strong grow wrap")),
                    Field("本地分支名", Txt("输入本地分支名", name, v => Update(() => name = v), "trackingName", submit: true)),
                    exists ? T("已存在同名本地分支，请为新分支使用其他名称。", "small wrap") : null,
                    folder == null ? T("创建并切换到跟踪该远程分支的本地分支。", "muted small wrap") : T(folder, "muted small wrap"),
                    folder == null && s.Changes.Length > 0
                        ? T(prefs.Sync.AutoStashBranches ? CheckoutStashHint : "工作区有未提交的改动。遇到覆盖风险时 Git 会停止检出。", "wrap")
                        : null
                ),
            folder == null ? "检出" : "创建",
            async () =>
            {
                var local = name.Trim();
                if (data!.LocalRefs.ContainsKey(local))
                    throw new InvalidOperationException("本地分支已存在，请更换名称。");
                if (folder == null && (data.Merging || data.Changes.Any(c => c.Conflict)))
                    throw new InvalidOperationException("请先完成或中止当前合并。");
                await ApplyCheckout(() => repo!.CheckoutRemote(branch, local, lifetime.Token, folder), folder == null && prefs.Sync.AutoStashBranches);
                RevealBranch(local);
                if (folder == null && page == "history")
                    await LocateBranch(local, lifetime.Token);
            },
            () => !string.IsNullOrWhiteSpace(name)
        );
    }
}
