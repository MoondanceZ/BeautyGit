namespace BeautyGit;

public sealed partial class MainPage
{
    bool Pinned(string branch) => prefs.PinnedBranches.GetValueOrDefault(repo!.Root)?.Contains(branch) == true;

    void PinBranch(string branch) =>
        Update(
            () =>
            {
                if (!prefs.PinnedBranches.TryGetValue(repo!.Root, out var pinned))
                    prefs.PinnedBranches[repo.Root] = pinned = [];
                if (!pinned.Remove(branch))
                    pinned.Add(branch);
            },
            true
        );

    void CopyBranch(string branch) => Run("复制分支名", () => CopyToClipboard(branch));

    void BranchShortcut(KeyEvent e, BranchTarget target)
    {
        var branch = target.Name;
        Action? command = null;
        if (e.HasPrimaryModifier && e.Key.Equals("c", StringComparison.OrdinalIgnoreCase))
            command = () => CopyBranch(branch);
        if (data!.Rebase == null && !target.IsRoot && target.Remote is { } remote)
        {
            if (e.Key is "Delete" or "Backspace")
                command = () => DeleteRemote(remote);
        }
        else if (data.Rebase == null && !target.IsRoot)
        {
            if (e.Key == "F2" && (branch == data.Branch || data.LocalRefs[branch].Worktree.Length == 0))
                command = () => EditBranch(branch, "rename", "重命名分支");
            if (e.Key is "Delete" or "Backspace" && branch != data.Branch && data.LocalRefs[branch].Worktree.Length == 0)
                command = () => ConfirmDeleteLocal(branch);
        }
        if (command == null)
            return;
        e.PreventDefault();
        e.StopPropagation();
        if (MenuVisible)
            CloseBranchMenu();
        command();
    }

    void DescribeBranch(string branch, bool remote = false) => Run("读取分支描述", async () =>
        {
            var text = await repo!.BranchDescription(branch, remote);
            Show(
                "编辑分支描述",
                () => Box("form", T(branch, "strong wrap"), Txt("输入分支描述", text, v => text = v, "description", true)),
                "保存",
                () => repo.SetBranchDescription(branch, text, remote)
            );
        });

    void ChooseReference(string branch, bool track, bool remote = false, bool isTag = false) => Run("读取引用", async () =>
        {
            var remotes = await repo!.RemoteBranches();
            var references = remotes.Select(n => (Name: n, Ref: "refs/remotes/" + n, Icon: L.Cloud));
            if (!track)
                references = data!
                    .OrderedBranches.Select(n => (n, "refs/heads/" + n, Graphic("branch")))
                    .Concat(references)
                    .Concat(data.Tags.Select(n => (n, "refs/tags/" + n, L.Tag)));
            var sourceRef = isTag ? "refs/tags/" + branch : Repository.BranchReference(branch, remote);
            var list = references.Where(i => i.Ref != sourceRef).ToArray();
            var search = "";
            Node Content()
            {
                var items = list.Where(i => Match(i.Name, search)).ToArray();
                return Box(
                    "form",
                    T(branch, "strong wrap"),
                    Search(track ? "搜索远程分支" : "搜索分支或标签", search, s => Update(() => search = s), "pickRef"),
                    items.Length == 0
                        ? T("没有匹配的引用", "small muted")
                        : ListBox(
                            "picker branchPicker",
                            items.Select(i =>
                                Btn(
                                    i.Name,
                                    () =>
                                    {
                                        if (!track)
                                        {
                                            if (isTag)
                                                CompareRefs(i.Ref, i.Name, sourceRef, branch);
                                            else
                                                CompareBranch(branch, i.Ref, i.Name, remote);
                                        }
                                        else
                                            BranchOperation("设置上游", $"将 {branch} 的上游设为 {i.Name}。", () => repo.Track(branch, i.Name));
                                    },
                                    i.Icon,
                                    "flat"
                                )
                            )
                        )
                );
            }
            Show(track ? "选择上游分支" : "选择比较对象", Content);
        });

    void BranchOperation(string title, string message, Func<Task> operation) => Show(title, () => Box("form", T(message, "wrap")), title, () => WithRefresh(operation));

    void CheckoutWorktree(string name) => Run("选择工作树目录", async () =>
        {
            var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = "选择空目录作为工作树" });
            if (folder?.Path is not { Length: > 0 } path)
                return;
            BranchOperation("创建工作树", $"将 {name} 检出到独立工作树。\n{path}", () => repo!.AddWorktree(name, path, lifetime.Token));
        });

    void ExportBranch(string name, bool remote = false) => Run("导出分支", async () =>
        {
            var file = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = "导出分支存档",
                    SuggestedFileName = name.Replace('/', '-') + ".zip",
                    DefaultExtension = "zip",
                }
            );
            if (file?.Path is not { Length: > 0 } path)
                return;
            await repo!.ArchiveBranch(name, path, lifetime.Token, remote);
            Notify(ToastKind.Success, "已导出 " + Path.GetFileName(path));
        });
}
