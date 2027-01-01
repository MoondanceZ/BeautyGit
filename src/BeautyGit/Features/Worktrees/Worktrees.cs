namespace BeautyGit;

public sealed partial class MainPage
{
    readonly Ref<Element> worktreeGroup = new();

    // Keep the header and as many rows as possible visible on expansion.
    void RevealGroup(Ref<Element> anchor)
    {
        Root!.RequestAfterLayout(() =>
        {
            if (!panelScrolls.TryGetValue("refs", out var panel) || panel.Scroll.Element is not { } viewport || anchor.Current is not { IsAttached: true } group)
                return;
            var scroll = panel.Scroll;
            var shift = Math.Min(group.BoundingRect.Top - viewport.BoundingRect.Top, group.BoundingRect.Bottom - viewport.BoundingRect.Bottom);
            if (shift > 0)
                scroll.JumpTo(0, Math.Min(scroll.OffsetY + shift, scroll.MaxOffset.Y));
        });
    }

    Node WorktreeGroup(Node header, bool expanded, WorktreeInfo[] trees)
    {
        var group = Box("column worktreeGroup", header);
        group.Ref = worktreeGroup;
        if (!expanded)
            return group;
        if (trees.Length == 0)
            group.Children.Add(
                data!.Worktrees.Length == 0 ? T(Strings.CannotReadWorktreesPressF5ToRetry, "tiny muted navHint") : T(Strings.NoAdditionalWorktrees, "tiny muted navHint emptyTrees")
            );
        for (var i = 0; i < trees.Length; i++)
            group.Children.Add(WorktreeRow(trees[i], i == trees.Length - 1));
        return group;
    }

    static string WorktreeLabel(WorktreeInfo tree) =>
        tree.Bare ? Strings.BareRepository
        : tree.Branch.Length > 0 ? tree.Branch
        : tree.Head.Length >= 8 ? Strings.DetachedHEAD + tree.Head[..8]
        : Strings.WorktreesDetachedHEAD;

    void OpenWorktree(string folder)
    {
        folder = Path.GetFullPath(folder);
        var tree = data!.Worktrees.FirstOrDefault(t => Projects.Paths.Equals(t.Folder, folder));
        if (tree?.Current == true)
            return;
        if (tree is { Missing: true } or { Bare: true })
        {
            Notify(ToastKind.Warning, tree.Missing ? Strings.WorktreeUnavailableCheckThePathOrPress : Strings.BareRepositoriesHaveNoWorkingDirectory);
            return;
        }
        SelectTab(folder);
    }

