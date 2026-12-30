namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument OptionChecked = BranchIcon("M6 3h12a3 3 0 0 1 3 3v12a3 3 0 0 1-3 3H6a3 3 0 0 1-3-3V6a3 3 0 0 1 3-3ZM7.5 12l3 3 6-6");

    static Node Option(string key, string label, bool active, Action toggle, bool danger = false) =>
        Hit(
            "line opOption " + key + (danger ? " risky" : ""),
            toggle,
            Icon(active ? OptionChecked : L.Square, 16, active ? (danger ? "error" : "accent") : "muted"),
            T(label, "small grow wrap" + (danger && active ? " error" : ""))
        );

    static Node FlowRef(string label, string name, string? tip = null, bool remote = false, bool singleLine = false) =>
        Box(
            "line planRef",
            T(label, "tiny muted roleLabel"),
            Icon(remote ? L.Cloud : Graphic("branch"), 15),
            singleLine ? Hint(name, T(name, "strong small grow")) : T(name, "strong small wrap grow"),
            tip is { Length: >= 8 } ? T(tip[..8], "mono tiny muted") : null
        );

    static Node Strategy(string key, string text, bool selected, Action click) =>
        Hit("opMethod line grow " + key + (selected ? " modeOn" : ""), click, T(text, selected ? "small strong" : "small"));

    sealed class Destination(string remote, string branch)
    {
        public string Remote = remote,
            Branch = branch;
        public string Query = "";
        public string Name => Remote + "/" + Branch.Trim();

        public RemoteRef? Known(Snapshot s) => s.RemoteByName(Name) is { } item && item.Remote == Remote ? item : null;
    }

    Node TargetFields(Destination target, Action changed, bool pulling)
    {
        var s = data!;
        void SelectRemote(string name) =>
            Update(() =>
            {
                target.Remote = name;
                if (pulling && target.Known(s) == null)
                    target.Branch = s.RemoteTrees.FirstOrDefault(r => r.Name == name)?.Nodes.SelectMany(n => n.Leaves()).FirstOrDefault() ?? s.Branch;
                changed();
            });
        void SelectBranchName(string name) =>
            Update(() =>
            {
                target.Branch = name;
                changed();
            });
        var candidates = target.Remote == "." ? s.OrderedBranches : s.RemoteTrees.FirstOrDefault(r => r.Name == target.Remote)?.Nodes.SelectMany(n => n.Leaves()) ?? [];
        bool branchOpen = dropdown == Dropdown.Destination;
        var matches = branchOpen ? candidates.Where(b => Match(b, target.Query)).ToArray() : [];
        return Box(
            "column opFields",
            Box("line opLabels", T("远程仓库", "small medium remoteLabel"), T(pulling ? "来源分支" : "目标分支", "small medium")),
            Box(
                "line targetFields",
                RemoteField(Dropdown.Remote, s.Remotes, target.Remote, SelectRemote, "remoteField"),
                DropdownField(
                    Dropdown.Destination,
                    Box(
                        "line dropdownControl destinationInput",
                        Txt(
                            "分支名",
                            target.Branch,
                            v =>
                                Update(() =>
                                {
                                    target.Branch = v;
                                    changed();
                                }),
                            "destinationBranch"
                        ),
                        Tool(
                            branchOpen ? L.ChevronUp : L.ChevronDown,
                            "选择已有分支",
                            () =>
                            {
                                target.Query = "";
                                ToggleDropdown(Dropdown.Destination);
                            },
                            "pickDestination dropdown"
                        )
                    ),
                    () =>
                        Box(
                            "column opPicker",
                            Search("搜索已有分支", target.Query, v => Update(() => target.Query = v), "destinationSearch"),
                            matches.Length == 0
                                ? T("没有匹配的分支，可直接输入分支名。", "small muted wrap")
                                : ListBox(
                                    "picker branchPicker",
                                    matches.Select(n => DropdownChoice(n, target.Branch == n, () => SelectBranchName(n), Icon(Graphic("branch"), 14, "muted"), "remoteChoiceRow"))
                                )
                        ),
                    "grow"
                )
            )
        );
    }

    string PreferredRemote(LocalRef? local) =>
        local?.TracksRemote == true && data!.Remotes.Contains(local.Remote) ? local.Remote
        : data!.Remotes.Contains("origin") ? "origin"
        : data.Remotes.FirstOrDefault() ?? "";

    void PullDialog(RemoteRef? selectedRemote = null)
    {
        var s = data!;
        if (!s.LocalRefs.TryGetValue(s.Branch, out var local) || s.Head == null)
        {
            Update(() => error = "请先检出本地分支。");
            return;
        }
        bool localTracking = selectedRemote == null && local.Remote == "." && local.RemoteBranch.StartsWith("refs/heads/");
        var target = new Destination(
            selectedRemote?.Remote ?? (localTracking ? "." : PreferredRemote(local)),
            selectedRemote?.Name ?? (local.TracksRemote || localTracking ? local.RemoteBranch[11..] : s.Branch)
        );
        if (target.Remote == "")
        {
            RemoteEditor(null);
            return;
        }
        var source = repo!;
        var previous = prefs.RepositoryPull(source.Root);
        var initial = prefs.PullFor(source.Root);
        var mode = initial;
        bool stash = prefs.Sync.AutoStash,
            remember = false;
        Node Content() =>
            Box(
                "form opForm",
                Box("column planRefs", FlowRef("拉取到", s.Branch, s.Head)),
                TargetFields(target, () => error = null, true),
                Box(
                    "column opFields",
                    Box("line", T("拉取方式", "strong small"), Gap(), T((previous == null ? "全局默认" : "本仓库默认") + " · " + PullLabel(initial), "small muted")),
                    UpdateMethods(mode, v =>
                    {
                        mode = v;
                        error = null;
                    }),
                    T(UpdateHint(mode), "small muted wrap")
                ),
                Box(
                    "column opChecks",
                    Option("pullStash", "自动储藏并恢复已跟踪文件的修改", stash, () => Update(() => stash = !stash)),
                    Option("rememberPull", "拉取成功后，将所选方式设为本仓库默认值", remember, () => Update(() => remember = !remember))
                )
            );
        Show("拉取分支", Content, "拉取", () =>
        {
            if (source != repo)
                throw new InvalidOperationException("仓库已切换，请重新确认拉取目标。");
            if (remember && failedSettings)
                throw new InvalidOperationException("无法保存设置。请取消勾选记住拉取方式后重试。");
            bool prune = prefs.Sync.Prune;
            string remote = target.Remote,
                branch = target.Branch.Trim();
            StartTransfer(source.Root, "拉取", async (job, ct) =>
            {
                await source.Pull(s.Branch, s.Head, remote, branch, mode, stash, ct, prune);
                var current = await source.ReadWorkspace(ct);
                if (current.Changes.Any(c => c.Conflict))
                {
                    job.Warning = true;
                    return "拉取遇到冲突，请在工作区处理";
                }
                string result = current.Head == s.Head ? "当前分支已包含来源提交" : "拉取成功";
                if (!remember || previous == mode || !IsMounted || prefs.RepositoryPull(source.Root) != previous)
                    return result;
                prefs.SetRepositoryPull(source.Root, mode);
                if (!SaveProfile())
                {
                    prefs.SetRepositoryPull(source.Root, previous);
                    job.Warning = true;
                    return result + "，默认拉取方式保存失败";
                }
                return result + " · 本仓库默认使用" + PullLabel(mode);
            });
            return Task.CompletedTask;
        });
    }

    void PushCurrent()
    {
        if (!data!.LocalRefs.TryGetValue(data.Branch, out var current))
        {
            Update(() => error = "请先检出有提交的本地分支。");
            return;
        }
        PushSelected(data.Branch, current, true);
    }

    void PushSelected(string name, LocalRef local, bool chooseLocal = false)
    {
        var s = data!;
        if (s.Remotes.Length == 0)
        {
            RemoteEditor(null);
            return;
        }
        Destination DefaultTarget() => new(PreferredRemote(local), local.TracksRemote ? local.RemoteBranch[11..] : name);
        var target = DefaultTarget();
        bool tracking = !local.TracksRemote,
            tags = false,
            check = prefs.Sync.CheckSubmodules,
            force = false;
        void ChangeTarget()
        {
            force = false;
            tracking = !local.TracksRemote;
            accept = "推送";
        }
        // Reset the push options without remounting the dialog and losing keyboard focus.
        void SelectLocal(string branch) =>
            Update(() =>
            {
                name = branch;
                local = s.LocalRefs[branch];
                target = DefaultTarget();
                tags = false;
                check = prefs.Sync.CheckSubmodules;
                error = null;
                ChangeTarget();
            });
        Node Content()
        {
            var known = target.Known(s);
            bool same = local.TracksRemote && target.Name == local.TrackingName;
            return Box(
                "form opForm",
                chooseLocal
                    ? DropdownField(
                        Dropdown.LocalBranch,
                        DropdownButton(
                            Dropdown.LocalBranch,
                            "localSource planRefs",
                            name,
                            T("本地分支", "tiny muted"),
                            local.Tip.Length >= 8 ? T(local.Tip[..8], "tiny mono muted") : null
                        ),
                        () =>
                            ListBox(
                                "picker branchPicker",
                                s.OrderedBranches.Select(b => DropdownChoice(b, b == name, () => SelectLocal(b), Icon(Graphic("branch"), 15, "muted"), "localOption"))
                            )
                    )
                    : Box("line planRefs", FlowRef("本地分支", name, local.Tip)),
                TargetFields(target, ChangeTarget, false),
                Box(
                    "line targetInfo",
                    Icon(L.Cloud, 14, "muted"),
                    T(target.Name, "small wrap grow"),
                    known == null ? T("无本地跟踪记录", "tiny muted") : T(known.Tip[..8], "tiny mono muted")
                ),
                Box(
                    "column opChecks",
                    same ? null : Option("pushTrack", "将目标设为该本地分支的上游", tracking, () => Update(() => tracking = !tracking)),
                    Option("pushTags", "同时推送全部标签", tags, () => Update(() => tags = !tags)),
                    Option("pushCheck", "检查子模块提交是否已推送", check, () => Update(() => check = !check)),
                    known == null
                        ? null
                        : Option(
                            "pushForce",
                            "安全强推  (force-with-lease)",
                            force,
                            () =>
                                Update(() =>
                                {
                                    force = !force;
                                    accept = force ? "确认推送" : "推送";
                                }),
                            true
                        )
                ),
                force ? T("可能覆盖远程历史。远程分支发生变化时，Git 会拒绝推送。", "small error wrap")
                    : same && !tags && name == s.Branch ? PushPolicyHint()
                    : null
            );
        }
        Task Send(PushOptions options) => SendPush(options);
        Show("推送分支", Content, "推送", () =>
        {
            var lease = force ? target.Known(s) : null;
            var options = new PushOptions(name, target.Remote, target.Branch.Trim(), tracking, tags, check, lease, local.Tip);
            if (!force)
                return Send(options);
            if (lease == null)
                throw new InvalidOperationException("安全强推需要有效的远程跟踪记录，请先获取远程更新。");
            Show(
                "确认安全强推",
                () =>
                    Box(
                        "form",
                        Box("column planRefs", FlowRef("本地分支", name, local.Tip), FlowRef("远程目标", lease.FullName, lease.Tip, true)),
                        T("将使用本地分支替换远程分支的历史，其他成员的提交可能不再可见。", "error wrap small"),
                        tags ? T("本次还会推送全部标签。", "small wrap") : null
                    ),
                "安全强推",
                () => Send(options)
            );
            return Task.CompletedTask;
        });
    }

    async Task WithRefresh(Func<Task> action)
    {
        try
        {
            await action();
        }
        finally
        {
            await Refresh();
        }
    }
}
