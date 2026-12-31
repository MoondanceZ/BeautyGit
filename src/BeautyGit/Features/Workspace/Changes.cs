namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument DiscardIcon = BranchIcon("M3 3v9h9M3 12l6-6a6.36 6.36 0 0 1 9 9l-6 6");
    bool workRail;
    string? amendHead,
        prefilledMessage;
    bool amend => amendHead != null;

    void ClearAmend()
    {
        if (prefilledMessage == commit)
            draftMessage = "";
        prefilledMessage = amendHead = null;
    }

    readonly HashSet<string> closedGroups = [];
    bool InWork => !home && page == "work";
    bool InFileView => !home && (ExplorerVisible || page is "work" or "stash");
    bool RailVisible => !InFocusedHistory && (home || merge == null) && (InFileView ? workRail && !focusDiff : !prefs.HideProjects);

    void ToggleRail()
    {
        if (InFocusedHistory)
        {
            Update(
                () =>
                {
                    focusHistory = false;
                    prefs.HideProjects = false;
                },
                true
            );
            return;
        }
        if (InFileView)
            Update(() =>
            {
                workRail = !RailVisible;
                focusDiff = false;
            });
        else
            Update(() => prefs.HideProjects = !prefs.HideProjects, true);
    }

    static (Change? File, bool Index) DefaultPreview(Change[] files, Change? current, bool index)
    {
        var change = files.FirstOrDefault(c => c.Path == current?.Path && !c.Conflict) ?? files.FirstOrDefault(c => c.Unstaged) ?? files.FirstOrDefault(c => c.Staged);
        return (change, change != null && change.Staged && (!change.Unstaged || change.Path == current?.Path && index));
    }

    static async Task<string> ReadPreview(Repository source, Change change, bool index, CancellationToken ct = default, bool log = true)
    {
        try
        {
            return await source.Diff(change, index, ct, log);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            // A failed preview must not obscure the outcome of a successful stage or commit.
            return "无法预览此文件。" + ex.Message;
        }
    }

    async Task PreviewChange(Change? change = null, bool index = false, CancellationToken token = default)
    {
        if (change == null)
            (change, index) = DefaultPreview(data!.Changes, picked, stagedSide);
        if (change == null)
        {
            picked = null;
            patch = "";
            focusDiff = false;
            return;
        }
        if (change.Conflict)
        {
            var session = await MergeSession.Open(repo!, change);
            token.ThrowIfCancellationRequested();
            merge = session;
            return;
        }
        var tab = ActiveSnapshot;
        var stamp = tab?.Watch.TrackPreview(change.Path) ?? -1;
        var diff = tab?.TakePatch(null, change.Path, index) ?? await PrepareWorkspaceDiff(repo!, change, index, token);
        token.ThrowIfCancellationRequested();
        if (tab != null)
            tab.PreviewStamp = stamp;
        picked = change;
        patch = diff.Source;
        stagedSide = index;
        mainDiff.Prepared = diff;
        closedGroups.Remove(index ? "已暂存" : "未暂存");
    }

    async Task<Change[]> RefreshFiles()
    {
        var source = repo!;
        var position = mainDiff.Scroll.OffsetY;
        var previous = picked?.Path;
        var index = stagedSide;
        var tab = ActiveSnapshot;
        var version = tab?.Watch.Version ?? 0;
        var status = await source.ReadWorkspace(lifetime.Token);
        if (status.Head != data!.Head || (status.Branch ?? data.Rebase?.Branch ?? "HEAD") != data.Branch)
        {
            await Refresh();
            return data!.Changes;
        }
        tab?.AcceptChanges(status, version);
        if (ExplorerVisible)
            ReloadExplorer();
        data = data with { Changes = status.Changes, StagedVersion = status.StagedVersion };
        UpdateSummary(source, data);
        ReconcileSelection(status.Changes);
        statusUnavailable = false;
        if (InWork)
        {
            await PreviewChange();
            if (position > 0 && picked != null && picked.Path == previous && index == stagedSide)
            {
                var diff = mainDiff;
                var selectedFile = picked;
                Root!.RequestAfterLayout(() =>
                {
                    if (IsMounted && InWork && mainDiff == diff && picked == selectedFile && diff.Scroll.Element != null)
                        diff.Scroll.JumpTo(0, Math.Min(position, diff.Scroll.MaxOffset.Y));
                });
            }
        }
        return status.Changes;
    }

    void Stage(Change? change, bool reverse) => Run(reverse ? "取消暂存" : "暂存更改", async () =>
        {
            if (reverse)
                await repo!.Unstage(change);
            else
                await repo!.Stage(change);
            await RefreshFiles();
        });

    void StageChunk(Change change, int number) => Run(stagedSide ? "取消暂存此块" : "暂存此块", async () =>
        {
            var reverse = stagedSide;
            await repo!.StageHunk(change, reverse, patch, number);
            await RefreshFiles();
            Notify(ToastKind.Success, reverse ? "已取消暂存此块" : "已暂存此块");
        });

    Node ChangeGroup(string title, WorkGroup group, int first, int end, bool index, bool conflict = false)
    {
        var folded = closedGroups.Contains(title);
        var files = group.Files;
        var filtered = !string.IsNullOrWhiteSpace(fileQuery);
        void Toggle() =>
            Update(() =>
            {
                if (!closedGroups.Add(title))
                    closedGroups.Remove(title);
            });
        Div Row(Change c)
        {
            var kind =
                c.Conflict ? "!"
                : c.Index == '?' ? "A"
                : (index ? c.Index : c.Tree).ToString();
            var active =
                (pendingFile != null ? pendingFile == c.Path && index == pendingIndex : picked?.Path == c.Path && index == stagedSide)
                && (!selectionConflict || workSelection.Count == 0);
            var many = (workSelection.Count > 1 || conflict) && selectionIndex == index && selectionConflict == conflict && workSelection.Contains(c.Path);
            var tip = c.From == null ? c.Path : c.Path + "\n原 " + c.From;
            var dir = Path.GetDirectoryName(c.Path)?.Replace('\\', '/') ?? "";
            Node label = fileTree
                ? T(c.Name, "small grow")
                : Box(
                    "line grow workFileLabel",
                    T(c.Name, dir.Length > 0 ? "small workFileName" : "small grow workFileName"),
                    dir.Length > 0 ? T(dir, "tiny workFileDir grow") : null
                );
            // Keep hints beyond the 26px discard and 30px stage buttons, clear of adjacent rows.
            var row = Hit(
                "changeItem"
                    + (
                        many ? " chosen"
                        : active ? " pickedFile"
                        : ""
                    ),
                () =>
                {
                    ClearFileSelection();
                    ViewChange(c, index);
                },
                active ? Box("fileMarker") : null,
                Box("deltaKind kind" + kind, T(kind, "medium")),
                FileIcon(c.Path),
                FileHint(tip, label, index || c.Conflict ? 54 : 78),
                c.Conflict
                    ? Icon(L.ChevronRight)
                    : Box(
                        "line changeActions",
                        index
                            ? null
                            : Tool(DiscardIcon, c.Index == '?' ? "放弃更改（移至回收站）" : "放弃更改", () => ReviewFiles([c], WorkAction.Discard), "discardFile", rightOffset: 43),
                        Tool(index ? L.Minus : L.Plus, index ? "取消暂存" : "暂存", () => Stage(c, index), "stageFile", rightOffset: 12)
                    )
            );
            row.Key = c.Path;
            EnableFileSelection(row, c, group, index);
            if (!c.Conflict)
                PrepareOnHover(row, new(c, index, null, null, repo!.IgnoreCrAtEol));
            return row;
        }
        var empty = files.Length == 0;
        var actions = !empty && !conflict;
        var canStash = actions && !filtered && data is { Head: not null, Merging: false, Pending: null, Rebase: null } && !data.Changes.Any(c => c.Conflict);
        return Box(
            "fileGroup" + (!empty && !folded ? " groupOpen" : ""),
            Box(
                "line changeHead",
                Hit(
                    "line grow changeToggle",
                    Toggle,
                    Icon(folded ? L.ChevronRight : L.ChevronDown, 13),
                    T(title, conflict ? "groupCaption error" : "groupCaption"),
                    CountBadge(files.Length),
                    filtered && group.Total != files.Length ? T($"/ {group.Total}", "tiny muted") : null
                ),
                canStash ? StashGroup(files, index) : null,
                !actions || index
                    ? null
                    : GroupAction(DiscardIcon, filtered ? "丢弃筛选出的更改" : "放弃所有未暂存更改", "groupDiscard", () => ReviewFiles(files, WorkAction.Discard, !filtered)),
                !actions
                    ? null
                    : GroupAction(
                        index ? L.Minus : L.Plus,
                        filtered ? (index ? "取消暂存筛选结果" : "暂存筛选结果")
                            : index ? "取消全部暂存"
                            : "暂存全部",
                        "groupStage",
                        () => StageTarget(new(files, index))
                    ),
                index || conflict ? null : GroupAction(L.Ellipsis, "管理已忽略的跟踪文件", "showAssumed", ManageAssumed)
            ),
            folded || empty ? null : FileWindow(group, first, end, Row)
        );
    }

    static string ConflictGroup(Snapshot s) =>
        s.Rebase != null
            ? "变基冲突"
            : s.Pending?.Action switch
            {
                CommitAction.CherryPick => "挑选冲突",
                CommitAction.Revert => "回滚冲突",
                _ => "合并冲突",
            };

    Node Work()
    {
        var s = data!;
        if (workList?.Source != s.Changes)
            workList = new(this, s.Changes);
        var conflicts = workList.Conflicts.Files;
        var clean = s.Changes.Length == 0;
        var hidden = !string.IsNullOrWhiteSpace(fileQuery) && (picked == null || !(stagedSide ? workList.Index : workList.Changes).Files.Contains(picked));
        var width = FilesWidth(Panel.WorkFiles);
        var toolbar = focusDiff ? null : WorkToolbar();
        var showComposer = s.Rebase == null && s.Pending == null;
        var files = focusDiff
            ? null
            : Box(
                width < 282 + 12 * ExtraFontSize ? "workFiles slimWork" : "workFiles",
                toolbar,
                FileGroups(s, workList),
                showComposer ? Splitter(Panel.Composer) : null,
                showComposer ? Composer(s, workList) : null
            );
        if (files != null)
            files.Style = $"width:{width}px";
        return Box(
            "body",
            files,
            focusDiff ? null : Splitter(Panel.WorkFiles),
            pendingFile != null ? ReadingFile(pendingFile)
                : hidden
                    ? Box(
                        "empty",
                        Icon(L.Search, 24, "muted"),
                        T(workList.Empty ? "没有匹配的文件" : "选择文件查看差异", "small muted"),
                        Btn("清除筛选", () => FilterFiles("", fileTree), null, "outline")
                    )
                : picked != null ? DiffView(FileVersion.At(picked, stagedSide, s.Head), patch, picked, workToolbar: toolbar)
                : clean && statusUnavailable
                    ? Box("empty", Icon(L.RefreshCw, 26, "muted"), T("暂时无法读取工作区", "headline"), Btn("重新检查", () => checkWorkspace = true, L.RefreshCw))
                : Box(
                    "empty",
                    Icon(
                        clean ? L.CircleCheck
                            : conflicts.Length > 0 ? L.Share2
                            : L.FileCode,
                        32,
                        clean ? "accent" : "muted"
                    ),
                    T(
                        clean ? "工作区干净"
                            : conflicts.Length > 0 ? "选择文件解决冲突"
                            : "选择文件查看差异",
                        "headline"
                    ),
                    clean ? Btn("查看提交历史", () => Update(ShowHistory), L.Clock) : null
                )
        );
    }

    void ToggleAmend() => Run("读取上次提交", async () =>
        {
            if (amend)
            {
                ClearAmend();
                return;
            }
            if (string.IsNullOrWhiteSpace(commit))
            {
                draftMessage = (await repo!.HeadMessage()).Replace("\r\n", "\n");
                prefilledMessage = commit;
            }
            amendHead = data!.Head;
        });

    enum SubmitAction
    {
        Commit,
        CommitAndPush,
    }

    void Submit(bool push)
    {
        var action = push ? SubmitAction.CommitAndPush : SubmitAction.Commit;
        var s = data!;
        var replace = amend && !s.Merging && s.Head != null;
        var destination = push ? s.CurrentPush() : null;
        if (push && destination == null)
        {
            if (s.Remotes.Length == 0)
                RemoteEditor(null);
            else
                Update(() => error = "无法确定推送目标。请先检出本地分支并设置远程上游，或单独提交后选择推送目标。");
            return;
        }
        async Task ApplyCommit()
        {
            if (s.Changes.Any(c => c.Conflict))
                throw new InvalidOperationException("请先处理全部冲突。");
            if (!s.Changes.Any(c => c.Staged) && !s.Merging && !replace)
                throw new InvalidOperationException("请先暂存需要提交的文件。");
            if (string.IsNullOrWhiteSpace(commit))
                throw new InvalidOperationException("请填写提交说明。");
            if (replace || push)
            {
                var current = await repo!.Load();
                if (current.Head != s.Head || current.Branch != s.Branch || push && current.CurrentPush() != destination)
                    throw new InvalidOperationException("当前分支、提交或推送目标已变化，请刷新后重试。");
            }
            try
            {
                await repo!.CheckCommitSnapshot(s, lifetime.Token);
            }
            catch (InvalidOperationException)
            {
                if (replace)
                    Dismiss();
                checkWorkspace = true;
                throw;
            }
            await repo!.Commit(commit, replace);
            commit = "";
            ClearAmend();
            if (replace)
            {
                Dismiss();
                // The confirmation dialog owned the spinner until the amend succeeded.
                busyButton = action;
            }
            await Refresh();
            if (destination == null)
                Notify(ToastKind.Success, "已完成本地提交");
            if (destination != null)
            {
                var options = destination with { LocalTip = data!.Head };
                if (options != data.CurrentPush())
                    throw new InvalidOperationException("本地提交已成功，推送目标已变化。请核对后手动推送。");
                await SendPush(options with { CheckSubmodules = prefs.Sync.CheckSubmodules }, committed: true, allowUpdate: !replace);
            }
        }
        if (replace)
        {
            var label = push ? "修补上次提交并推送" : "修补上次提交";
            var hint =
                "将改写当前分支的最后一次提交。"
                + (destination == null ? "" : $"提交后将推送到 {destination.Remote}/{destination.Destination}。")
                + (push && prefs.Sync.CheckSubmodules ? "推送前将检查子模块提交。" : "");
            var scope = workList?.Source == s.Changes ? workList : new WorkList(this, s.Changes);
            Show(
                label,
                () => Box("form", T(s.Branch, "strong"), T(hint, "wrap"), T(commit, "wrap muted small"), scope.HiddenStaged > 0 ? CommitContents(scope) : null),
                label,
                ApplyCommit
            );
        }
        else
            Run("提交中", ApplyCommit, action);
    }

    static Node CommitContents(WorkList list)
    {
        var visible = list.Index.Files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var staged = list.Source.Where(f => f.Staged).OrderBy(f => visible.Contains(f.Path));
        var items = ListBox(
            "column scroll workNames commitPaths",
            staged.Select(f => Box("line workName", FileIcon(f.Path), T(f.Path, "small grow wrap"), visible.Contains(f.Path) ? null : T("筛选外", "tiny scopeWarning")))
        );
        items.TabIndex = 0;
        items.AriaLabel = "全部已暂存文件";
        items.OnKeyDown = e =>
        {
            if (e.Modifiers != KeyModifiers.None || e.CurrentTarget is not Element panel || (panel.ScrollController ?? panel.GetScrollContainer()) is not { } scroll)
                return;
            var y = scroll.OffsetY;
            double page = Math.Max(26, panel.BoundingRect.Height - 26);
            var next = e.Key switch
            {
                "ArrowDown" or "Down" => y + 26,
                "ArrowUp" or "Up" => y - 26,
                "PageDown" => y + page,
                "PageUp" => y - page,
                "Home" => 0,
                "End" => scroll.MaxOffset.Y,
                _ => y,
            };
            if (next == y)
                return;
            scroll.JumpTo(0, Math.Clamp(next, 0, scroll.MaxOffset.Y));
            e.PreventDefault();
            e.StopPropagation();
        };
        return Box("column commitContents", T($"将提交全部 {list.StagedCount} 个已暂存文件，其中 {list.HiddenStaged} 个被筛选隐藏", "small medium wrap"), items);
    }

    Node Composer(Snapshot s, WorkList list)
    {
        var count = list.StagedCount;
        // The push continues in the background after Run has cleared the local commit state.
        var transfer = transfers.FirstOrDefault(job => job.Running && job.FromCommit && IsActiveTab(job.Path));
        var canCommit =
            busyButton is not SubmitAction && transfer == null && (count > 0 || s.Merging || amend) && !s.Changes.Any(c => c.Conflict) && !string.IsNullOrWhiteSpace(commit);
        Node CommitButton(SubmitAction action)
        {
            var push = action == SubmitAction.CommitAndPush;
            var css = "btn " + (push ? "pushBtn outline" : "submitBtn primary");
            var progress =
                push && transfer != null
                    ? transfer.Status switch
                    {
                        "等待中" => "等待中",
                        "正在取消" => "取消中",
                        _ => "推送中",
                    }
                : Equals(busyButton, action) ? "提交中"
                : null;
            if (progress != null)
            {
                var pending = Box(css + " pendingAction", ActionProgress(progress));
                pending.AriaLabel = progress;
                pending.AriaDisabled = true;
                return pending;
            }
            var label =
                push ? "提交并推送"
                : amend ? "修补提交"
                : count > 0 ? $"提交 ({count})"
                : "提交";
            var icon = push ? L.ArrowUp : L.Check;
            var button = canCommit
                ? Hit(css, () => Submit(push), Icon(icon, 15, "draftActionIcon"), T(label))
                : Box(css + " unavailable", Icon(icon, 15, "draftActionIcon"), T(label));
            button.AriaLabel = label;
            button.AriaDisabled = !canCommit;
            return button;
        }
        var template = Hit("line draftTool", () => PreferencesPage(3), Icon(L.SquarePen, 14), T("模板"));
        var ai =
            aiRequest != null ? Hit("line draftTool aiDraft cancelAi", () => aiRequest?.Cancel(), Icon(L.X, 14), T("取消生成"))
            : count > 0 ? Hit("line draftTool aiDraft", () => GenerateMessage(), Icon(L.Sparkles, 14), T("AI 生成"))
            : Box("line draftTool aiDraft mutedTool", Icon(L.Sparkles, 14), T("AI 生成"));
        ai.AriaDisabled = count == 0;
        var viewport = ScrollEditor(
            "draftScroll",
            new TextArea
            {
                Class = "editorText commitInput" + (commit.Length == 0 ? " draftHint" : ""),
                Placeholder = "输入提交说明",
                AriaLabel = "提交说明",
                Key = "draftMessage",
                Value = commit,
                OnInput = e => Update(() => commit = e.Value),
            }
        );
        SizeCommitEditor(viewport);
        var editor = Box("messageEditor", viewport);
        editor.Key = "commitEditor:" + repo!.Root;
        return Box(
            "composer",
            Box(
                "line draftToolbar",
                T("提交说明", "strong small"),
                Gap(),
                s.Head == null ? null : Tool(L.Clock, "最近提交说明", PriorDrafts, "recentDrafts"),
                template,
                count > 0 ? ai : Hint("暂存文件后可生成提交说明", ai)
            ),
            editor,
            Box(
                "line draftOptions",
                s.Head != null && !s.Merging ? Hit("line amendBox", ToggleAmend, Icon(amend ? L.CircleCheck : L.Square, 14, amend ? "accent" : "muted"), T("修补上次提交")) : null,
                Gap(),
                Icon(Graphic("branch"), 13, "muted"),
                Hint(s.Branch, T(BranchLabel(s.Branch, NarrowWindow ? 94 : 110, Math.Max(11, prefs.Fonts.UiSize - 2)), "muted currentRef"))
            ),
            list.HiddenStaged == 0
                ? null
                : Hit(
                    "line commitScope",
                    () => Show("本次提交的文件", () => CommitContents(list)),
                    T($"将提交 {count} 个，含 {list.HiddenStaged} 个隐藏项", "tiny grow scopeWarning wrap"),
                    T("查看全部", "tiny medium accent")
                ),
            Box("line draftActions", CommitButton(SubmitAction.Commit), CommitButton(SubmitAction.CommitAndPush))
        );
    }
}