    Node WorktreeRow(WorktreeInfo tree, bool last)
    {
        var label = WorktreeLabel(tree);
        var width = sidebarWidth - (tree.Locked ? 117 : 98);
        var folder = Path.GetFileName(tree.Folder);
        var detail =
            tree.Missing ? Strings.WorktreesUnavailable + folder
            : tree.Current ? Strings.WorktreesCurrent + folder
            : FitLabel(tree.Folder, width, prefs.Fonts.UiSize - 2, path: true);
        var hint = label + (tree.Current ? Strings.WorktreesCurrent2 : "") + "\n" + tree.Folder;
        if (tree.Head.Length > 0)
            hint += "\nHEAD  " + tree.Head;
        if (tree.Locked)
            hint += Strings.Locked + (tree.LockReason.Length > 0 ? " · " + tree.LockReason : "");
        if (tree.Missing)
            hint += Strings.FolderUnavailable;
        hint += !tree.Current && !tree.Missing && !tree.Bare ? Strings.DoubleClickToOpenRightClickTo : Strings.RightClickForActions;

        void Open() => OpenWorktree(tree.Folder);
        void CopyPath() => RunReadOnly(Strings.CopyWorktreePath, () => CopyToClipboard(tree.Folder));
        void Menu(MenuItems items)
        {
            if (tree.Current && data!.Worktrees.FirstOrDefault(t => t.Main && !t.Missing && !t.Bare) is { } main)
                items.Add("openMainTree", L.FolderOpen, Strings.BackToMainRepository, () => OpenWorktree(main.Folder));
            if (!tree.Current && !tree.Bare)
                items.Add(
                    "openTree",
                    L.FolderOpen,
                    tabs.Contains(tree.Folder, Projects.Paths) ? Strings.SwitchToWorktree : Strings.OpenInNewTab,
                    Open,
                    Strings.DoubleClick,
                    !tree.Missing
                );
            items.Add("treeFolder", L.Folder, Strings.OpenInFileExplorer, () => OpenRepoFolder(tree.Folder), enabled: !tree.Missing);
            items.Add("copyTreePath", L.Copy, Strings.CopyWorktreePath, CopyPath, "Ctrl+C");
            if (tree.Missing && !tree.Prunable)
                return;
            items.Divider();
            if (!tree.Missing)
                items.Add("lockTree", tree.Locked ? L.LockOpen : L.Lock, tree.Locked ? Strings.UnlockWorktree : Strings.LockWorktree, () =>
                    ChangeWorktree(tree, tree.Locked ? "unlock" : "lock")
                );
            if (!tree.Current)
                items.Add(
                    "delete",
                    L.Trash2,
                    tree.Missing ? Strings.PruneStaleRecord : Strings.RemoveWorktree,
                    () => ChangeWorktree(tree, tree.Missing ? "prune" : "remove"),
                    enabled: !tree.Locked
                );
        }

        var name = BranchLabel(label, width, prefs.Fonts.UiSize - 1, tree.Current ? 600 : 400, true);
        var row = Hit(
            "branchRow worktreeRow" + (tree.Current ? " currentTree" : ""),
            Open,
            Icon(
                tree.Current ? CurrentIcon
                    : tree.Missing ? L.CircleAlert
                    : L.Share2,
                14,
                tree.Current ? "accent"
                    : tree.Missing ? "error"
                    : "muted"
            ),
            Box(
                "column grow treeDetails",
                T(name, "small branchName wrap" + (tree.Current ? " strong" : "")),
                T(detail, "tiny treeLocation " + (tree.Missing ? "error" : "muted"))
            ),
            tree.Locked ? Icon(L.Lock, 13, "muted treeLock") : null
        );
        BindLinkedRow(row, hint, Open, CopyPath, Menu, worktreeGroup);
        var block = Box("column branchBlock", Hint(hint, row), Box("branchStem treeStem" + (last ? " treeLast" : "")), Box("branchElbow treeStem"));
        block.Key = tree.Folder;
        return block;
    }

    void BindLinkedRow(Div row, string hint, Action open, Action copy, Action<MenuItems> menu, Ref<Element> anchor)
    {
        row.AriaLabel = hint;
        row.OnClick = e =>
        {
            e.StopPropagation();
            if (MenuVisible || e.Button != PointerButtons.Left)
                return;
            e.CurrentTarget?.Focus();
            if (e.ClickCount == 2)
                open();
        };
        BindLinkedKeys(row, anchor, copy);
        AttachActions(row, menu);
    }

    void BindLinkedKeys(Div row, Ref<Element> anchor, Action? copy = null)
    {
        var key = row.OnKeyDown;
        row.OnKeyDown = e =>
        {
            if (copy != null && e.HasPrimaryModifier && e.Key.Equals("C", StringComparison.OrdinalIgnoreCase))
            {
                e.PreventDefault();
                e.StopPropagation();
                copy();
            }
            else if (e.Key is "ArrowUp" or "ArrowDown" or "Home" or "End" && e.Modifiers == KeyModifiers.None && anchor.Current is { } group)
            {
                e.PreventDefault();
                e.StopPropagation();
                var rows = Root!.FocusManager.GetTabOrder(group).Where(x => x.HasClass("worktreeRow") || x.HasClass("moduleEntry")).ToArray();
                if (rows.Length > 0)
                    rows[ListPosition(e.Key, Array.IndexOf(rows, e.CurrentTarget), rows.Length)].Focus(new FocusOptions { Origin = FocusOrigin.Keyboard, FocusVisible = true });
            }
            else
                key?.Invoke(e);
        };
    }

