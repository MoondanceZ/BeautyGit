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
        var key = row.OnKeyDown;
        row.OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Right || MenuVisible || dialog != null)
                return;
            e.PreventDefault();
            e.StopPropagation();
            e.CurrentTarget?.Focus();
            OpenHistoryMenu(revision, e.Position);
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
                OpenHistoryMenu(revision, e.CurrentTarget!.BoundingRect.Center);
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

    void HistoryMenu(HistoryTarget target, MenuItems menu)
    {
        var r = target.Commit;
        var s = data!;
        var head = target.Id == target.Head;
        var idle = s.Rebase == null && s.Pending == null;
        var ready = idle && !s.Merging && !s.Changes.Any(c => c.Conflict) && s.Head != null;
        var attached = s.LocalRefs.ContainsKey(s.Branch);
        var name = target.Caption;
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
                menu.Sub("remote-" + label.Name, L.Cloud, label.Name, (add, divider) => RemoteBranchMenu(remote, add, divider));
            else if (label.Reference.StartsWith("refs/heads/") && s.LocalRefs.ContainsKey(label.Name))
                menu.Sub("local-" + label.Name, label.Current ? L.CircleCheck : Graphic("branch"), label.Name, (add, divider) => LocalBranchMenu(label.Name, add, divider));
        }
        if (idle)
        {
            menu.Divider();
            menu.Add("new", NewBranchIcon, "新建分支", () => NewAt(target, false), "Ctrl+Shift+B");
            menu.Add("tag", L.Tag, "新建标签", () => NewAt(target, true), "Ctrl+Shift+T");
        }
        if (ready)
        {
            menu.Divider();
            if (!head && attached)
            {
                menu.Add("reset", L.RotateCcw, $"重置 (reset)  {s.Branch} 到 {name}", () => ResetDialog(target));
                if (!inCurrent)
                {
                    menu.Add("rebase", RebaseIcon, $"变基 (rebase)  {s.Branch} 至 {name}", () => RebaseRevision(target, false));
                    menu.Add("merge", MergeIcon, $"合并 (merge)  {name} 至 {s.Branch}", () => PreviewMerge(name, revision: target));
                }
            }
            if (!head)
                menu.Add("pick", PickCommitIcon, "挑选 (cherry-pick) 此提交", () => ApplyDialog(target, CommitAction.CherryPick));
            menu.Add("revert", L.Undo2, "回滚 (revert) 此提交", () => ApplyDialog(target, CommitAction.Revert));
            if (!head)
                menu.Add("detach", DetachIcon, "检出此提交", () => DetachDialog(target));
            if (attached)
            {
                menu.Divider();
                if (!inCurrent)
                    menu.Add("interactive", L.ArrowUpDown, $"交互式变基  {s.Branch} 至 {name}", () => RebaseRevision(target, true));
                else if (r.Parents.Length < 2)
                    menu.Sub("interactive", L.ArrowUpDown, "交互式变基 (rebase -i)", (add, divider) =>
                    {
                        if (!head)
                        {
                            add("manual", RebaseIcon, $"将 {s.Branch} 的提交重放到 {name}", () => RebaseRevision(target, true));
                            divider();
                        }
                        void Preset(string key, SvgDocument icon, string title, ReplayAction action) => add(key, icon, title, () => RebaseRevision(target, true, action));
                        Preset("reword", L.SquarePen, "修改提交说明 (reword)", ReplayAction.Reword);
                        Preset("edit", L.Pencil, "暂停编辑此提交 (edit)", ReplayAction.Edit);
                        if (r.Parents.Length > 0)
                        {
                            Preset("squash", L.Layers, "压缩到父提交 (squash)", ReplayAction.Squash);
                            Preset("fixup", L.Wrench, "折叠到父提交 (fixup)", ReplayAction.Fixup);
                        }
                        if (!head || r.Parents.Length > 0)
                            Preset("drop", L.CircleX, "丢弃此提交 (drop)", ReplayAction.Drop);
                    });
                else if (!head)
                    menu.Add("interactive", L.ArrowUpDown, "从此提交开始交互式变基", () => RebaseRevision(target, true));
            }
        }
        if (ready && pushThrough is { } upstream)
        {
            menu.Divider();
            menu.Add("pushThrough", L.Upload, $"推送至此提交  {r.Short} → {upstream.FullName}", () =>
                Show(
                    "推送至此提交",
                    () =>
                        Box(
                            "form",
                            CommitCard(target),
                            Box("column planRefs", FlowRef("远程目标", upstream.FullName, upstream.Tip, true)),
                            T("仅推送到所选提交，不包含其后的本地提交。远程分支必须能够快进。", "small wrap")
                        ),
                    "推送",
                    () => WithRefresh(() => repo!.PushThrough(target, upstream, lifetime.Token))
                )
            );
        }
        if (!head && s.Head != null)
        {
            menu.Divider();
            menu.Add("compare", SwitchIcon, "与当前 HEAD 比较", () => CompareRevision(target));
        }
        if (s.Changes.Any(c => c.Index != '?') && !s.Changes.Any(c => c.Conflict))
        {
            if (head)
                menu.Divider();
            menu.Add("compareWork", SplitIcon, "与工作区比较", () => CompareRevision(target, true));
        }
        menu.Divider();
        menu.Add("patch", L.Save, "另存为补丁", () => ExportRevision(r, false));
        menu.Add("archive", L.Archive, "存档 (archive)", () => ExportRevision(r, true));
        menu.Divider();
        menu.Sub("copy", L.Copy, "复制", (add, divider) =>
        {
            void Copy(string key, SvgDocument icon, string label, string? shortcut = null) => add(key, icon, label, () => CopyRevision(r, key), shortcut);
            Copy("info", L.Clipboard, "短哈希和标题");
            Copy("sha", HashIcon, "完整哈希", "Ctrl+C");
            Copy("short", HashIcon, "短哈希");
            divider();
            Copy("subject", L.FileText, "提交标题");
            Copy("message", L.MessageSquare, "完整提交说明");
            divider();
            Copy("author", L.User, "作者和邮箱");
            Copy("committer", L.User, "提交者和邮箱");
            Copy("authorDate", L.Calendar, "创作时间");
            Copy("commitDate", L.Clock, "提交时间");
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
