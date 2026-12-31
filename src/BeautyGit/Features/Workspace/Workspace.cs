namespace BeautyGit;

public sealed partial class MainPage
{
    int selected = -1;
    string patch = "",
        historyFilter = "";
    Change? picked;
    bool stagedSide;

    static Div Document(string text, bool diff = true, string? path = null)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n', 601);
        var syntax = path == null ? null : new SourceHighlighter(path);
        Text Line(string s)
        {
            var value = Shorten(s, 600);
            if (syntax != null)
                return SourceLine(value, syntax, "code wrap");
            var style =
                !diff ? ""
                : s.StartsWith('+') ? " plus"
                : s.StartsWith('-') ? " minus"
                : s.StartsWith("@@") ? " hunk"
                : "";
            return T(value == "" ? " " : value, "code wrap" + style);
        }
        return ListBox("doc", lines.Take(600).Select(Line).Concat(lines.Length > 600 ? [T("预览仅显示前 600 行", "small muted")] : Array.Empty<Text>()));
    }

    readonly ScrollController historyScroll = new() { ScrollAnchoring = false };
    int historyOffset;
    bool hasOlder;
    string? locatedBranch,
        locatedTag,
        centerCommit;
    bool locatedRemote;
    string? locatedReference =>
        locatedTag != null ? "refs/tags/" + locatedTag
        : locatedBranch == null ? null
        : Repository.BranchReference(locatedBranch, locatedRemote);

    void ResetHistory()
    {
        StopSearch();
        visibleSource = null;
        visibleIndices = [];
        historyOffset = 0;
        failedPage = null;
        restoreHistoryY = null;
        hasOlder = data?.History.Length == Repository.HistoryPageSize;
        centerCommit = data != null ? InitialHistoryId(data) : null;
        locatedBranch = null;
        locatedTag = null;
        ClearInspector();
    }

    // The shared log can start with a newer commit from a different checkout.
    static string? InitialHistoryId(Snapshot state) => state.Worktrees.Length > 1 && state.Head != null ? state.Head : state.History.FirstOrDefault()?.Id;

    async Task SelectInitialHistory(CancellationToken token, bool waitForDetail = false)
    {
        var state = data!;
        if (state.History.Length == 0 || InitialHistoryId(state) is not { } id)
            return;
        var index = Array.FindIndex(state.History, row => row.Id == id);
        if (index < 0)
        {
            var source = repo!;
            var target = await Task.Run(() => source.LocateCommit(id, state.History, 0, token), token);
            token.ThrowIfCancellationRequested();
            if (repo != source || !ReferenceEquals(data, state) || page != "history" || selected >= 0)
                return;
            data = state with { History = target.Items };
            historyOffset = target.Offset;
            hasOlder = target.Items.Length == Repository.HistoryPageSize;
            index = target.Index;
        }
        centerCommit = id;
        if (waitForDetail)
            await Inspect(index, token);
        else
        {
            selected = index;
            ReadSingle(id);
        }
    }

    async Task LocateBranch(string branch, CancellationToken ct, bool remote = false)
    {
        var current = repo!;
        var rows = data!.History;
        var offset = historyOffset;
        var target = await Task.Run(() => current.LocateBranch(branch, rows, offset, ct, remote), ct);
        RevealCommit(target, ct, branch, remote);
    }

    async Task LocateTag(string tag, CancellationToken ct)
    {
        var current = repo!;
        var rows = data!.History;
        var offset = historyOffset;
        var meta = await Task.Run(() => current.ReadTag(tag, ct), ct);
        var target = await Task.Run(() => current.LocateCommit(meta.CommitId, rows, offset, ct), ct);
        RevealCommit(target, ct, tag: tag);
    }

    async Task GoToCommit(string id)
    {
        var current = repo!;
        var target = await current.LocateCommit(id, data!.History, historyOffset, lifetime.Token);
        RevealCommit(target, lifetime.Token);
        if (dialog != null && !InPreferences && editor?.Prompt != true)
            Dismiss();
    }

    void RevealCommit((Revision[] Items, int Offset, int Index) target, CancellationToken ct, string? branch = null, bool remote = false, bool record = true, string? tag = null)
    {
        ct.ThrowIfCancellationRequested();
        var tip = target.Items[target.Index];
        if (LeaveDocument(() => NavigateCommit(tip.Id)))
            return;
        if (
            ProtectPreferences(
                tag != null ? () => NavigateTag(tag)
                : branch != null ? () => NavigateBranch(branch, remote)
                : () => NavigateCommit(tip.Id)
            )
        )
            return;
        HideExplorer();
        if (record)
            RecordCommit(tip.Id);
        StopSearch();
        if (InPreferences)
            Dismiss();
        if (!ReferenceEquals(data!.History, target.Items))
            hasOlder = target.Items.Length == Repository.HistoryPageSize;
        data = data with { History = target.Items };
        historyOffset = target.Offset;
        restoreHistoryY = null;
        historyFilter = "";
        page = "history";
        ClearInspector();
        locatedBranch = branch;
        locatedRemote = remote;
        locatedTag = tag;
        selected = target.Index;
        centerCommit = tip.Id;
        ReadSingle(tip.Id);
    }

    async Task Inspect(int i, CancellationToken token = default)
    {
        if (!token.CanBeCanceled)
            token = lifetime.Token;
        var id = data!.History[i].Id;
        var d = await ReadDetail(repo!, id, token);
        token.ThrowIfCancellationRequested();
        i = Array.FindIndex(data.History, r => r.Id == id);
        if (i < 0)
            return;
        ClearInspector();
        selected = i;
        details = d;
        locatedBranch = null;
        locatedTag = null;
        _ = WarmNeighbors(id);
    }

    async Task Execute(string op, string value = "")
    {
        try
        {
            await repo!.Execute(op, value, lifetime.Token);
        }
        finally
        {
            await Refresh();
            if (data!.Changes.Any(x => x.Conflict))
                page = "work";
        }
    }

    void ConfirmGit(string name, string hint, string op, string value = "") =>
        Show(name, () => Box("form", T(repo!.Name + "   /   " + data!.Branch, "strong"), T(hint, "wrap")), name, () => Execute(op, value));

    void GitInput(string name, string op, string label)
    {
        var arg = "";
        Show(
            name,
            () => Field(label, Txt(op == "branch" ? "例如 feature/search" : "例如 v1.0.0", arg, s => Update(() => arg = s), "gitArg", submit: true)),
            name,
            () => Execute(op, arg.Trim()),
            () => !string.IsNullOrWhiteSpace(arg)
        );
    }

    void SelectMergeBranch() => PickBranch("合并到 " + data!.Branch, b => PreviewMerge(b.Name, b.Remote != null));

    void LocateHead()
    {
        var s = data;
        if (s?.Head == null)
            return;
        focusDiff = false;
        if (s.Branch == "HEAD")
            Run("定位当前提交", () => GoToCommit(s.Head));
        else
            NavigateBranch(s.Branch);
    }

    Node HeadIndicator()
    {
        var s = data!;
        var folder = repo!.Name.Length > 0 ? repo.Name : repo.Root;
        var detached = s.Branch == "HEAD" && s.Rebase == null;
        var name = detached && s.Head != null ? "分离 HEAD · " + s.Head[..8] : s.Branch;
        var canLocate = s.Head != null && s.Rebase == null;
        var title = Box("line headFolder", Icon(L.Folder, 16, "muted"), Hint(folder, T(folder, "strong grow")));
        var branch = Box(
            "line headBranch",
            Icon(detached ? DetachIcon : Graphic("branch"), 15, "accent"),
            T(name, "muted small grow"),
            s.Ahead > 0 ? T("↑" + s.Ahead, "small accent") : null,
            s.Behind > 0 ? T("↓" + s.Behind, "small muted") : null
        );
        var row = canLocate ? Hit("branchBtn headLocation", LocateHead, title, branch) : Box("branchBtn", title, branch);
        row.AriaLabel = folder + " · " + (canLocate ? "定位到当前提交 " : "") + name;
        if (canLocate && s.LocalRefs.ContainsKey(s.Branch))
            AttachBranchMenu(row, new(s.Branch));
        return row;
    }

    static Node ToolbarHint(string label, Div button) =>
        new AwAUI.Controls.ToolTip
        {
            Content = label,
            Side = AwAUI.Controls.Primitives.Side.Bottom,
            ShowDelay = 400,
            Children = [HintTarget(button)],
        };

    Node? HeadLocator()
    {
        if (data?.Head == null)
            return null;
        var label = data.Branch == "HEAD" ? "定位到当前提交" : "定位到当前分支";
        var button = Hit("tool locateHead", LocateHead, Icon(LocateIcon, 18));
        button.AriaLabel = label;
        return Box("line headLocator", Box("vline"), ToolbarHint(label, button));
    }

    Node RailToggle() => Tool(L.PanelRight, RailVisible ? "收起项目栏" : "显示项目栏", ToggleRail, "toggleRail");

    Node Bar() =>
        Box(
            "bar",
            HeadIndicator(),
            Btn("获取", () => FetchJob(repo!.Root), L.Cloud, "flat"),
            Hint("默认拉取方式 · " + PullLabel(prefs.PullFor(repo?.Root)), Btn("拉取", () => PullDialog(), L.Download, "flat pullAction")),
            Btn("推送", PushCurrent, L.Upload, "flat"),
            Box("vline"),
            Btn("分支", () => GitInput("新建并切换", "branch", "新分支名"), Graphic("branch"), "flat"),
            Btn("合并", SelectMergeBranch, L.Share2, "flat"),
            Btn("储藏", () => StashDialog(), StashIcon, "flat stashAction"),
            HeadLocator(),
            Gap(),
            Search(NarrowWindow ? "搜索提交" : "搜索提交、作者或哈希", historyFilter, FilterHistory, "history"),
            Tool(L.Clock, "引用日志 · Reflog", ShowReflog, "openReflog"),
            Tool(L.User, "提交身份 · 设置全局和当前仓库的用户名、邮箱", () => PreferencesPage(1), "openIdentity"),
            RailToggle()
        );

    Node RepositoryView()
    {
        if (ExplorerVisible)
        {
            var width = FilesWidth(Panel.WorkFiles);
            var pane = Box("column workFiles explorerPane", FileSidebar(width));
            pane.Style = $"width:{width}px";
            return Box(
                "body",
                RepositorySidebar(),
                Splitter(Panel.Branches),
                pane,
                Splitter(Panel.WorkFiles),
                editor != null
                    ? DocumentPane(editor)
                    : Box("empty", Icon(L.FileCode, 30, "muted"), T("选择文件进行编辑", "medium"), Btn("搜索文件内容", () => OpenWorkspaceSearch(false), L.Search, "outline"))
            );
        }
        if (InFocusedHistory)
            return HistoryFile(HistoryRows[selected]);
        var sidebar = page != "work" || !focusDiff;
        return Box(
            "body",
            sidebar ? RepositorySidebar() : null,
            sidebar ? Splitter(Panel.Branches) : null,
            page switch
            {
                "work" => Work(),
                "stash" => Stashes(),
                _ => HistoryView(),
            }
        );
    }

    Node HistoryView()
    {
        var revisions = HistoryRows;
        PrepareGraph(data!.History);
        var filtered = !string.IsNullOrWhiteSpace(historyFilter);
        var visible = VisibleHistory(revisions);
        var fullTime = prefs.CommitTimeFormat == CommitTimeFormat.Absolute;
        var dateClass = fullTime ? "date fullDate" : "date";
        Node Row(int i)
        {
            var r = revisions[i];
            var active =
                commitMenu != null ? commitMenu.Id == r.Id
                : selectedCommits.Count > 0 ? selectedCommits.Contains(r.Id)
                : selected == i;
            var when = r.When.LocalDateTime;
            var dateBox = Box("line " + dateClass, T(CommitTime.Format(when, prefs.CommitTimeFormat), "grow"));
            var dateNode = fullTime ? dateBox : Hint(CommitTime.Full(when), dateBox);
            var row = Hit(
                "rev commitRow" + (active ? " activeRev" : ""),
                () => PickCommit(r.Id, KeyModifiers.None, i),
                filtered ? null : DrawGraph(i, active),
                Subject(r, active, filtered ? 0 : 16 + (graph[i].LaneCount - 1) * pitch),
                Box("line author", prefs.Avatars ? Avatar(r, 22) : null, T(r.Author, "grow")),
                dateNode,
                T(r.Short, "hash")
            );
            row.OnClick = e =>
            {
                e.StopPropagation();
                if (e.Button is not (PointerButtons.Right or PointerButtons.Middle))
                    PickCommit(r.Id, e.Modifiers, i);
            };
            row.Key = r.Id;
            AttachHistoryMenu(row, r);
            return row;
        }
        var list = Box("grow scroll historyRows");
        BindHistoryScroll(list, revisions, visible, Row, filtered);
        var inspector =
            selectedCommits.Count >= 2 ? SelectionInspector()
            : selected < 0 || visible.BinarySearch(selected) < 0 ? null
            : details != null ? Inspector(revisions[selected], details)
            : PendingInspector(revisions[selected]);
        var resizable = inspector != null && selectedCommits.Count <= 2;
        if (resizable && inspector is Div pane)
            SizeInspector(pane);
        return Box(
            "column grow",
            Box(
                "rev listHead",
                T(
                    filtered
                        ? historySearch != null
                            ? "正在搜索全部提交"
                            : $"搜索结果 · {visible.Count}"
                        : "提交图与说明",
                    "grow"
                ),
                T("作者", "author"),
                Box("line " + dateClass, T("提交时间"), Icon(L.ArrowDown, 13)),
                T("哈希", "hash")
            ),
            visible.Count == 0
                ? Box(
                    "empty",
                    Icon(L.Clock, 25),
                    T(
                        filtered
                            ? historySearch != null
                                ? "正在搜索全部提交"
                                : "没有匹配的提交"
                            : "还没有提交"
                    ),
                    filtered ? Btn("清除搜索", () => FilterHistory("")) : Btn("查看工作区", OpenWorkView)
                )
                : list,
            resizable ? Splitter(Panel.Details) : null,
            inspector
        );
    }
}