    void ChangeWorktree(WorktreeInfo tree, string operation)
    {
        if (operation == "remove")
        {
            ConfirmRemoveWorktree(tree);
            return;
        }
        var (caption, hint) = operation switch
        {
            "prune" => (Strings.PruneStaleRecord, Strings.RemoveOnlyGitSWorktreeRecordKeep),
            "lock" => (Strings.LockWorktree, Strings.LockingPreventsPruningYouCanStillEdit),
            _ => (Strings.UnlockWorktree, Strings.UnlockToAllowRemovalOrPruning),
        };
        Show(
            caption,
            () => Box("form", T(WorktreeLabel(tree), "strong wrap"), T(tree.Folder, "small wrap"), T(hint, "small muted wrap")),
            operation == "prune" ? Strings.DeleteRecord : caption,
            () =>
                WithRefresh(async () =>
                {
                    await repo!.ManageWorktree(tree, operation, lifetime.Token);
                    if (operation == "prune")
                        ForgetWorktree(tree.Folder);
                }),
            destructive: operation == "prune"
        );
    }

    readonly HashSet<string> removingWorktrees = new(Projects.Paths);

    void ConfirmRemoveWorktree(WorktreeInfo tree) =>
        QueryRepository(async token =>
        {
            var source = repo!;
            var plan = await source.PrepareWorktreeRemoval(tree, token);
            token.ThrowIfCancellationRequested();
            var options = new WorktreeRemovalOptions();
            bool NeedsForceBranch() => options.DeleteLocal && plan.Local is { Unique: > 0 };
            WorktreeRemoteCheck? remoteCheck = null;
            var checking = false;
            bool Ready() => !checking && (plan.Changes == 0 || options.ForceChanges) && (!NeedsForceBranch() || options.ForceBranch);

            void CheckRemote(bool select)
            {
                checking = true;
                remoteCheck = null;
                Invalidate();
                // Dismiss and navigation cancel tab reads. Only the latest click may authorize deletion.
                RunTabRead(async ct =>
                {
                    var result = await source.CheckWorktreeRemote(plan, ct);
                    ct.ThrowIfCancellationRequested();
                    checking = false;
                    remoteCheck = result;
                    var approved = select && result.CanDelete;
                    options = options with { DeleteRemote = approved, ReviewedRemoteTip = approved ? result.Tip : null };
                    Invalidate();
                });
            }
            void ToggleRemote()
            {
                if (!checking && !options.DeleteRemote)
                {
                    CheckRemote(true);
                    return;
                }
                if (checking)
                    CancelTabNavigation();
                checking = false;
                remoteCheck = null;
                options = options with { DeleteRemote = false, ReviewedRemoteTip = null };
                Invalidate();
            }

            Node? Checks() =>
                plan.Local == null && plan.Changes == 0
                    ? null
                    : Box(
                        "column opChecks",
                        plan.Local == null
                            ? null
                            : Option(
                                "treeDeleteLocal",
                                Strings.AlsoDeleteLocalBranch + tree.Branch,
                                options.DeleteLocal,
                                () => Update(() => options = options with { DeleteLocal = !options.DeleteLocal, ForceBranch = false }),
                                true
                            ),
                        NeedsForceBranch()
                            ? Option(
                                "treeForceBranch",
                                Strings.ForceDeleteUnmergedLocalBranch,
                                options.ForceBranch,
                                () => Update(() => options = options with { ForceBranch = !options.ForceBranch }),
                                true,
                                Strings.CommitsMissingFromCurrentBranch(plan.Local!.Unique)
                            )
                            : null,
                        plan.Remote == null ? null : RemoteRemovalOption(plan.Remote, options.DeleteRemote, checking, remoteCheck, ToggleRemote, () => CheckRemote(false)),
                        plan.Changes == 0
                            ? null
                            : Option(
                                "treeForceChanges",
                                Strings.ForceRemovalOfUncommittedChanges,
                                options.ForceChanges,
                                () => Update(() => options = options with { ForceChanges = !options.ForceChanges }),
                                true,
                                Strings.ItemsUntrackedFilesWillAlsoBeDeleted(plan.Changes)
                            )
                    );
            Show(
                Strings.RemoveWorktree,
                () =>
                    Box(
                        "form opForm",
                        Box("column opFields", T(WorktreeLabel(tree), "strong wrap"), T(tree.Folder, "small muted wrap")),
                        T(Strings.PermanentlyDeleteTheEntireWorktreeFolderAnd, "small error wrap"),
                        Checks()
                    ),
                Strings.RemoveWorktree,
                () => ChangeRepository(Strings.RemoveWorktree, async () =>
                    {
                        if (Transferring(tree.Folder))
                            throw new InvalidOperationException(Strings.WorktreeBusyTryAgainLater);
                        removingWorktrees.Add(tree.Folder);
                        try
                        {
                            EvictSnapshot(tree.Folder);
                            var result = await source.RemoveWorktree(plan, options, lifetime.Token);
                            if (result.LocalDeleted && prefs.PinnedBranches.TryGetValue(source.Root, out var pinned))
                                pinned.Remove(tree.Branch);
                            ForgetWorktree(tree.Folder);
                            if (result.Error != null)
                                throw new InvalidOperationException(result.Error);
                        }
                        finally
                        {
                            removingWorktrees.Remove(tree.Folder);
                        }
                    }),
                Ready,
                kind: DialogKind.Operation,
                destructive: true
            );
        });

