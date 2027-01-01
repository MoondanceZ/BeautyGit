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

    void CopyBranch(string branch) => RunReadOnly(Strings.CopyBranchName, () => CopyToClipboard(branch));

    void BranchShortcut(KeyEvent e, BranchTarget target)
    {
        var branch = target.Name;
        Action? command = null;
        if (e.HasPrimaryModifier && e.Key.Equals("c", StringComparison.OrdinalIgnoreCase))
            command = () => CopyBranch(branch);
        var ready = data is { Rebase: null, Pending: null } && !target.IsRoot;
        if (ready && target.Remote is { } remote)
        {
            if (e.Key is "Delete" or "Backspace")
                command = () => DeleteRemote(remote);
        }
        else if (ready && data!.LocalRefs.TryGetValue(branch, out var local))
        {
            if (e.Key == "F2" && (branch == data.Branch || local.Worktree.Length == 0))
                command = () => EditBranch(branch, "rename", Strings.RenameBranch);
            if (e.Key is "Delete" or "Backspace" && branch != data.Branch && local.Worktree.Length == 0)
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
                Strings.BranchToolsEditBranchDescription,
                () => Box("form", T(branch, "strong wrap"), Txt(Strings.EnterABranchDescription, text, v => text = v, "description", true)),
                Strings.Save,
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
                    BranchOperation(Strings.BranchToolsSetUpstream, Strings.SetUpstreamOfTo(branch, item.Name), () => repo.Track(branch, item.Name));
                else
                    CompareRefs(item.Ref, item.Name, sourceRef, branch);
            }
            ShowPicker(
                track ? Strings.SelectUpstream : Strings.SelectComparison,
                list,
                Select,
                (item, active, click) => PickerRow(item.Name, item.Icon, active, click, item.Ref),
                item => item.Name,
                track ? Strings.SearchRemoteBranches : Strings.SearchBranchesOrTags,
                branch
            );
        });

    void BranchOperation(string title, string message, Func<Task> operation) => Show(title, () => Box("form", T(message, "wrap")), title, () => WithRefresh(operation));

    void ExportBranch(string name, bool remote = false) => Run(Strings.ExportBranch, async () =>
        {
            var file = await Platform.Files.SaveFileAsync(
                new FilePickerOptions
                {
                    Title = Strings.ExportBranchArchive,
                    SuggestedFileName = name.Replace('/', '-') + ".zip",
                    DefaultExtension = "zip",
                }
            );
            if (file?.Path is not { Length: > 0 } path)
                return;
            ExportRepository(path, () => repo!.ArchiveBranch(name, path, lifetime.Token, remote));
        });
}
