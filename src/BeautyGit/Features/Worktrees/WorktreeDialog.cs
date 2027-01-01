namespace BeautyGit;

public sealed partial class MainPage
{
    enum TreeSource
    {
        New,
        Local,
        Remote,
    }

    void CreateWorktreeDialog(string? local = null, RemoteRef? remote = null)
    {
        var s = data!;
        var source = repo!;
        var mainRoot = s.Worktrees.FirstOrDefault(t => t.Main && !t.Bare)?.Folder ?? source.Root;
        string? directory = null;
        string? directoryError = null;
        try
        {
            directory = Repository.ResolveWorktreeDirectory(mainRoot, prefs.WorktreeDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            directoryError = ex.Message;
        }
        var locals = s.OrderedBranches.Where(b => b != s.Branch && s.LocalRefs[b].Worktree.Length == 0).ToArray();
        var remotes = s.RemoteTrees.SelectMany(r => r.Branches.Values).ToArray();
        var mode =
            local != null ? TreeSource.Local
            : remote != null ? TreeSource.Remote
            : TreeSource.New;
        local ??= locals.FirstOrDefault();
        remote ??= remotes.FirstOrDefault();
        var newName = "";
        var trackingName = remote == null ? "" : TrackingName(remote);
        string? customFolder = null;

        string Branch() =>
            mode switch
            {
                TreeSource.Local => local ?? "",
                TreeSource.Remote => trackingName.Trim(),
                _ => newName.Trim(),
            };

        string Folder() => customFolder?.Trim() ?? (directory == null ? "" : Repository.DefaultWorktreeFolder(directory, Branch()));

        string? Issue()
        {
            if (customFolder == null && directoryError != null)
                return directoryError;
            var branch = Branch();
            if (branch == "")
                return null;
            if (mode != TreeSource.Local && s.LocalRefs.ContainsKey(branch))
                return "本地分支已存在，请选择已有分支或更换名称。";
            if (branch.StartsWith('-') || branch is "HEAD" or "." or ".." || branch.Contains("..") || branch.Any(char.IsWhiteSpace))
                return "请输入有效的分支名。";
            var path = Folder();
            if (path.Length > 0 && !Path.IsPathFullyQualified(path))
                return "请填写完整的工作树目录。";
            if (s.Worktrees.Any(t => Projects.Paths.Equals(t.Folder, path)))
                return "该目录已被工作树使用。";
            return null;
        }

        void Browse() => Run("选择工作树目录", async () =>
            {
                var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = "选择空目录作为工作树" });
                if (folder?.Path is { Length: > 0 } value)
                    customFolder = value;
            });

        Node Method(TreeSource value, string key, string text) => Strategy(key, text, mode == value, () => Update(() => mode = value));

        Node BranchPicker()
        {
            var isRemote = mode == TreeSource.Remote;
            var value = isRemote ? remote!.FullName : local!;
            var icon = isRemote ? L.Cloud : Graphic("branch");
            void Select(string name) =>
                Update(() =>
                {
                    if (isRemote)
                    {
                        remote = s.RemoteByName(name)!;
                        trackingName = TrackingName(remote);
                    }
                    else
                        local = name;
                });
            var names = isRemote ? remotes.Select(r => r.FullName) : locals;
            return DropdownField(Dropdown.LocalBranch, DropdownButton(Dropdown.LocalBranch, "treeSource", value, Icon(icon, 15, "muted")), () =>
                ListBox("picker branchPicker", names.Select(b => DropdownChoice(b, value == b, () => Select(b), Icon(icon, 15, "muted"), "treeSourceOption")))
            );
        }

        Node Form()
        {
            var description = mode switch
            {
                TreeSource.Local => "仅可选择尚未在其他工作树检出的本地分支。",
                TreeSource.Remote => "创建跟踪该远程分支的本地分支，当前工作区保持不变。",
                _ => "基于 " + (s.Branch == "HEAD" ? s.Head![..8] : s.Branch) + " 的最新提交创建分支，未提交的改动保留在当前工作区。",
            };
            return Box(
                "form opForm",
                locals.Length + remotes.Length == 0
                    ? null
                    : Box(
                        "line opMethods",
                        Method(TreeSource.New, "treeNew", "新建分支"),
                        locals.Length > 0 ? Method(TreeSource.Local, "treeLocal", "已有本地分支") : null,
                        remotes.Length > 0 ? Method(TreeSource.Remote, "treeRemote", "远程分支") : null
                    ),
                mode == TreeSource.New ? null : Field(mode == TreeSource.Remote ? "远程分支" : "本地分支", BranchPicker()),
                mode == TreeSource.Local
                    ? null
                    : Field(
                        mode == TreeSource.Remote ? "新建本地分支" : "新分支名",
                        Txt(
                            "例如 feature/login",
                            mode == TreeSource.Remote ? trackingName : newName,
                            v =>
                                Update(() =>
                                {
                                    if (mode == TreeSource.Remote)
                                        trackingName = v;
                                    else
                                        newName = v;
                                }),
                            "treeBranch",
                            submit: true
                        )
                    ),
                Field(
                    "工作树目录",
                    Box(
                        "line",
                        Box("grow", Txt("选择空目录或填写新目录的完整路径", customFolder ?? Folder(), v => Update(() => customFolder = v), "treeFolder", submit: true)),
                        Btn("选择目录", Browse, L.FolderOpen, "outline browseTree")
                    )
                ),
                Issue() is { } issue ? T(issue, "small error wrap") : T(description, "small muted wrap")
            );
        }

        Show(
            "新建工作树",
            Form,
            "创建",
            async () =>
            {
                var name = Branch();
                var path = Folder();
                await ChangeRepository(
                    "新建工作树",
                    async () =>
                    {
                        if (mode == TreeSource.Remote)
                            await source.CheckoutRemote(remote!, name, lifetime.Token, path);
                        else
                            await source.CreateWorktree(name, path, mode == TreeSource.New, lifetime.Token);
                        if (!await source.TryExcludeWorktree(path, s.Worktrees, lifetime.Token))
                            Notify(ToastKind.Info, "工作树已创建，未能在本地忽略该目录，请检查 Git 忽略规则。", path: source.Root);
                    },
                    ct =>
                    {
                        showWorktrees = true;
                        FilterRefs("");
                        RevealGroup(worktreeGroup);
                        return Task.CompletedTask;
                    },
                    success: "已创建工作树 " + name
                );
            },
            () => Branch().Length > 0 && Folder().Length > 0 && Issue() == null
        );
    }
}
