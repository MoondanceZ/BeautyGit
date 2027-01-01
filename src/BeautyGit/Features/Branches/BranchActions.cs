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

    static string CheckoutStashHint => Strings.AutoStashTrackedChangesAndRestoreThem;
    static string CheckoutKeepHint => Strings.KeepChangesStopIfCheckoutWouldOverwrite;

    Node SwitchAfterOption(bool checkout, Action<bool> set) =>
        Option(
            "switchAfter",
            Strings.SwitchToTheNewBranch,
            checkout,
            () =>
                Update(() =>
                {
                    var next = !checkout;
                    set(next);
                    accept = next ? Strings.CreateAndSwitch : Strings.Create;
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
            Strings.SwitchBranch,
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
            Update(() => error = Strings.FinishOrAbortTheCurrentOperationIn);
            return;
        }
        if (dialog != null)
            Dismiss();
        var stash = prefs.Sync.AutoStashBranches;
        Task Switch() => ApplyCheckout(source => source.Execute("switch", name, lifetime.Token), stash, name);
        QueryRepository(async ct =>
        {
            if (data!.Merging || data.Changes.Any(c => c.Conflict))
                throw new InvalidOperationException(Strings.FinishOrAbortTheMergeFirst);
            var changed = await repo!.HasLocalChanges();
            ct.ThrowIfCancellationRequested();
            if (changed)
            {
                await Refresh(ct);
                ct.ThrowIfCancellationRequested();
                Show(
                    Strings.SwitchBranch,
                    () =>
                        Box(
                            "form",
                            T(data.Branch + "  →  " + name, "strong wrap"),
                            Option(
                                "checkoutStash",
                                Strings.AutoStashAndRestoreTrackedChanges,
                                stash,
                                () => Update(() => stash = !stash),
                                note: stash ? Strings.UntrackedFilesStayIntactTheStashIs : CheckoutKeepHint
                            )
                        ),
                    Strings.Switch,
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
                    Box(
                        "line",
                        Icon(Graphic("branch"), 15, "muted"),
                        T(action == "rename" ? Strings.OldBranch : Strings.StartPoint, "muted small"),
                        T(branch, "medium small grow wrap")
                    ),
                    Field(
                        action == "tag" ? Strings.TagName : Strings.NewBranch,
                        Txt(action == "tag" ? Strings.EGV100 : Strings.EGFeatureSearch, value, s => Update(() => value = s), "branchName", submit: true)
                    )
                ),
            action == "rename" ? Strings.Rename : Strings.Create,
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
            Item("switch", L.FolderOpen, Strings.OpenWorktree + branch, () => OpenWorktree(local.Worktree), Strings.DoubleClick);
            Divider();
        }
        else if (!current && ready)
        {
            Item("switch", L.Check, Strings.CheckOut + branch, () => SwitchBranch(branch), Strings.DoubleClick);
            Item("worktree", L.FolderPlus, Strings.BranchActionsCheckOut + branch + Strings.InANewWorktree, () => CreateWorktreeDialog(local: branch));
            Divider();
        }
        if (ready && !checkedOut)
        {
            if (tracking)
                Item(
                    "ff",
                    L.ChevronsRight,
                    Strings.FastForwardTo + upstream,
                    () =>
                        Show(
                            Strings.FastForward,
                            () => T(Strings.BranchActionsFastForwardTo(branch, upstream), "wrap"),
                            Strings.FastForward,
                            () => ApplyIntegration(() => repo!.FastForward(branch, local, prefs.Sync.AutoStashBranches))
                        ),
                    enabled: local.CanFastForward
                );
            if (current && (tracking || s.Remotes.Length > 0))
                Item("pull", L.Download, tracking ? Strings.Pull + upstream : Strings.PullInto + branch, () => PullDialog());
            if (!current && local.TracksRemote)
                Item("fetch", L.Download, Strings.FetchInto(upstream, branch), () =>
                    NetworkOperation(Strings.FetchBranch, Strings.FetchFromAndFastForwardLocalBranch(upstream, branch), (source, ct) => source.FetchInto(branch, local, ct))
                );
            if (s.Remotes.Length > 0)
                Item("push", L.Upload, Strings.Push + branch, () => PushSelected(branch, local));
            if (tracking || s.Remotes.Length > 0)
                Divider();
        }
        if (canIntegrate && !current)
        {
            Item("merge", MergeIcon, Strings.MergeInto(branch, s.Branch), () => PreviewMerge(branch));
            Item("rebase", RebaseIcon, Strings.RebaseOnto(s.Branch, branch), () => PreviewRebase(branch, false));
            Divider();
            Item("interactive", L.ArrowUpDown, Strings.InteractivelyRebaseOnto(s.Branch, branch), () => PreviewRebase(branch, true));
            Divider();
        }
        else if (current && canIntegrate && s.Branches.Length > 1)
        {
            Item("rebase", RebaseIcon, Strings.RebaseOntoAnotherBranch, ChooseRebaseTarget);
            Divider();
        }
        if (!current && s.Head != null)
            Item("compare", SwitchIcon, Strings.CompareWithHEAD, () => CompareBranch(branch, "HEAD", s.Branch));
        if (tracking)
            Item("compareUpstream", SwitchIcon, Strings.CompareWithTarget(upstream), () => CompareBranch(branch, local.Upstream, upstream));
        Item("compareRef", SplitIcon, Strings.CompareWithBranchOrTag, () => ChooseReference(branch, false));
        Divider();
        Item("pin", L.Pin, (Pinned(branch) ? Strings.Unpin : Strings.Pin) + branch, () => PinBranch(branch));
        if (ready)
        {
            Item("describe", L.SquarePen, Strings.EditBranchDescription(branch), () => DescribeBranch(branch));
            Item("rename", L.Pencil, Strings.BranchActionsRename + branch, () => EditBranch(branch, "rename", Strings.RenameBranch), "F2", !checkedOut);
            if (!current)
                Item("delete", L.Trash2, Strings.BranchActionsDelete + branch, () => ConfirmDeleteLocal(branch), "Delete", !checkedOut);
            Divider();
            Item("new", Graphic("branch"), Strings.BranchActionsNewBranch, () => EditBranch(branch, "new", Strings.BranchActionsNewBranch));
            Item("tag", L.Tag, Strings.NewTag, () => CreateTagDialog(Repository.BranchReference(branch, false), branch, Graphic("branch")));
            Divider();
            if (s.Remotes.Length > 0)
                Item("track", L.Globe, tracking ? Strings.ChangeUpstream : Strings.SetUpstream, () => ChooseReference(branch, true));
            if (tracking)
                Item("untrack", L.Cloud, Strings.StopTracking + upstream, () =>
                    BranchOperation(Strings.BranchActionsStopTracking, Strings.StopTrackingOnTheRemoteBranchWill(branch, upstream), () => repo!.Track(branch, null))
                );
        }
        Item("archive", L.Archive, Strings.Archive, () => ExportBranch(branch));
        Divider();
        Item("locate", LocateIcon, Strings.LocateCommit, () => NavigateBranch(branch));
        Item("copy", L.Copy, Strings.CopyBranchName, () => CopyBranch(branch), "Ctrl+C");
    }
}
