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

    void CopyBranch(string branch) => RunReadOnly("复制分支名", () => CopyToClipboard(branch));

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

    void DescribeBranch(string branch, bool remote = false) =>
        QueryRepository(async token =>
        {
            var text = await repo!.BranchDescription(branch, remote);
            token.ThrowIfCancellationRequested();
            var original = text;
            Show(
                "编辑分支描述",
                () => Box("form", T(branch, "strong wrap"), Txt("输入分支描述", text, v => text = v, "description", true)),
                "保存",
                () => WithRefresh(() => repo.SetBranchDescription(branch, text, remote)),
                hasEdits: () => text != original
            );
        });

    void ChooseReference(string branch, bool track, bool remote = false, bool isTag = false) =>
        QueryRepository(async token =>
        {
            var remotes = await repo!.RemoteBranches();
            token.ThrowIfCancellationRequested();
            var references = remotes.Select(n => (Name: n, Ref: "refs/remotes/" + n, Icon: L.Cloud));
            if (!track)
                references = data!
                    .OrderedBranches.Select(n => (n, "refs/heads/" + n, Graphic("branch")))
                    .Concat(references)
                    .Concat(data.Tags.Select(n => (n, "refs/tags/" + n, L.Tag)));
            var sourceRef = isTag ? "refs/tags/" + branch : Repository.BranchReference(branch, remote);
            var list = references.Where(i => i.Ref != sourceRef).ToArray();
            void Select((string Name, string Ref, SvgDocument Icon) item)
            {
                if (track)
                    BranchOperation("设置上游", $"将 {branch} 的上游设为 {item.Name}。", () => repo.Track(branch, item.Name));
                else
                    CompareRefs(item.Ref, item.Name, sourceRef, branch);
            }
            ShowPicker(
                track ? "选择上游分支" : "选择比较对象",
                list,
                Select,
                (item, active, click) => PickerRow(item.Name, item.Icon, active, click, item.Ref),
                item => item.Name,
                track ? "搜索远程分支" : "搜索分支或标签",
                branch
            );
        });

    void BranchOperation(string title, string message, Func<Task> operation) => Show(title, () => Box("form", T(message, "wrap")), title, () => WithRefresh(operation));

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
            ExportRepository(path, () => repo!.ArchiveBranch(name, path, lifetime.Token, remote));
        });
}
