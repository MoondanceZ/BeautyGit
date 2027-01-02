namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument OptionChecked = BranchIcon("M6 3h12a3 3 0 0 1 3 3v12a3 3 0 0 1-3 3H6a3 3 0 0 1-3-3V6a3 3 0 0 1 3-3ZM7.5 12l3 3 6-6");

    static Node Option(string key, string label, bool active, Action toggle, bool danger = false, string? note = null, string noteClass = "tiny muted")
    {
        var css = "small wrap grow optionLabel" + (danger && active ? " error" : "");
        var text = note == null ? T(label, css) : new Text { Class = css, Children = [new TextNode(label), new Span("  " + note) { Class = noteClass }] };
        return Hit(
            "line opOption " + key + (danger ? " risky" : " regular"),
            toggle,
            Icon(active ? OptionChecked : L.Square, 16, active ? (danger ? "error" : "accent") : "muted"),
            text
        );
    }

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
        var branchOpen = dropdown == Dropdown.Destination;
        var matches = branchOpen ? candidates.Where(b => Match(b, target.Query)).ToArray() : [];
        return Box(
            "column opFields",
            Box("line opLabels", T(Strings.Remote, "small medium remoteLabel"), T(pulling ? Strings.SourceBranch : Strings.TargetBranch, "small medium")),
            Box(
                "line targetFields",
                RemoteField(Dropdown.Remote, s.Remotes, target.Remote, SelectRemote, "remoteField"),
                DropdownField(
                    Dropdown.Destination,
                    Box(
                        "line dropdownControl destinationInput",
                        Txt(
                            Strings.BranchName,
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
                            Strings.ExistingBranch,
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
                            Search(Strings.SearchBranches, target.Query, v => Update(() => target.Query = v), "destinationSearch"),
                            matches.Length == 0
                                ? T(Strings.NoMatchesEnterABranchName, "small muted wrap")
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

    void PullCurrent()
    {
        if (repo == null || data == null || WriteBlocked(repo.Root) || AwaitingReferences())
            return;
        if (data.CurrentPull() is not { } upstream)
        {
            PullDialog(unavailable: data.LocalRefs.GetValueOrDefault(data.Branch)?.Upstream.Length > 0);
            return;
        }
        StartPull(repo, data, upstream.Remote, upstream.RemoteBranch[11..], prefs.PullFor(repo.Root), prefs.Sync.AutoStash, requireUpstream: true);
    }

    void StartPull(Repository source, Snapshot s, string remote, string branch, PullMode mode, bool stash, bool requireUpstream = false)
    {
        var prune = prefs.Sync.Prune;
        StartTransfer(
            source.Root,
            Strings.SyncDialogsPull,
            async (job, ct) =>
            {
                try
                {
                    await source.Pull(s.Branch, s.Head!, remote, branch, mode, stash, ct, prune, requireUpstream);
                }
                catch (PullSourceUnavailableException)
                {
                    job.Warning = true;
                    job.Review = () =>
                    {
                        if (IsActiveTab(source.Root) && data?.Branch == s.Branch && data.Head == s.Head)
                            PullDialog(unavailable: true);
                        else
                            Notify(ToastKind.Warning, Strings.RepositoryChangedConfirmPullDestinationAgain, path: source.Root);
                    };
                    return Strings.PullSourceUnavailable;
                }
                var current = await source.ReadWorkspace(ct);
                if (current.Changes.Any(c => c.Conflict))
                {
                    job.Warning = true;
                    return Strings.ResolvePullConflictsInTheWorkingTree;
                }
                return current.Head == s.Head ? Strings.AlreadyUpToDate : Strings.PullSucceeded;
            },
            sync: SyncAction.Pull
        );
    }

    void PullDialog(RemoteRef? selectedRemote = null, bool unavailable = false)
    {
        var s = data!;
        if (!s.LocalRefs.TryGetValue(s.Branch, out var local) || s.Head == null)
        {
            Update(() => error = Strings.CheckOutALocalBranchFirst);
            return;
        }
        var localTracking = selectedRemote == null && local.Remote == "." && local.RemoteBranch.StartsWith("refs/heads/");
        var target = new Destination(
            selectedRemote?.Remote ?? (localTracking ? "." : PreferredRemote(local)),
            selectedRemote?.Name ?? (local.TracksRemote || localTracking ? local.RemoteBranch[11..] : s.Branch)
        );
        if (target.Remote == "")
        {
            RemoteEditor(null);
            return;
        }
        if (unavailable)
            target.Branch = "";
        var source = repo!;
        var previous = prefs.RepositoryPull(source.Root);
        var initial = prefs.PullFor(source.Root);
        var mode = initial;
        var stash = prefs.Sync.AutoStash;
        Node Content() =>
            Box(
                "form opForm",
                Box("column planRefs", FlowRef(Strings.SyncDialogsPullInto, s.Branch, s.Head)),
                unavailable && target.Branch.Length == 0 ? T(Strings.PullSourceUnavailable, "small wrap scopeWarning") : null,
                TargetFields(target, () => error = null, true),
                Box(
                    "column opFields",
                    Box(
                        "line",
                        T(Strings.SyncDialogsPullMethod, "strong small"),
                        Gap(),
                        T((previous == null ? Strings.GlobalDefault : Strings.RepoDefault) + " · " + PullLabel(initial), "small muted")
                    ),
                    UpdateMethods(mode, v =>
                    {
                        mode = v;
                        error = null;
                    }),
                    T(UpdateHint(mode), "small muted wrap")
                ),
                Option("pullStash", Strings.AutoStashAndRestoreTrackedChangesThis, stash, () => Update(() => stash = !stash))
            );
        Show(
            Strings.PullBranch,
            Content,
            Strings.SyncDialogsPull,
            () =>
            {
                if (source != repo)
                    throw new InvalidOperationException(Strings.RepositoryChangedConfirmPullDestinationAgain);
                StartPull(source, s, target.Remote, target.Branch.Trim(), mode, stash);
                return Task.CompletedTask;
            },
            () => !string.IsNullOrWhiteSpace(target.Branch),
            kind: DialogKind.Operation
        );
    }

    void PushCurrent()
    {
        if (!data!.LocalRefs.TryGetValue(data.Branch, out var current))
        {
            Update(() => error = Strings.CheckOutALocalBranchWithCommits);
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
            destructiveDialog = false;
            accept = Strings.TagActionsPush;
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
            var same = local.TracksRemote && target.Name == local.TrackingName;
            return Box(
                "form opForm",
                chooseLocal
                    ? DropdownField(
                        Dropdown.LocalBranch,
                        DropdownButton(
                            Dropdown.LocalBranch,
                            "localSource planRefs",
                            name,
                            T(Strings.IntegrationDialogsLocalBranch, "tiny muted"),
                            local.Tip.Length >= 8 ? T(local.Tip[..8], "tiny mono muted") : null
                        ),
                        () =>
                            ListBox(
                                "picker branchPicker",
                                s.OrderedBranches.Select(b => DropdownChoice(b, b == name, () => SelectLocal(b), Icon(Graphic("branch"), 15, "muted"), "localOption"))
                            )
                    )
                    : Box("line planRefs", FlowRef(Strings.IntegrationDialogsLocalBranch, name, local.Tip)),
                TargetFields(target, ChangeTarget, false),
                Box(
                    "line targetInfo",
                    Icon(L.Cloud, 14, "muted"),
                    T(target.Name, "small wrap grow"),
                    known == null ? T(Strings.NoLocalTrackingRef, "tiny muted") : T(known.Tip[..8], "tiny mono muted")
                ),
                Box(
                    "column opChecks",
                    same ? null : Option("pushTrack", Strings.SetDestinationAsUpstream, tracking, () => Update(() => tracking = !tracking)),
                    Option("pushTags", Strings.PushAllTags, tags, () => Update(() => tags = !tags)),
                    Option("pushCheck", Strings.CheckSubmoduleCommitsArePublished, check, () => Update(() => check = !check)),
                    known == null
                        ? null
                        : Option(
                            "pushForce",
                            Strings.ForcePushWithLease,
                            force,
                            () =>
                                Update(() =>
                                {
                                    force = !force;
                                    destructiveDialog = force;
                                    accept = force ? Strings.ForceWithLease : Strings.TagActionsPush;
                                }),
                            danger: true,
                            note: Strings.MayOverwriteRemoteHistoryGitRejectsThe
                        )
                )
            );
        }
        Show(
            Strings.PushBranch,
            Content,
            Strings.TagActionsPush,
            () =>
            {
                var lease = force ? target.Known(s) : null;
                if (force && lease == null)
                    throw new InvalidOperationException(Strings.ForceWithLeaseRequiresATrackingRef);
                return SendPush(new PushOptions(name, target.Remote, target.Branch.Trim(), tracking, tags, check, lease, local.Tip));
            },
            kind: DialogKind.Operation
        );
    }

    Task WithRefresh(Func<Task> action) => ChangeRepository(title, action);
}
