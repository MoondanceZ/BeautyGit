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
                return Strings.LocalBranchExistsSelectItOrChoose;
            if (branch.StartsWith('-') || branch is "HEAD" or "." or ".." || branch.Contains("..") || branch.Any(char.IsWhiteSpace))
                return Strings.EnterAValidBranchName;
            var path = Folder();
            if (path.Length > 0 && !Path.IsPathFullyQualified(path))
                return Strings.EnterTheFullWorktreePath;
            if (s.Worktrees.Any(t => Projects.Paths.Equals(t.Folder, path)))
                return Strings.FolderAlreadyUsedByAWorktree;
            return null;
        }

        void Browse() => Run(Strings.ChooseWorktreeFolder, async () =>
            {
                var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = Strings.ChooseAnEmptyWorktreeFolder });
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
                TreeSource.Local => Strings.OnlyLocalBranchesNotCheckedOutIn,
                TreeSource.Remote => Strings.CreateATrackingBranchAndLeaveThe,
                _ => Strings.BranchFromTheTipOf + (s.Branch == "HEAD" ? s.Head![..8] : s.Branch) + Strings.UncommittedChangesStayInTheCurrentWorking,
            };
            return Box(
                "form opForm",
                locals.Length + remotes.Length == 0
                    ? null
                    : Box(
                        "line opMethods",
                        Method(TreeSource.New, "treeNew", Strings.BranchActionsNewBranch),
                        locals.Length > 0 ? Method(TreeSource.Local, "treeLocal", Strings.WorktreeDialogExistingBranch) : null,
                        remotes.Length > 0 ? Method(TreeSource.Remote, "treeRemote", Strings.WorktreeDialogRemoteBranch) : null
                    ),
                mode == TreeSource.New ? null : Field(mode == TreeSource.Remote ? Strings.WorktreeDialogRemoteBranch : Strings.IntegrationDialogsLocalBranch, BranchPicker()),
                mode == TreeSource.Local
                    ? null
                    : Field(
                        mode == TreeSource.Remote ? Strings.NewLocalBranch : Strings.NewBranch,
                        Txt(
                            Strings.EGFeatureLogin,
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
                    Strings.WorktreeDialogWorktreeFolder,
                    Box(
                        "line",
                        Box("grow", Txt(Strings.EmptyFolderOrFullPathToA, customFolder ?? Folder(), v => Update(() => customFolder = v), "treeFolder", submit: true)),
                        Btn(Strings.Browse, Browse, L.FolderOpen, "outline browseTree")
                    )
                ),
                Issue() is { } issue ? T(issue, "small error wrap") : T(description, "small muted wrap")
            );
        }

        Show(
            Strings.NewWorktree,
            Form,
            Strings.Create,
            async () =>
            {
                var name = Branch();
                var path = Folder();
                await ChangeRepository(
                    Strings.NewWorktree,
                    async () =>
                    {
                        if (mode == TreeSource.Remote)
                            await source.CheckoutRemote(remote!, name, lifetime.Token, path);
                        else
                            await source.CreateWorktree(name, path, mode == TreeSource.New, lifetime.Token);
                        if (!await source.TryExcludeWorktree(path, s.Worktrees, lifetime.Token))
                            Notify(ToastKind.Info, Strings.WorktreeCreatedButTheFolderCouldNot, path: source.Root);
                    },
                    ct =>
                    {
                        showWorktrees = true;
                        FilterRefs("");
                        RevealGroup(worktreeGroup);
                        return Task.CompletedTask;
                    },
                    success: Strings.WorktreeCreated + name
                );
            },
            () => Branch().Length > 0 && Folder().Length > 0 && Issue() == null
        );
    }
}
