namespace BeautyGit;

public sealed partial class MainPage
{
    void FetchRemote(string remote) => FetchJob(repo!.Root, remote);

    void RemoteMenu(string remote, MenuItem Item, Action Divider)
    {
        Item("fetch", L.Download, Strings.RemoteActionsFetch + remote, () => FetchRemote(remote));
        Item("prune", L.Trash2, Strings.PruneStaleRefs, () =>
            NetworkOperation(Strings.PruneRemoteRefs, Strings.RemoveLocalTrackingRefsForBranchesDeleted(remote), (source, ct) => source.PruneRemote(remote, ct))
        );
        Divider();
        Item("editRemote", L.Pencil, Strings.EditRemoteAddress(remote), () => RemoteEditor(remote));
        Item("addRemote", L.Plus, Strings.AddRemote, () => RemoteEditor(null));
        Item("delete", L.Trash2, Strings.RemoteActionsRemoveRemote + remote, () => RemoveRemote(remote));
        Divider();
        Item("address", L.Globe, Strings.ViewRemoteURL, () =>
            QueryRepository(async token =>
            {
                var address = await repo!.RemoteAddress(remote);
                token.ThrowIfCancellationRequested();
                Show(
                    Strings.Remote,
                    () => Box("form", T(remote, "strong wrap"), Box("line", T(address, "wrap grow"), CopyButton(address, Strings.CopyURL))),
                    kind: DialogKind.Remote
                );
            })
        );
        Item("copy", L.Copy, Strings.CopyRemoteName, () => CopyBranch(remote), "Ctrl+C");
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
                local == null ? Strings.CheckOut + name
                : local == s.Branch ? Strings.AlreadyTracking + name
                : s.LocalRefs[local].Worktree.Length > 0 ? Strings.OpenWorktree + local
                : Strings.CheckOut + local + "  ←  " + name;
            Item("switch", L.Check, checkout, () => CheckoutRemote(branch), Strings.DoubleClick, local != s.Branch);
            Item("worktree", L.FolderPlus, Strings.BranchActionsCheckOut + name + Strings.InANewWorktree, () => CreateWorktreeDialog(remote: branch));
            Divider();
        }
        if (integrate)
        {
            Item("pull", L.Download, Strings.RemoteActionsPullInto(name, s.Branch), () => PullDialog(branch));
            Item("merge", MergeIcon, Strings.MergeInto(name, s.Branch), () => PreviewMerge(name, true));
            Item("rebase", RebaseIcon, Strings.RebaseOnto(s.Branch, name), () => PreviewRebase(name, false, true));
            Divider();
            Item("interactive", L.ArrowUpDown, Strings.InteractivelyRebaseOnto(s.Branch, name), () => PreviewRebase(name, true, true), enabled: branch.Tip != s.Head);
            Divider();
        }
        if (s.Head != null)
            Item("compare", SwitchIcon, Strings.CompareWithHEAD, () => CompareBranch(name, "HEAD", s.Branch, true));
        Item("compareRef", SplitIcon, Strings.CompareWithBranchOrTag, () => ChooseReference(name, false, true));
        Divider();
        Item("describe", L.SquarePen, Strings.EditBranchDescription(name), () => DescribeBranch(name, true));
        if (ready)
        {
            Item("delete", L.Trash2, Strings.DeleteRemoteBranch + name, () => DeleteRemote(branch), "Delete");
            Divider();
            Item("new", Graphic("branch"), Strings.BranchActionsNewBranch, () => EditBranch(name, "new", Strings.BranchActionsNewBranch, true));
            Item("tag", L.Tag, Strings.NewTag, () => CreateTagDialog(Repository.BranchReference(name, true), name, L.Cloud));
        }
        Divider();
        Item("archive", L.Archive, Strings.Archive, () => ExportBranch(name, true));
        Divider();
        Item("copy", L.Copy, Strings.CopyBranchName, () => CopyBranch(name), "Ctrl+C");
    }

    void DeleteRemote(RemoteRef branch) =>
        Show(
            Strings.RemoteActionsDeleteRemoteBranch,
            () =>
                Box(
                    "form",
                    T(branch.FullName, "strong wrap"),
                    T(Strings.DeleteBranchOnThisAffectsOthersThe(branch.Remote, branch.Name), "wrap"),
                    T(Strings.GitWillRefuseDeletionIfTheBranch, "small muted wrap")
                ),
            Strings.RemoteActionsDeleteRemoteBranch,
            () => QueueNetwork(Strings.RemoteActionsDeleteRemoteBranch, (source, ct) => source.DeleteRemoteBranch(branch, ct)),
            destructive: true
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
            SwitchBranch(local);
            return;
        }
        NewTrackingBranch(branch);
    }

    string TrackingName(RemoteRef branch) => data!.LocalRefs.ContainsKey(branch.Name) ? branch.Name + "-" + branch.Remote.Replace('/', '-') : branch.Name;

    void NewTrackingBranch(RemoteRef branch)
    {
        var s = data!;
        var exists = s.LocalRefs.ContainsKey(branch.Name);
        var name = TrackingName(branch);
        Show(
            Strings.CheckOutRemoteBranch,
            () =>
                Box(
                    "form",
                    Box("line", Icon(L.Cloud, 16), T(branch.FullName, "strong grow wrap")),
                    Field(Strings.LocalBranchName, Txt(Strings.EnterLocalBranchName, name, v => Update(() => name = v), "trackingName", submit: true)),
                    exists ? T(Strings.LocalBranchExistsGiveTheNewBranch, "small wrap") : null,
                    T(Strings.CreateAndSwitchToALocalBranch, "muted small wrap"),
                    s.Changes.Length > 0 ? T(prefs.Sync.AutoStashBranches ? CheckoutStashHint : Strings.UncommittedChangesGitStopsIfCheckoutWould, "wrap") : null
                ),
            Strings.HistoryDialogsCheckOut,
            async () =>
            {
                var local = name.Trim();
                if (data!.LocalRefs.ContainsKey(local))
                    throw new InvalidOperationException(Strings.LocalBranchAlreadyExistsChooseAnotherName);
                if (data.Merging || data.Changes.Any(c => c.Conflict))
                    throw new InvalidOperationException(Strings.FinishOrAbortTheMergeFirst);
                await ApplyCheckout(source => source.CheckoutRemote(branch, local, lifetime.Token), prefs.Sync.AutoStashBranches, local);
            },
            () => !string.IsNullOrWhiteSpace(name)
        );
    }
}
