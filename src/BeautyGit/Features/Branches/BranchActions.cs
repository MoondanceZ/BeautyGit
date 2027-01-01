namespace BeautyGit;

public sealed partial class MainPage
{
    static SvgDocument BranchIcon(string path) =>
        SvgDocument.Parse(
            $"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" stroke="currentColor" fill="none" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="{path}"/></svg>
            """
        );

    static readonly SvgDocument SwitchIcon = BranchIcon("M3 7h17l-4-4m5 14H4l4 4");
    static readonly SvgDocument LocateIcon = SvgDocument.Parse(
        """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round">
            <circle cx="12" cy="12" r="8"/><path d="M12 1v4m0 14v4M1 12h4m14 0h4"/>
            <circle cx="12" cy="12" r="2.6" fill="currentColor" stroke="none"/>
        </svg>
        """
    );
    static readonly SvgDocument MergeIcon = BranchIcon(
        "M6 8v8M6 8a7 7 0 0 0 7 7h2M9 5a3 3 0 1 1-6 0 3 3 0 1 1 6 0M9 19a3 3 0 1 1-6 0 3 3 0 1 1 6 0M21 15a3 3 0 1 1-6 0 3 3 0 1 1 6 0"
    );

    CancellationTokenSource? branchLookup;

    sealed record BranchTarget(string Name, RemoteRef? Remote = null, bool IsRoot = false);

    BranchTarget? menuTarget;
    string? menuBranch => menuTarget?.Name;
    Point menuPoint;

    // A second click must be able to interrupt a slow history lookup immediately.
    async void NavigateBranch(string name, bool remote = false)
    {
        if (busy != "")
            return;
        branchLookup?.Cancel();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        branchLookup = source;
        error = null;
        notice = "";
        try
        {
            await LocateBranch(name, source.Token, remote);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!source.IsCancellationRequested)
                error = ex.Message;
        }
        finally
        {
            if (branchLookup == source)
                branchLookup = null;
            if (IsMounted)
                Invalidate();
        }
    }

    static readonly SvgDocument CurrentIcon = SvgDocument.Parse(
        """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16"><circle cx="8" cy="8" r="7" fill="currentColor"/><path d="m4.6 8 2.2 2.2 4.6-4.6" fill="none" stroke="white" stroke-linecap="round" stroke-linejoin="round" stroke-width="1.6"/></svg>
        """
    );

    Div BranchRow(BranchNode branch, bool pinned, RemoteRef? remote, int width, Node? marker)
    {
        var target = new BranchTarget(remote?.FullName ?? branch.Path, remote);
        var name = target.Name;
        var current = remote == null && data!.Branch == name;
        var reference = Repository.BranchReference(name, remote != null);
        var focus = menuTarget == target || menuTarget == null && locatedReference == reference && page == "history";
        var hue = branchHues.GetValueOrDefault(reference, 3);
        var symbol = Box("line localIcon", Icon(current ? CurrentIcon : Graphic("branch"), 15));
        symbol.Style = "color:" + (current ? "var(--accent)" : palette.LineColor(hue)) + ";";
        void Locate() => NavigateBranch(name, remote != null);
        var caption = BranchLabel(branch.Name, width - (pinned ? 18 : 0), prefs.Fonts.UiSize - 1, current ? 600 : 400, true);
        var row = Hit(
            "branchRow " + (remote == null ? "localBranch" : "remoteBranch") + (focus ? " branchFocus" : ""),
            Locate,
            symbol,
            T(caption, "small branchName grow wrap" + (current ? " strong" : "")),
            marker,
            pinned ? Icon(L.Pin, 12, "muted") : null
        );
        row.Key = reference;
        row.OnClick = e =>
        {
            e.StopPropagation();
            if (MenuVisible || e.Button is PointerButtons.Right or PointerButtons.Middle)
                return;
            // The native click count also works through AwAUI's tooltip host.
            if (e.ClickCount == 2 && !current)
            {
                if (remote != null)
                    CheckoutRemote(remote);
                else
                    SwitchBranch(name);
            }
            else if (e.ClickCount <= 1)
                Locate();
        };
        AttachBranchMenu(row, target);
        return row;
    }

    void AttachBranchMenu(Div row, BranchTarget target)
    {
        var keyDown = row.OnKeyDown;
        void OpenMenu(Point p)
        {
            if (busy != "")
                return;
            branchLookup?.Cancel();
            StartMenu(p);
            menuTarget = target;
            Invalidate();
        }
        row.OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Right)
                return;
            e.PreventDefault();
            e.StopPropagation();
            e.CurrentTarget?.Focus();
            OpenMenu(e.Position);
        };
        row.OnKeyDown = e =>
        {
            if (e.Key is "ContextMenu" || e.Key == "F10" && e.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                e.StopPropagation();
                e.PreventDefault();
                OpenMenu(e.CurrentTarget!.BoundingRect.Center);
            }
            else if (e.Key is "Enter" or " ")
                keyDown?.Invoke(e);
            else
                BranchShortcut(e, target);
        };
    }

    const string CheckoutStashHint = "自动储藏已跟踪文件的修改，切换后恢复。恢复遇到冲突时会保留储藏。";
    const string CheckoutKeepHint = "保留修改，有覆盖风险时停止切换。";

    Node SwitchAfterOption(bool checkout, Action<bool> set) =>
        Option(
            "switchAfter",
            "创建后切换到新分支",
            checkout,
            () =>
                Update(() =>
                {
                    var next = !checkout;
                    set(next);
                    accept = next ? "创建并切换" : "创建";
                }),
            note: data!.Changes.Length == 0 ? null
                : prefs.Sync.AutoStashBranches ? CheckoutStashHint
                : CheckoutKeepHint
        );

    Task ApplyCheckout(Func<Repository, Task> checkout, bool stash, string? reveal = null)
    {
        var source = repo!;
        var state = data!;
        Task RunCheckout() => checkout(source);
        return ChangeRepository(
            "切换分支",
            () => stash ? source.CheckoutWithStash(state, RunCheckout, lifetime.Token) : RunCheckout(),
            async ct =>
            {
                if (reveal == null)
                    return;
                RevealBranch(reveal);
                if (data!.Branch == reveal && page == "history")
                    await LocateBranch(reveal, ct);
            }
        );
    }

    void SwitchBranch(string name)
    {
        if (busy != "" || name == data!.Branch)
            return;
        if (data.LocalRefs.GetValueOrDefault(name)?.Worktree is { Length: > 0 } folder)
        {
            OpenWorktree(folder);
            return;
        }
        if (data.Rebase != null)
            return;
        if (data.Pending != null)
        {
            Update(() => error = "请先在工作区完成或中止当前操作。");
            return;
        }
        if (dialog != null)
            Dismiss();
        var stash = prefs.Sync.AutoStashBranches;
        Task Switch() => ApplyCheckout(source => source.Execute("switch", name, lifetime.Token), stash, name);
        QueryRepository(async ct =>
        {
            if (data!.Merging || data.Changes.Any(c => c.Conflict))
                throw new InvalidOperationException("请先完成或中止当前合并。");
            var changed = await repo!.HasLocalChanges();
            ct.ThrowIfCancellationRequested();
            if (changed)
            {
                await Refresh(ct);
                ct.ThrowIfCancellationRequested();
                Show(
                    "切换分支",
                    () =>
                        Box(
                            "form",
                            T(data.Branch + "  →  " + name, "strong wrap"),
                            Option(
                                "checkoutStash",
                                "自动储藏并恢复已跟踪文件的修改",
                                stash,
                                () => Update(() => stash = !stash),
                                note: stash ? "未跟踪文件不变，遇到冲突会保留储藏。" : CheckoutKeepHint
                            )
                        ),
                    "切换",
                    Switch
                );
            }
            else
                await Switch();
        });
    }

    void EditBranch(string branch, string action, string label, bool remote = false)
    {
        var value = action == "rename" ? branch : "";
        Show(
            label,
            () =>
                Box(
                    "form",
                    Box("line", Icon(Graphic("branch"), 15, "muted"), T(action == "rename" ? "原分支名" : "起始分支", "muted small"), T(branch, "medium small grow wrap")),
                    Field(
                        action == "tag" ? "标签名" : "新分支名",
                        Txt(action == "tag" ? "例如 v1.0.0" : "例如 feature/search", value, s => Update(() => value = s), "branchName", submit: true)
                    )
                ),
            action == "rename" ? "重命名" : "创建",
            () =>
            {
                var source = repo!;
                return ChangeRepository(
                    label,
                    async () =>
                    {
                        await source.EditBranch(action, branch, value, remote);
                        if (action == "rename" && prefs.PinnedBranches.TryGetValue(source.Root, out var pinned) && pinned.Remove(branch))
                        {
                            pinned.Add(value.Trim());
                            Save();
                        }
                    },
                    ct =>
                    {
                        if (action == "rename" || action == "new")
                            RevealBranch(value.Trim());
                        return Task.CompletedTask;
                    }
                );
            },
            () => !string.IsNullOrWhiteSpace(value) && (action != "rename" || value.Trim() != branch)
        );
    }

    void LocalBranchMenu(string branch, MenuItem Item, Action Divider)
    {
        var s = data!;
        var local = s.LocalRefs[branch];
        var current = branch == s.Branch;
        var checkedOut = !current && local.Worktree.Length > 0;
        var ready = s.Rebase == null && s.Pending == null;
        var canIntegrate = ready && !s.Merging && s.Head != null && s.Branches.Contains(s.Branch);
        var tracking = local.Upstream.Length > 0;
        var upstream = local.TrackingName;
        if (checkedOut)
        {
            Item("switch", L.FolderOpen, "打开工作树 " + branch, () => OpenWorktree(local.Worktree), "双击");
            Divider();
        }
        else if (!current && ready)
        {
            Item("switch", L.Check, "检出 (checkout)  " + branch, () => SwitchBranch(branch), "双击");
            Item("worktree", L.FolderPlus, "检出 " + branch + " 为新工作树", () => CreateWorktreeDialog(local: branch));
            Divider();
        }
        if (ready && !checkedOut)
        {
            if (tracking)
                Item(
                    "ff",
                    L.ChevronsRight,
                    "快进 (fast-forward) 到 " + upstream,
                    () =>
                        Show(
                            "快进",
                            () => T($"将 {branch} 快进到 {upstream}。", "wrap"),
                            "快进",
                            () => ApplyIntegration(() => repo!.FastForward(branch, local, prefs.Sync.AutoStashBranches))
                        ),
                    enabled: local.CanFastForward
                );
            if (current && (tracking || s.Remotes.Length > 0))
                Item("pull", L.Download, tracking ? "拉取 (pull)  " + upstream : "拉取 (pull) 到 " + branch, () => PullDialog());
            if (!current && local.TracksRemote)
                Item("fetch", L.Download, $"获取 (fetch)  {upstream} 至 {branch}", () =>
                    NetworkOperation("获取分支", $"从 {upstream} 获取更新并快进本地分支 {branch}，不切换工作区。", (source, ct) => source.FetchInto(branch, local, ct))
                );
            if (s.Remotes.Length > 0)
                Item("push", L.Upload, "推送 (push)  " + branch, () => PushSelected(branch, local));
            if (tracking || s.Remotes.Length > 0)
                Divider();
        }
        if (canIntegrate && !current)
        {
            Item("merge", MergeIcon, $"合并 (merge)  {branch} 至 {s.Branch}", () => PreviewMerge(branch));
            Item("rebase", RebaseIcon, $"变基 (rebase)  {s.Branch} 至 {branch}", () => PreviewRebase(branch, false));
            Divider();
            Item("interactive", L.ArrowUpDown, $"交互式变基  {s.Branch} 至 {branch}", () => PreviewRebase(branch, true));
            Divider();
        }
        else if (current && canIntegrate && s.Branches.Length > 1)
        {
            Item("rebase", RebaseIcon, "变基 (rebase) 到其他分支", ChooseRebaseTarget);
            Divider();
        }
        if (!current && s.Head != null)
            Item("compare", SwitchIcon, "与当前 HEAD 比较", () => CompareBranch(branch, "HEAD", s.Branch));
        if (tracking)
            Item("compareUpstream", SwitchIcon, "与 " + upstream + " 比较", () => CompareBranch(branch, local.Upstream, upstream));
        Item("compareRef", SplitIcon, "与其他分支或标签比较", () => ChooseReference(branch, false));
        Divider();
        Item("pin", L.Pin, (Pinned(branch) ? "取消置顶 " : "置顶 ") + branch, () => PinBranch(branch));
        if (ready)
        {
            Item("describe", L.SquarePen, "编辑 " + branch + " 的描述", () => DescribeBranch(branch));
            Item("rename", L.Pencil, "重命名 " + branch, () => EditBranch(branch, "rename", "重命名分支"), "F2", !checkedOut);
            if (!current)
                Item("delete", L.Trash2, "删除 " + branch, () => ConfirmDeleteLocal(branch), "Delete", !checkedOut);
            Divider();
            Item("new", Graphic("branch"), "新建分支", () => EditBranch(branch, "new", "新建分支"));
            Item("tag", L.Tag, "新建标签", () => CreateTagDialog(Repository.BranchReference(branch, false), branch, Graphic("branch")));
            Divider();
            if (s.Remotes.Length > 0)
                Item("track", L.Globe, tracking ? "切换上游分支" : "设置上游分支", () => ChooseReference(branch, true));
            if (tracking)
                Item("untrack", L.Cloud, "取消跟踪 " + upstream, () =>
                    BranchOperation("取消跟踪", $"取消 {branch} 对 {upstream} 的跟踪。远程分支会保留。", () => repo!.Track(branch, null))
                );
        }
        Item("archive", L.Archive, "存档 (archive)", () => ExportBranch(branch));
        Divider();
        Item("locate", LocateIcon, "定位到提交", () => NavigateBranch(branch));
        Item("copy", L.Copy, "复制分支名", () => CopyBranch(branch), "Ctrl+C");
    }
}
