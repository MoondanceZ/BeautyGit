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
            return Strings.CannotPreviewThisFile + ex.Message;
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
        closedGroups.Remove(index ? Strings.Staged : Strings.Unstaged);
    }

    async Task<Change[]> RefreshFiles(CancellationToken token)
    {
        var source = repo!;
        var position = mainDiff.Scroll.OffsetY;
        var previous = picked?.Path;
        var index = stagedSide;
        var tab = ActiveSnapshot;
        var version = tab?.Watch.Version ?? 0;
        var status = await source.ReadWorkspace(token);
        token.ThrowIfCancellationRequested();
        if (status.Head != data!.Head || (status.Branch ?? data.Rebase?.Branch ?? "HEAD") != data.Branch)
        {
            await Refresh(token);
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
            await PreviewChange(token: token);
            token.ThrowIfCancellationRequested();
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

    void Stage(Change? change, bool reverse) => ChangeFiles(reverse ? Strings.Unstage : Strings.StageChanges, source => reverse ? source.Unstage(change) : source.Stage(change));

    void StageChunk(Change change, int number)
    {
        var reverse = stagedSide;
        var diff = patch;
        ChangeFiles(reverse ? Strings.UnstageHunk : Strings.StageHunk, source => source.StageHunk(change, reverse, diff, number));
    }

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
            var tip = c.From == null ? c.Path : c.Path + Strings.InspectorWas + c.From;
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
                            : Tool(
                                DiscardIcon,
                                c.Index == '?' ? Strings.DiscardRecycleBin : Strings.DiscardChanges,
                                () => ReviewFiles([c], WorkAction.Discard),
                                "discardFile",
                                rightOffset: 43
                            ),
                        Tool(index ? L.Minus : L.Plus, index ? Strings.Unstage : Strings.Stage, () => Stage(c, index), "stageFile", rightOffset: 12)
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
                    : GroupAction(DiscardIcon, filtered ? Strings.DiscardFilteredChanges : Strings.DiscardAllUnstagedChanges, "groupDiscard", () =>
                        ReviewFiles(files, WorkAction.Discard, !filtered)
                    ),
                !actions
                    ? null
                    : GroupAction(
                        index ? L.Minus : L.Plus,
                        filtered ? (index ? Strings.UnstageFiltered : Strings.StageFiltered)
                            : index ? Strings.UnstageAll
                            : Strings.StageAll,
                        "groupStage",
                        () => StageTarget(new(files, index))
                    ),
                index || conflict ? null : GroupAction(L.Ellipsis, Strings.ManageIgnoredTrackedFiles, "showAssumed", ManageAssumed)
            ),
            folded || empty ? null : FileWindow(group, first, end, Row)
        );
    }

    static string ConflictGroup(Snapshot s) =>
        s.Rebase != null
            ? Strings.RebaseConflict
            : s.Pending?.Action switch
            {
                CommitAction.CherryPick => Strings.CherryPickConflict,
                CommitAction.Revert => Strings.RevertConflict,
                _ => Strings.MergeConflict,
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
                        T(workList.Empty ? Strings.NoMatchingFiles : Strings.SelectAFileToViewItsDiff, "small muted"),
                        Btn(Strings.ClearFilter, () => FilterFiles("", fileTree), null, "outline")
                    )
                : picked != null ? DiffView(FileVersion.At(picked, stagedSide, s.Head), patch, picked, workToolbar: toolbar)
                : clean && statusUnavailable
                    ? Box(
                        "empty",
                        Icon(L.RefreshCw, 26, "muted"),
                        T(Strings.WorkingTreeUnavailable, "headline"),
                        Btn(Strings.ChangesRetry, () => checkWorkspace = true, L.RefreshCw)
                    )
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
                        clean ? Strings.WorkingTreeClean
                            : conflicts.Length > 0 ? Strings.SelectAFileToResolveConflicts
                            : Strings.SelectAFileToViewItsDiff,
                        "headline"
                    ),
                    clean ? Btn(Strings.ViewHistory, () => Update(ShowHistory), L.Clock) : null
                )
        );
    }

    void ToggleAmend() =>
        QueryRepository(async token =>
        {
            if (amend)
            {
                ClearAmend();
                return;
            }
            if (string.IsNullOrWhiteSpace(commit))
            {
                var message = await repo!.HeadMessage();
                token.ThrowIfCancellationRequested();
                if (!string.IsNullOrWhiteSpace(commit))
                    return;
                draftMessage = message.Replace("\r\n", "\n");
                prefilledMessage = commit;
            }
            amendHead = data!.Head;
        });

    static Node CommitContents(WorkList list)
    {
        var visible = list.Index.Files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var staged = list.Source.Where(f => f.Staged).OrderBy(f => visible.Contains(f.Path));
        var items = ListBox(
            "column scroll workNames commitPaths",
            staged.Select(f => Box("line workName", FileIcon(f.Path), T(f.Path, "small grow wrap"), visible.Contains(f.Path) ? null : T(Strings.FilteredOut, "tiny scopeWarning")))
        );
        items.TabIndex = 0;
        items.AriaLabel = Strings.AllStagedFiles;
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
        return Box("column commitContents", T(Strings.AllStagedFilesWillBeCommittedIncluding(list.StagedCount, list.HiddenStaged), "small medium wrap"), items);
    }

    Node Composer(Snapshot s, WorkList list)
    {
        var count = list.StagedCount;
        var transfer = RunningTransfer(repo!.Root);
        var blocked = WriteBlocked(repo.Root);
        var canCommit = !blocked && (count > 0 || s.Merging || amend) && !s.Changes.Any(c => c.Conflict) && !string.IsNullOrWhiteSpace(commit);
        Node CommitButton(SubmitAction action)
        {
            var push = action == SubmitAction.CommitAndPush;
            var css = "btn " + (push ? "pushBtn outline" : "submitBtn primary");
            var progress =
                push && transfer?.FromCommit == true
                    ? (
                        transfer.CancelRequested ? Strings.Canceling
                        : transfer.Waiting ? Strings.Queued
                        : Strings.Pushing
                    )
                : transfer?.Submitting == action ? Strings.Committing
                : null;
            if (progress != null)
            {
                var pending = Box(css + " pendingAction", ActionProgress(progress));
                pending.AriaLabel = progress;
                pending.AriaDisabled = true;
                return pending;
            }
            var label =
                push ? Strings.CommitAndPush
                : amend ? Strings.AmendCommit
                : count > 0 ? Strings.ChangesCommit(count)
                : Strings.Commit;
            var icon = push ? L.ArrowUp : L.Check;
            var button = canCommit
                ? Hit(css, () => Submit(push), Icon(icon, 15, "draftActionIcon"), T(label))
                : Box(css + " unavailable", Icon(icon, 15, "draftActionIcon"), T(label));
            button.AriaLabel = label;
            button.AriaDisabled = !canCommit;
            return button;
        }
        var template = Hit("line draftTool", () => PreferencesPage(3), Icon(L.SquarePen, 14), T(Strings.Template));
        var ai =
            transfer is { Generating: true } ? Hit("line draftTool aiDraft cancelAi", () => ActiveGeneration?.Stop.Cancel(), Icon(L.X, 14), T(Strings.StopGeneration))
            : count > 0 && !blocked ? Hit("line draftTool aiDraft", () => GenerateMessage(), Icon(L.Sparkles, 14), T(Strings.Generate))
            : Box("line draftTool aiDraft mutedTool", Icon(L.Sparkles, 14), T(Strings.Generate));
        ai.AriaDisabled = transfer is not { Generating: true } && (count == 0 || blocked);
        var viewport = ScrollEditor(
            "draftScroll",
            new TextArea
            {
                Class = "editorText commitInput" + (commit.Length == 0 ? " draftHint" : ""),
                Placeholder = Strings.EnterCommitMessage,
                AriaLabel = Strings.CommitMessage,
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
                T(Strings.CommitHeading, "strong small"),
                Gap(),
                s.Head == null ? null : Tool(L.Clock, Strings.RecentMessages, PriorDrafts, "recentDrafts"),
                template,
                count > 0 ? ai : Hint(Strings.StageFilesToGenerateAMessage, ai)
            ),
            editor,
            Box(
                "line draftOptions",
                s.Head != null && !s.Merging
                    ? Hit("line amendBox", ToggleAmend, Icon(amend ? L.CircleCheck : L.Square, 14, amend ? "accent" : "muted"), T(Strings.AmendLastCommit))
                    : null,
                Gap(),
                Icon(Graphic("branch"), 13, "muted"),
                Hint(s.Branch, T(BranchLabel(s.Branch, NarrowWindow ? 94 : 110, Math.Max(11, prefs.Fonts.UiSize - 2)), "muted currentRef"))
            ),
            list.HiddenStaged == 0
                ? null
                : Hit(
                    "line commitScope",
                    () => Show(Strings.FilesToCommit, () => CommitContents(list)),
                    T(Strings.CommittingIncludingHidden(count, list.HiddenStaged), "tiny grow scopeWarning wrap"),
                    T(Strings.ViewAll, "tiny medium accent")
                ),
            Box("line draftActions", CommitButton(SubmitAction.Commit), CommitButton(SubmitAction.CommitAndPush))
        );
    }
}
