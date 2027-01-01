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
            group.Children.Add(data!.Worktrees.Length == 0 ? T("无法读取工作树，按 F5 重试", "tiny muted navHint") : T("暂无附加工作树", "tiny muted navHint emptyTrees"));
        for (var i = 0; i < trees.Length; i++)
            group.Children.Add(WorktreeRow(trees[i], i == trees.Length - 1));
        return group;
    }

    static string WorktreeLabel(WorktreeInfo tree) =>
        tree.Bare ? "裸仓库"
        : tree.Branch.Length > 0 ? tree.Branch
        : tree.Head.Length >= 8 ? "分离 HEAD · " + tree.Head[..8]
        : "分离 HEAD";

    void OpenWorktree(string folder)
    {
        folder = Path.GetFullPath(folder);
        var tree = data!.Worktrees.FirstOrDefault(t => Projects.Paths.Equals(t.Folder, folder));
        if (tree?.Current == true)
            return;
        if (tree is { Missing: true } or { Bare: true })
        {
            Notify(ToastKind.Warning, tree.Missing ? "工作树目录不可用，请检查路径或按 F5 刷新。" : "裸仓库没有可打开的工作目录。");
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
            tree.Missing ? "目录不可用 · " + folder
            : tree.Current ? "当前 · " + folder
            : FitLabel(tree.Folder, width, prefs.Fonts.UiSize - 2, path: true);
        var hint = label + (tree.Current ? " · 当前" : "") + "\n" + tree.Folder;
        if (tree.Head.Length > 0)
            hint += "\nHEAD  " + tree.Head;
        if (tree.Locked)
            hint += "\n已锁定" + (tree.LockReason.Length > 0 ? " · " + tree.LockReason : "");
        if (tree.Missing)
            hint += "\n目录不可用";
        hint += !tree.Current && !tree.Missing && !tree.Bare ? "\n双击打开 · 右键管理" : "\n右键查看操作";

        void Open() => OpenWorktree(tree.Folder);
        void CopyPath() => RunReadOnly("复制工作树路径", () => CopyToClipboard(tree.Folder));
        void Menu(MenuItems items)
        {
            if (tree.Current && data!.Worktrees.FirstOrDefault(t => t.Main && !t.Missing && !t.Bare) is { } main)
                items.Add("openMainTree", L.FolderOpen, "返回主仓库", () => OpenWorktree(main.Folder));
            if (!tree.Current && !tree.Bare)
                items.Add("openTree", L.FolderOpen, tabs.Contains(tree.Folder, Projects.Paths) ? "切换到工作树" : "在新标签页打开", Open, "双击", !tree.Missing);
            items.Add("treeFolder", L.Folder, "在文件资源管理器中打开", () => OpenRepoFolder(tree.Folder), enabled: !tree.Missing);
            items.Add("copyTreePath", L.Copy, "复制工作树路径", CopyPath, "Ctrl+C");
            if (tree.Missing && !tree.Prunable)
                return;
            items.Divider();
            if (!tree.Missing)
                items.Add("lockTree", tree.Locked ? L.LockOpen : L.Lock, tree.Locked ? "解锁工作树" : "锁定工作树", () => ChangeWorktree(tree, tree.Locked ? "unlock" : "lock"));
            if (!tree.Current)
                items.Add("delete", L.Trash2, tree.Missing ? "清理失效记录" : "删除工作树", () => ChangeWorktree(tree, tree.Missing ? "prune" : "remove"), enabled: !tree.Locked);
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
            "prune" => ("清理失效记录", "只移除此工作树的 Git 记录，保留分支。如果目录已移动或设备暂时断开，请先取消并检查路径。"),
            "lock" => ("锁定工作树", "锁定可防止 Git 清理此工作树，仍然可以编辑和提交。"),
            _ => ("解锁工作树", "解锁后可以移除或清理此工作树。"),
        };
        Show(
            caption,
            () => Box("form", T(WorktreeLabel(tree), "strong wrap"), T(tree.Folder, "small wrap"), T(hint, "small muted wrap")),
            operation == "prune" ? "删除记录" : caption,
            () =>
                WithRefresh(async () =>
                {
                    await repo!.ManageWorktree(tree, operation, lifetime.Token);
                    if (operation == "prune")
                        ForgetWorktree(tree.Folder);
                })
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
                                "同时删除本地分支 " + tree.Branch,
                                options.DeleteLocal,
                                () => Update(() => options = options with { DeleteLocal = !options.DeleteLocal, ForceBranch = false }),
                                true
                            ),
                        NeedsForceBranch()
                            ? Option(
                                "treeForceBranch",
                                "强制删除未合并的本地分支",
                                options.ForceBranch,
                                () => Update(() => options = options with { ForceBranch = !options.ForceBranch }),
                                true,
                                $"当前分支未包含其中的 {plan.Local!.Unique} 个提交"
                            )
                            : null,
                        plan.Remote == null ? null : RemoteRemovalOption(plan.Remote, options.DeleteRemote, checking, remoteCheck, ToggleRemote, () => CheckRemote(false)),
                        plan.Changes == 0
                            ? null
                            : Option(
                                "treeForceChanges",
                                "强制删除未提交的更改",
                                options.ForceChanges,
                                () => Update(() => options = options with { ForceChanges = !options.ForceChanges }),
                                true,
                                $"共 {plan.Changes} 项，未跟踪文件也会删除"
                            )
                    );
            Show(
                "删除工作树",
                () =>
                    Box(
                        "form opForm",
                        Box("column opFields", T(WorktreeLabel(tree), "strong wrap"), T(tree.Folder, "small muted wrap")),
                        T("将永久删除整个工作树目录及其所有文件，包括被 Git 忽略的文件。", "small error wrap"),
                        Checks()
                    ),
                "删除工作树",
                () => ChangeRepository("删除工作树", async () =>
                    {
                        if (Transferring(tree.Folder))
                            throw new InvalidOperationException("此工作树正在执行任务，请稍后再试。");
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
                Ready
            );
        });

    static Node RemoteRemovalOption(RemoteRef branch, bool selected, bool checking, WorktreeRemoteCheck? check, Action toggle, Action retry)
    {
        var label = "同时删除远程分支 " + branch.FullName;
        if (check == null)
            return Option("treeDeleteRemote", label, checking, toggle, true, checking ? "正在检查远程分支…" : "勾选后检查远程状态");
        if (check.CanDelete)
        {
            var note = check.State == WorktreeRemoteState.InSync ? "远程分支与本地分支一致" : "本地已包含远程全部提交";
            return Option("treeDeleteRemote", label, selected, toggle, true, note, "tiny accent");
        }

        var disabled = Box("line opOption treeDeleteRemote unavailable", Icon(L.Square, 16, "muted"), T(label, "small muted grow wrap"));
        disabled.AriaDisabled = true;
        disabled.TabIndex = -1;
        var (icon, color, text) = check.State switch
        {
            WorktreeRemoteState.RemoteAhead => (L.TriangleAlert, "scopeWarning", $"远程有 {check.RemoteOnly} 个提交尚未合入本地分支，请先同步。"),
            WorktreeRemoteState.Missing => (L.CircleX, "error", "远程分支不存在，无需删除。"),
            _ => (L.TriangleAlert, "scopeWarning", "无法确认远程状态，已保留远程分支。"),
        };
        return Box(
            "column",
            disabled,
            Box("line treeRemoteStatus", Icon(icon, 14, color), T(text, "small grow wrap " + color), Btn("重新检查", retry, L.RefreshCw, "flat treeRemoteRetry"))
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