    static Node RemoteRemovalOption(RemoteRef branch, bool selected, bool checking, WorktreeRemoteCheck? check, Action toggle, Action retry)
    {
        var label = Strings.AlsoDeleteRemoteBranch + branch.FullName;
        if (check == null)
            return Option("treeDeleteRemote", label, checking, toggle, true, checking ? Strings.CheckingRemote : Strings.SelectToCheckRemoteStatus);
        if (check.CanDelete)
        {
            var note = check.State == WorktreeRemoteState.InSync ? Strings.RemoteMatchesLocalBranch : Strings.AllRemoteCommitsArePresentLocally;
            return Option("treeDeleteRemote", label, selected, toggle, true, note, "tiny accent");
        }

        var disabled = Box("line opOption treeDeleteRemote unavailable", Icon(L.Square, 16, "muted"), T(label, "small muted grow wrap"));
        disabled.AriaDisabled = true;
        disabled.TabIndex = -1;
        var (icon, color, text) = check.State switch
        {
            WorktreeRemoteState.RemoteAhead => (L.TriangleAlert, "scopeWarning", Strings.RemoteCommitsMissingLocallySyncFirst(check.RemoteOnly)),
            WorktreeRemoteState.Missing => (L.CircleX, "error", Strings.RemoteBranchDoesNotExistNoDeletion),
            _ => (L.TriangleAlert, "scopeWarning", Strings.RemoteStatusUnknownRemoteBranchKept),
        };
        return Box(
            "column",
            disabled,
            Box("line treeRemoteStatus", Icon(icon, 14, color), T(text, "small grow wrap " + color), Btn(Strings.ChangesRetry, retry, L.RefreshCw, "flat treeRemoteRetry"))
        );
    }

    void ForgetWorktree(string folder)
    {
        projects.Forget(folder);
        pinnedTabs.Remove(folder);
        tabs.RemoveAll(path => Projects.Paths.Equals(path, folder));
        if (explorers.Remove(folder, out var explorer))
            explorer.Release();
        summaries.Remove(folder);
        EvictSnapshot(folder);
        trails.Remove(folder);
        Save();
        Invalidate();
    }
}
