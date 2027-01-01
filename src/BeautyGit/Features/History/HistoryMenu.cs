namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument PickCommitIcon = BranchIcon("M2 12h5m10 0h5M17 12a5 5 0 1 1-10 0 5 5 0 0 1 10 0");
    static readonly SvgDocument DetachIcon = BranchIcon("M3 8V4h4m10 0h4v4m0 8v4h-4M7 20H3v-4m12-4a3 3 0 1 1-6 0 3 3 0 1 1 6 0M3 12h5m8 0h5");
    static readonly SvgDocument HashIcon = BranchIcon("M10 3 6 21M18 3l-4 18M4 9h17M3 15h17");
    RemoteRef? pushThrough;
    static readonly SvgDocument NewBranchIcon = BranchIcon("M6 8v8m0-1c0-6 9-1 11-7M9 5a3 3 0 1 1-6 0 3 3 0 1 1 6 0M9 19a3 3 0 1 1-6 0 3 3 0 1 1 6 0M14 5h7m-3.5-3.5v7");

    void AttachHistoryMenu(Div row, Revision revision)
    {
        row.AriaLabel = revision.Id;
        void Open(Element source, float x) => OpenHistoryMenu(revision, new Point(x, source.BoundingRect.Bottom + 4));
        var key = row.OnKeyDown;
        row.OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Right || MenuVisible || dialog != null)
                return;
            e.PreventDefault();
            e.StopPropagation();
            e.CurrentTarget?.Focus();
            Open(e.CurrentTarget!, e.Position.X);
        };
        row.OnKeyDown = e =>
        {
            if (dialog != null || MenuVisible || busy != "")
                return;
            if (ListKey(e, out var all))
                MoveCommit(e, revision, all);
            else if (e.Key == "ContextMenu" || e.Key == "F10" && e.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                e.PreventDefault();
                e.StopPropagation();
                Open(e.CurrentTarget!, e.CurrentTarget!.BoundingRect.Center.X);
            }
            else if (e.Key is "Enter" or " ")
            {
                e.PreventDefault();
                e.StopPropagation();
                PickCommit(revision.Id, e.Modifiers);
            }
            else if (selectedCommits.Count >= 2 && e.HasPrimaryModifier && e.Key.ToUpperInvariant() == "C")
            {
                e.PreventDefault();
                e.StopPropagation();
                CopySelection();
            }
            else if (!HistoryShortcut(e, new(revision, data!.Branch, data.Head)))
                key?.Invoke(e);
        };
    }

    bool HistoryShortcut(KeyEvent e, HistoryTarget target)
    {
        if (!e.HasPrimaryModifier)
            return false;
        var shift = e.Modifiers.HasFlag(KeyModifiers.Shift);
        var key = e.Key.ToUpperInvariant();
        if (shift ? key is not ("B" or "T") : key != "C")
            return false;
        e.PreventDefault();
        e.StopPropagation();
        if (MenuVisible)
            CloseBranchMenu();
        if (!shift)
            CopyRevision(target.Commit, "sha");
        else if (data is { Rebase: null, Pending: null })
            NewAt(target, key == "T");
        return true;
    }

    async void OpenHistoryMenu(Revision revision, Point point)
    {
        if (busy != "" || dialog != null)
            return;
        if (selectedCommits.Contains(revision.Id))
        {
            OpenActions(point, SelectionMenu);
            return;
        }
        branchLookup?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        branchLookup = request;
        error = null;
        notice = "";
        var s = data!;
        try
        {
            var ancestor = s.Head != null && (revision.Id == s.Head || await repo!.IsAncestor(revision.Id, s.Head, request.Token));
            RemoteRef? upstream = null;
            if (
                ancestor
                && revision.Id != s.Head
                && s.Ahead > 0
                && s.LocalRefs.TryGetValue(s.Branch, out var local)
                && local.TracksRemote
                && s.RemoteByName(local.TrackingName) is { } tracked
                && tracked.Tip != revision.Id
                && await repo!.IsAncestor(tracked.Tip, revision.Id, request.Token)
            )
                upstream = tracked;
            if (request.IsCancellationRequested || data != s || home || page != "history" || dialog != null)
                return;
            var index = Array.FindIndex(HistoryRows, r => r.Id == revision.Id);
            if (index < 0)
                return;
            StartMenu(point);
            commitMenu = new(revision, s.Branch, s.Head);
            inCurrent = ancestor;
            pushThrough = upstream;
            if (selected != index || details == null && singleRequest == null)
            {
                ClearInspector();
                selected = index;
                locatedBranch = null;
                locatedTag = null;
                ReadSingle(revision.Id);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
                error = ex.Message;
        }
        finally
        {
            if (branchLookup == request)
                branchLookup = null;
            if (IsMounted)
                Invalidate();
        }
    }

    void HistoryBranchMenu(BranchTarget branch, MenuItem add, Action divider)
    {
        // Keep the sidebar's Git operations and availability checks. The parent menu
        // already offers the commit actions, and the flyout title identifies the ref.
        var commands = new MenuItems();
        FillBranchMenu(branch, commands.Add, commands.Divider);
        void Include(string key, string? caption = null)
        {
            if (commands.All.Find(entry => entry?.Key == key) is not { Invoke: { } invoke } item)
                return;
            if (key == "delete")
                divider();
            add(key, item.Icon, caption ?? item.Label, invoke, key == "switch" ? null : item.Shortcut, item.Enabled);
        }

        var s = data!;
        var name = branch.Name;
        if (branch.Remote is { } remote)
            Include("switch", remote.TrackedLocal(s) == null ? Strings.HistoryMenuCheckOutAndTrack : null);
        else
            Include("switch", s.LocalRefs[name].Worktree.Length == 0 ? Strings.HistoryMenuCheckOutBranch : Strings.OpenWorktree.TrimEnd());
        Include("worktree", Strings.HistoryMenuCheckOutWorktree);
        Include("ff");
        Include("fetch", Strings.FetchBranch);
        Include("pull", branch.Remote == null ? Strings.PullBranch : Strings.HistoryMenuPullInto(s.Branch));
        Include("push", Strings.PushBranch);
        Include("track");
        Include("untrack");
        if (branch.Remote == null && name == s.Branch)
            Include("rebase");
        divider();
        Include("compareUpstream");
        Include("compareRef");
        if (branch.Remote == null)
            Include("pin", Pinned(name) ? Strings.HistoryMenuUnpinBranch : Strings.HistoryMenuPinBranch);
        Include("describe", Strings.BranchToolsEditBranchDescription);
        Include("rename", Strings.RenameBranch);
        Include("copy");
        Include("delete", Strings.DeleteBranch);
    }

    void HistoryMenu(HistoryTarget target, MenuItems menu)
    {
        var r = target.Commit;
        var s = data!;
        var head = target.Id == target.Head;
        var idle = s.Rebase == null && s.Pending == null;
        var ready = idle && !s.Merging && !s.Changes.Any(c => c.Conflict) && s.Head != null;
        var attached = s.LocalRefs.ContainsKey(s.Branch);
        var name = target.Caption;
        void Branch(BranchTarget branch, SvgDocument icon)
        {
            var key = (branch.Remote == null ? "local-" : "remote-") + branch.Name;
            menu.Sub(key, icon, branch.Name, (add, divider) => HistoryBranchMenu(branch, add, divider), branch);
        }
        foreach (
            var label in r.Labels.OrderBy(l =>
                l.Current ? 0
                : l.Tag ? 3
                : l.Remote ? 2
                : 1
            )
        )
        {
            if (label.Tag && s.Tags.Contains(label.Name))
                menu.Sub("tag-" + label.Name, L.Tag, label.Name, (add, divider) => TagActions(target, label.Name, add, divider));
            else if (label.Remote && s.RemoteByName(label.Name) is { } remote)
                Branch(new(label.Name, remote), L.Cloud);
            else if (label.Reference.StartsWith("refs/heads/") && s.LocalRefs.ContainsKey(label.Name))
                Branch(new(label.Name), label.Current ? L.CircleCheck : Graphic("branch"));
        }
        if (idle)
        {
            menu.Divider();
            menu.Add("new", NewBranchIcon, Strings.BranchActionsNewBranch, () => NewAt(target, false), "Ctrl+Shift+B");
            menu.Add("tag", L.Tag, Strings.NewTag, () => NewAt(target, true), "Ctrl+Shift+T");
        }
        if (ready)
        {
            menu.Divider();
            if (!head && attached)
            {
                menu.Add("reset", L.RotateCcw, Strings.HistoryMenuResetToCommit(s.Branch), () => ResetDialog(target));
                if (!inCurrent)
                {
                    menu.Add("rebase", RebaseIcon, Strings.HistoryMenuRebaseOntoCommit(s.Branch), () => RebaseRevision(target, false));
                    menu.Add("merge", MergeIcon, Strings.HistoryMenuMergeCommitInto(s.Branch), () => PreviewMerge(name, revision: target));
                }
            }
            if (!head)
                menu.Add("pick", PickCommitIcon, Strings.CherryPickThisCommit, () => ApplyDialog(target, CommitAction.CherryPick));
            menu.Add("revert", L.Undo2, Strings.RevertThisCommit, () => ApplyDialog(target, CommitAction.Revert));
            if (!head)
                menu.Add("detach", DetachIcon, Strings.CheckOutThisCommit, () => DetachDialog(target));
            if (attached)
            {
                menu.Divider();
                if (!inCurrent)
                    menu.Add("interactive", L.ArrowUpDown, Strings.InteractiveRebase, () => RebaseRevision(target, true));
                else if (r.Parents.Length < 2)
                    menu.Sub("interactive", L.ArrowUpDown, Strings.HistoryMenuInteractiveRebase, (add, divider) =>
                    {
                        if (!head)
                        {
                            add("manual", RebaseIcon, Strings.ReplayCommitsFromOnto(s.Branch, name), () => RebaseRevision(target, true));
                            divider();
                        }
                        void Preset(string key, SvgDocument icon, string title, ReplayAction action) => add(key, icon, title, () => RebaseRevision(target, true, action));
                        Preset("reword", L.SquarePen, Strings.RewordThisCommit, ReplayAction.Reword);
                        Preset("edit", L.Pencil, Strings.PauseToEditThisCommit, ReplayAction.Edit);
                        if (r.Parents.Length > 0)
                        {
                            Preset("squash", L.Layers, Strings.SquashIntoParent, ReplayAction.Squash);
                            Preset("fixup", L.Wrench, Strings.FixupIntoParent, ReplayAction.Fixup);
                        }
                        if (!head || r.Parents.Length > 0)
                            Preset("drop", L.CircleX, Strings.DropThisCommit, ReplayAction.Drop);
                    });
                else if (!head)
                    menu.Add("interactive", L.ArrowUpDown, Strings.InteractivelyRebaseFromHere, () => RebaseRevision(target, true));
            }
        }
        if (ready && pushThrough is { } upstream)
        {
            menu.Divider();
            menu.Add("pushThrough", L.Upload, Strings.PushThroughThisCommit(r.Short, upstream.FullName), () =>
                Show(
                    Strings.HistoryMenuPushThroughThisCommit,
                    () =>
                        Box(
                            "form",
                            CommitCard(target),
                            Box("column planRefs", FlowRef(Strings.HistoryMenuDestination, upstream.FullName, upstream.Tip, true)),
                            T(Strings.PushUpToTheSelectedCommitOnly, "small wrap")
                        ),
                    Strings.TagActionsPush,
                    () => WithRefresh(() => repo!.PushThrough(target, upstream, lifetime.Token))
                )
            );
        }
        if (!head && s.Head != null)
        {
            menu.Divider();
            menu.Add("compare", SwitchIcon, Strings.CompareWithHEAD, () => CompareRevision(target));
        }
        if (s.Changes.Any(c => c.Index != '?') && !s.Changes.Any(c => c.Conflict))
        {
            if (head)
                menu.Divider();
            menu.Add("compareWork", SplitIcon, Strings.CompareWithWorkingTree, () => CompareRevision(target, true));
        }
        menu.Divider();
        menu.Add("patch", L.Save, Strings.SaveAsPatch, () => ExportRevision(r, false));
        menu.Add("archive", L.Archive, Strings.Archive, () => ExportRevision(r, true));
        menu.Divider();
        menu.Sub("copy", L.Copy, Strings.TagActionsCopy, (add, divider) =>
        {
            void Copy(string key, SvgDocument icon, string label, string? shortcut = null) => add(key, icon, label, () => CopyRevision(r, key), shortcut);
            Copy("info", L.Clipboard, Strings.ShortHashAndSubject);
            Copy("sha", HashIcon, Strings.FullHash, "Ctrl+C");
            Copy("short", HashIcon, Strings.ShortHash);
            divider();
            Copy("subject", L.FileText, Strings.Subject);
            Copy("message", L.MessageSquare, Strings.FullMessage);
            divider();
            Copy("author", L.User, Strings.AuthorAndEmail);
            Copy("committer", L.User, Strings.CommitterAndEmail);
            Copy("authorDate", L.Calendar, Strings.AuthorDate);
            Copy("commitDate", L.Clock, Strings.CommitDate);
        });
    }

    void CopyRevision(Revision r, string part) =>
        QueryRepository(async token =>
        {
            var value = part switch
            {
                "info" => r.Id[..10] + " - " + r.Subject,
                "sha" => r.Id,
                "short" => r.Short,
                "subject" => r.Subject,
                "author" => $"{r.Author} <{r.Mail}>",
                "message" => (await repo!.ReadCommitText(r.Id, token)).Message,
                "committer" => (await repo!.ReadCommitText(r.Id, token)).Committer,
                "authorDate" => (await repo!.ReadCommitText(r.Id, token)).AuthorDate,
                "commitDate" => (await repo!.ReadCommitText(r.Id, token)).CommitDate,
                _ => throw new ArgumentOutOfRangeException(nameof(part)),
            };
            token.ThrowIfCancellationRequested();
            await CopyToClipboard(value);
        });
}
