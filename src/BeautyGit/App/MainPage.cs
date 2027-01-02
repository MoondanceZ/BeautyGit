namespace BeautyGit;

public sealed partial class MainPage : Component
{
    internal static string SettingsPath => StartupProfile.SettingsPath;
    readonly Preferences prefs;
    readonly Projects projects;
    readonly List<string> tabs = [];
    readonly Dictionary<string, RepoSummary> summaries = new(Projects.Paths);
    readonly CancellationTokenSource lifetime = new();
    CancellationTokenSource? folderScan;
    readonly SemaphoreSlim scanners = new(3);
    readonly Dictionary<string, int> versions = new(Projects.Paths);
    string? error
    {
        get;
        set
        {
            field = value;
            if (value != null && IsMounted)
                NotifyError(value);
        }
    }
    string notice = "",
        busy = "",
        title = "",
        accept = "";
    bool showProgress;
    Func<Node>? dialog;
    Func<Node>? dialogFooter;
    Action? onDismiss;
    Action? dialogNext;
    Func<Task>? confirm;
    Func<bool>? canConfirm;
    Repository? repo;
    Snapshot? data;
    ProjectGroup? selectedGroup;
    bool home = true,
        ungroupedOnly,
        failedSettings;
    string query = "",
        filter = "",
        page = "history";
    int homeTab;
    static readonly string Sheet =
        Resource("BeautyGit.App.css")
        + "\n"
        + Resource("BeautyGit.History.css")
        + "\n"
        + Resource("BeautyGit.Settings.css")
        + "\n"
        + Resource("BeautyGit.Changes.css")
        + "\n"
        + Resource("BeautyGit.Operations.css")
        + "\n"
        + Resource("BeautyGit.PatchReader.css")
        + "\n"
        + Resource("BeautyGit.CommandLog.css")
        + "\n"
        + Resource("BeautyGit.Notifications.css")
        + "\n"
        + Resource("BeautyGit.Review.css")
        + "\n"
        + Resource("BeautyGit.ImagePreview.css")
        + "\n"
        + Resource("BeautyGit.LocalEditor.css")
        + "\n"
        + Resource("BeautyGit.Theme.css");
    protected override string? GlobalStyleSheet => Sheet;

    public MainPage()
    {
        var startup = StartupProfile.Take();
        prefs = startup.Settings;
        failedSettings = startup.Failed;
        error = startup.Error;
        projects = new(prefs);
        if (Program.StartPath != null || prefs.Session?.Paths is { Length: > 0 })
            PrepareSession(prefs.Session ?? TabSession.Empty);
    }

    protected override void OnMount()
    {
        HostWindow!.Host!.EnableSynchronizationContext();
        palette.Attach(HostWindow, OnSystemTheme);
        BindWindowChrome();
        Root!.LayoutCompleted += CheckPanelWidth;
        Root!.LayoutCompleted += UpdateFindViewport;
        Root.Input.PreviewKeyDown += PreviewShortcuts;
        Root!.LayoutCompleted += LayoutTabs;
        // The constructor can fail to read settings before notifications can render.
        var startupError = error;
#if DEBUG
        // Install the simulated pending read before a prepared session can resume.
        _ = Preview();
#endif
        if (startingSession != null)
        {
            restoringSession = true;
            Run(Strings.RestoringTabs, RestoreTabs);
        }
        else
            ScanRecentRepositories();
        if (startupError != null)
            NotifyError(startupError);
        StartSingleInstance();
        if (Program.PendingLaunchCommand is { } pendingCommand)
        {
            Program.PendingLaunchCommand = null;
            Root!.RequestAfterLayout(() => HandleLaunchCommand(pendingCommand));
        }
        _ = WatchInactiveTabs(lifetime.Token);
        _ = ReleaseStartupMemory(lifetime.Token);
        _ = WatchUpdates(lifetime.Token);
    }

    protected override void OnUnmount()
    {
        editor?.Close();
        palette.Detach(OnSystemTheme);
        UnbindWindowChrome();
        StopSingleInstance();
        Root!.LayoutCompleted -= CheckPanelWidth;
        Root!.LayoutCompleted -= UpdateFindViewport;
        Root.Input.PreviewKeyDown -= PreviewShortcuts;
        Root!.LayoutCompleted -= LayoutTabs;
        FlushDrafts();
        SaveNavigation(closing: true);
        StopWorkspaceWatch();
        lifetime.Cancel();
        CloseUpdates();
        foreach (var backup in discardBackups.Values)
            backup.Dispose();
        foreach (var item in snapshots)
            item.Close();
        snapshots.Clear();
    }

    Task Scan(string path) => Scan(path, null);

    async Task Scan(string path, Repository? known)
    {
        var id = versions.GetValueOrDefault(path) + 1;
        versions[path] = id;
        var token = lifetime.Token;
        try
        {
            await scanners.WaitAsync(token);
            RepoSummary summary;
            try
            {
                if (versions[path] != id)
                    return;
                if (known != null)
                {
                    var technology = await Task.Run(() => TechnologyDetector.Scan(known, token), token);
                    if (!summaries.TryGetValue(path, out var prior))
                        return;
                    summary = prior with { Technology = technology };
                }
                else
                    summary = await Task.Run(() => RepoSummary.Read(path, token), token);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                summary = new("—", 0, Technology.Empty, ex.Message);
            }
            finally
            {
                scanners.Release();
            }
            if (token.IsCancellationRequested || versions[path] != id)
                return;
            if (IsActiveTab(path) && data != null)
                summary = summary with { Branch = data.Branch, Changes = data.Changes.Length, Error = null };
            summaries[path] = summary;
            Invalidate();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    void Save() => SaveProfile();

    bool SaveProfile()
    {
        if (failedSettings || lifetime.IsCancellationRequested)
            return false;
        prefs.Session = CurrentSession();
        DrainNavigation();
        try
        {
            prefs.Save(SettingsPath);
            return true;
        }
        catch (Exception e)
        {
            error = Strings.CouldNotSaveSettings + e.Message;
            return false;
        }
    }

    void Update(Action edit, bool save = false)
    {
        edit();
        if (save)
            Save();
        Invalidate();
    }

    object? busyButton;
    static readonly object SaveSettingsKey = new();
    bool SavingSettings => ReferenceEquals(busyButton, SaveSettingsKey);

    async void Run(string message, Func<Task> action, object? button = null, bool readOnly = false, bool picking = false)
    {
        if (busy != "")
            return;
        if (!readOnly && !picking && !InPreferences && AwaitingReferences())
            return;
        if (!home && repo != null && WriteBlocked(repo.Root) && !readOnly && !InPreferences && (dialog == null || dialog != retryTransferDialog) && !picking)
        {
            Notify(ToastKind.Info, Strings.ThisRepositoryOrALinkedWorktreeIs);
            return;
        }
        CancelPreview();
        CancelTabNavigation();
        if (dialog != null && toasts.Find(t => t.Retry == (dialog, message)) is { } failure)
            RemoveToast(failure);
        if (branchLookup != null)
            _ = branchLookup.CancelAsync();
        using var finished = new CancellationTokenSource();
        _ = DelayedProgress(finished.Token);
        busy = message;
        recentCommand = null;
        expandedTrace = null;
        using var trace = foregroundTrace = TraceTask();
        busyButton = button;
        notice = "";
        error = null;
        Invalidate();
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            Notify(ToastKind.Info, Strings.Canceled);
        }
        catch (Exception e)
        {
            error = e.Message;
        }
        finally
        {
            finished.Cancel();
            if (trace.LastOperation != null)
                _ = RememberCommand(trace);
            foregroundTrace = null;
            busy = "";
            busyButton = null;
            showProgress = false;
            if (IsMounted)
                Invalidate();
        }
    }

    async Task DelayedProgress(CancellationToken ct)
    {
        try
        {
            await Task.Delay(450, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (IsMounted && !ct.IsCancellationRequested)
            Update(() => showProgress = true);
    }

    Func<bool>? hasDialogEdits;
    bool askDiscard;

    enum DialogKind
    {
        Standard,
        Preferences,
        Compare,
        FullPatch,
        CommandLog,
        Tasks,
        Reflog,
        Operation,
        Remote,
        Project,
        FileLog,
        Replay,
    }

    DialogKind dialogKind;
    bool destructiveDialog;

    void Show(
        string heading,
        Func<Node> view,
        string caption = "",
        Func<Task>? apply = null,
        Func<bool>? enabled = null,
        Func<Node>? footer = null,
        Action? returnTo = null,
        Func<bool>? hasEdits = null,
        Action? next = null,
        DialogKind kind = DialogKind.Standard,
        bool destructive = false
    )
    {
        if (apply != null && AwaitingReferences())
            return;
        if (ProtectPreferences(() => Show(heading, view, caption, apply, enabled, footer, returnTo, hasEdits, next, kind, destructive)))
            return;
        preferencesGuard = null;
        if (themeDraft != null)
            UiLocale.Use(prefs.UiLanguage);
        themeDraft = null;
        showUpdates = null;
        updates.Popup = false;
        // A shortcut can cover the hovered control without a pointer move.
        Root?.Input.UpdateHover(null, default);
        CancelTabNavigation();
        CancelPreview();
        dropdown = Dropdown.None;
        dialogKind = kind;
        destructiveDialog = destructive;
        title = heading;
        dialog = view;
        dialogFooter = footer;
        onDismiss = returnTo;
        hasDialogEdits = hasEdits;
        askDiscard = false;
        dialogExpanded = false;
        accept = caption;
        dialogNext = next;
        confirm = apply;
        canConfirm = enabled;
        error = null;
        Invalidate();
    }

    // Only user-initiated exits may need confirmation. A successful action closes directly.
    void RequestDismiss()
    {
        if (askDiscard || hasDialogEdits?.Invoke() == true)
            Update(() => askDiscard = !askDiscard);
        else
            Dismiss();
    }

    void Dismiss()
    {
        if (preferencesPrompt != null)
        {
            StayInPreferences();
            return;
        }
        if (ProtectPreferences())
            return;
        preferencesGuard = null;
        if (themeDraft != null)
            UiLocale.Use(prefs.UiLanguage);
        themeDraft = null;
        showUpdates = null;
        if (dialog != null && tabRead != null && openingTab == null)
            CancelTabNavigation();
        var previous = onDismiss;
        retryTransferDialog = null;
        dropdown = Dropdown.None;
        dialog = null;
        dialogFooter = null;
        onDismiss = null;
        hasDialogEdits = null;
        askDiscard = false;
        dialogExpanded = false;
        dialogNext = null;
        confirm = null;
        canConfirm = null;
        error = null;
        if (previous != null)
            previous();
        else
            Invalidate();
    }

    void Apply()
    {
        if (busy != "" || canConfirm?.Invoke() == false)
            return;
        // A selection opens the next dialog, which may start its own Run operation.
        if (dialogNext != null)
        {
            dialogNext();
            return;
        }
        if (confirm is not { } ok)
            return;
        Run(
            PendingCaption(accept),
            async () =>
            {
                await ok();
                if (confirm == ok)
                    Dismiss();
            },
            ok
        );
    }

    void Home(ProjectGroup? group = null, bool other = false)
    {
        if (LeaveDocument(() => Home(group, other)) || ProtectPreferences(() => Home(group, other)))
            return;
        if (InPreferences)
            Dismiss();
        RememberTab();
        CancelPreview();
        StopSearch();
        CancelTabNavigation();
        StopWorkspaceWatch();
        ReleaseExplorer();
        home = true;
        selectedGroup = group;
        ungroupedOnly = other;
        query = "";
        homeTab = 0;
        notice = "";
        error = null;
        FlushDrafts();
        SaveNavigation();
        Invalidate();
    }

    async Task Open(string path, string? restorePage = null, CancellationToken token = default)
    {
        if (removingWorktrees.Contains(path))
            throw new InvalidOperationException(Strings.WorktreeRemovalInProgressCannotOpenNow);
        if (LeaveDocument(() => SelectTab(path)) || ProtectPreferences(() => SelectTab(path)))
            return;
        if (InPreferences)
            Dismiss();
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!token.CanBeCanceled)
            token = lifetime.Token;
        else
        {
            openingTab = path;
            Invalidate();
        }
        var tab = await LoadTab(path, restorePage != null || prefs.Recent.Contains(path, Projects.Paths), token);
        var warm = snapshots.Contains(tab);
        var removing = removingWorktrees.Contains(tab.Source.Root);
        if ((token.IsCancellationRequested || removing) && !warm)
            tab.Watch.Dispose();
        if (removing)
            throw new InvalidOperationException(Strings.WorktreeRemovalInProgressCannotOpenNow);
        token.ThrowIfCancellationRequested();
        RememberTab();
        var next = tab.Source;
        next.IgnoreCrAtEol = prefs.IgnoreCrAtEol;
        var fresh = tab.State;
        var followExplorer = ExplorerVisible && data!.Worktrees.Any(t => !t.Current && Projects.Paths.Equals(t.Folder, next.Root));
        ClearAmend();
        if (!Projects.Paths.Equals(repo?.Root, next.Root))
        {
            ReleaseExplorer();
            FlushDrafts();
            RestoreDraft(next.Root);
            merge = null;
        }
        repo = next;
        data = fresh;
        home = false;
        filter = "";
        preferencesGuard = null;
        dialog = null;
        dropdown = Dropdown.None;
        if (!tabs.Contains(next.Root, Projects.Paths))
            tabs.Add(next.Root);
        if (restorePage == null || !prefs.Recent.Contains(next.Root, Projects.Paths))
            projects.Register(next.Root);
        if (restorePage == null && projects.For(next.Root) is { } group)
            group.Folded = false;
        ActivateSnapshot(tab);
        if (ExplorerVisible)
            ReloadExplorer();
        else if (followExplorer && fresh.Rebase == null && fresh.Pending == null && !fresh.Changes.Any(c => c.Conflict))
            ShowExplorer();
        revealTab = next.Root;
        restoringView = tabRead != null;
        await RestoreTab(tab, restorePage, token);
        token.ThrowIfCancellationRequested();
        SaveSoon();
        UpdateSummary(next, fresh);
        Root!.RequestAfterLayout(() =>
        {
            if (IsMounted && !home && repo == next)
                performance.Record(warm ? Strings.CachedFirstFrame : Strings.InitialFirstFrame, started);
        });
    }

    void RefreshCurrent()
    {
        if (editor != null)
        {
            ReloadExplorer();
            ReloadDocument(editor);
            return;
        }
        if (home)
            RunTabRead(Refresh);
        else
            RefreshTab(repo!.Root);
    }

    async Task Refresh(CancellationToken token = default)
    {
        if (!token.CanBeCanceled)
            token = lifetime.Token;
        if (home)
        {
            await Task.WhenAll(prefs.Recent.ToArray().Select(Scan));
            return;
        }
        var source = repo!;
        var active = snapshots.Find(t => t.Source == source);
        long version = active?.Watch.Version ?? 0,
            metadata = active?.Watch.MetadataVersion ?? 0;
        var fresh = await Task.Run(() => source.Load(token), token);
        token.ThrowIfCancellationRequested();
        if (ExplorerVisible)
            ReloadExplorer();
        var preserve =
            active != null
            && data?.Branch == fresh.Branch
            && data.Head == fresh.Head
            && merge == null
            && fresh.Rebase == null
            && fresh.Pending == null
            && !fresh.Changes.Any(c => c.Conflict)
            && !restoringView;
        if (active != null && snapshots.Count > 0 && snapshots[0] == active)
            active.AcceptSnapshot(fresh, version, metadata);
        statusUnavailable = false;
        if (amend && (fresh.Head != amendHead || fresh.Merging || fresh.Rebase != null))
            ClearAmend();
        if (preserve)
        {
            await RestoreAfterRefresh(active!, fresh, token);
            return;
        }
        data = fresh;
        ResetHistory();
        ResetStorage(true);
        if (page == "work" && merge == null)
            await PreviewChange(token: token);
        else
        {
            picked = null;
            patch = "";
        }
        token.ThrowIfCancellationRequested();
        UpdateSummary(source, data, true);
        if (page == "history")
            await SelectInitialHistory(token, waitForDetail: true);
    }

    async Task RestoreAfterRefresh(TabSnapshot tab, Snapshot fresh, CancellationToken token)
    {
        RememberTab();
        if (tabViews.TryGetValue(tab.Source.Root, out var view))
            view.Content = null;
        data = fresh;
        UpdateSummary(tab.Source, fresh);
        restoringView = tabRead != null;
        await RestoreTab(tab, page, token);
        token.ThrowIfCancellationRequested();
        if (InWork && picked == null)
            await PreviewChange(token: token);
    }

    async Task Pick()
    {
        var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = Strings.OpenGitRepository });
        if (folder?.Path is { Length: > 0 } path)
            RunTabRead(token => Open(path, token: token));
    }

    void AddProjectFolder() => Run(Strings.SelectProjectFolder, async () =>
        {
            var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = Strings.SelectTheParentFolderContainingGitRepositories });
            if (folder?.Path is { Length: > 0 } path)
                await ImportFolder(path);
        });

    void Rescan(string path) => Run(Strings.FindingGitRepositories, () => ImportFolder(path));

    Node Header()
    {
        var drag = new Div
        {
            Class = "drag",
            OnPointerDown = e =>
            {
                if (e.Button == PointerButtons.Left && e.ClickCount == 1)
                    HostWindow!.BeginDragMove();
            },
            OnDoubleClick = e =>
            {
                if (e.Button == PointerButtons.Left)
                    HostWindow!.ToggleMaximize();
            },
        };
        var maximized = HostWindow?.IsMaximized == true;
        var minBtn = Hit("windowBtn minBtn", () => HostWindow!.WindowState = WindowState.Minimized, Icon(L.Minus, 15));
        minBtn.AriaLabel = Strings.Minimize;
        var maxBtn = Hit("windowBtn maxBtn", () => HostWindow!.ToggleMaximize(), Icon(maximized ? RestoreWindowIcon : L.Square, 12));
        maxBtn.AriaLabel = maximized ? Strings.Restore : Strings.Maximize;
        maxBtn.Ref = maxButtonRef;
        var closeBtn = Hit("windowBtn quit", () => HostWindow!.Close(), Icon(L.X, 16));
        closeBtn.AriaLabel = Strings.Close;
        var top = Box(
            "top",
            Hit("word", () => Home(), Logo("brand", 30), T("BeautyGit", "brand")),
            Box("vline"),
            Tool(L.House, Strings.Repositories, () => Home(), home ? "on" : ""),
            TabStrip(),
            Tool(L.Plus, Strings.OpenRepository, () => Run(Strings.SelectRepository, Pick, picking: true)),
            drag,
            UpdateBadge(),
            Tool(L.RefreshCw, Strings.Refresh, RefreshCurrent),
            home ? RailToggle() : null,
            ThemeMenu(),
            Tool(L.Settings, Strings.Preferences, Settings),
            Box("vline"),
            Box("windowControls", minBtn, maxBtn, closeBtn)
        );
        top.Ref = headerRef;
        return top;
    }

    static Node ProgressCaption(string text) => Box("line footerProgress", Icon(L.LoaderCircle, 14, "actionRing accent"), T(text, "tiny accent progressText"));

    // Keep the active command inside the modal focus scope. The page footer
    // stays behind the veil, even when a slow command starts reporting progress.
    bool ShowDialogProgress => showProgress && dialog != null && !InPreferences && !askDiscard && dialogKind != DialogKind.Compare;

    Node Footer()
    {
        var updating = UpdateFooter();
        var status =
            ShowDialogProgress ? null
            : showProgress ? TaskStatus(foregroundTrace, busy)
            : openingTab != null && !tabs.Contains(openingTab, Projects.Paths) ? TaskStatus(openingTrace, Strings.OpeningRepository)
            : TransferStatus() ?? RecentCommandStatus() ?? (notice.Length > 0 ? T(notice, "tiny accent") : null);
        return Box(
            (status == null ? "foot" : "foot withStatus") + (updating == null ? "" : " withUpdate"),
            Icon(home ? L.Folder : Graphic("branch"), 14),
            home ? T(Strings.ProjectsRepositories(prefs.Projects.Count, prefs.Recent.Count), "tiny") : Hint(data!.Branch, T(data.Branch, "tiny statusRef")),
            !home && data?.Upstream is { } upstream ? Box("line", Box("vline"), Icon(L.Cloud, 14), Hint(upstream, T(upstream, "tiny statusRef"))) : null,
            status == null ? null : Box("line footerStatus", Box("vline"), status),
            folderScan != null ? Btn(Strings.StopScan, () => folderScan?.Cancel(), L.X, "flat cancelScan") : null,
            Gap(),
            updating,
            !home || transfers.Count > 0 ? Hit("line openCommandLog", ShowCommandLog, Icon(L.Terminal, 14), T(Strings.CommandLog, "tiny")) : null,
            Icon(L.CircleCheck, 14, "accent"),
            T("BeautyGit", "tiny")
        );
    }

    bool InPreferences => dialog != null && dialogKind == DialogKind.Preferences;

    readonly Ref<Element> dialogFrame = new();
    readonly Ref<Element> pickerFrame = new();

    static string PendingCaption(string caption)
    {
        if (caption == Strings.ConfirmDiscard)
            return Strings.Discarding;
        if (caption == Strings.StartRebase)
            return Strings.Rebasing;
        if (caption == Strings.ConfirmDelete || caption == Strings.ForceDelete)
            return Strings.Deleting;
        if (caption == Strings.SelectFolder)
            return Strings.Selecting;
        if (caption == Strings.ResumeTracking || caption == Strings.ResumeAllTracking)
            return Strings.ResumingTracking;
        return Strings.ProgressAction(caption);
    }

    static Div ActionProgress(string progress, bool loading = true) =>
        Box("line " + (loading ? "actionSpinner" : "actionSizer"), loading ? Icon(L.LoaderCircle, 14, "actionRing") : Box("ringSpace"), T(progress, "actionText"));

    // Both states use the progress label's natural width, including the
    // spinner. This keeps the button still even at custom font sizes.
    Div ActionButton(string caption, Action click, string css, object key, SvgDocument? icon = null, bool disabled = false)
    {
        var loading = Equals(busyButton, key);
        var progress = PendingCaption(caption);
        var button = Hit(
            "btn actionButton " + css + (loading ? " pendingAction" : ""),
            click,
            ActionProgress(progress, loading),
            loading ? null : Box("line buttonCaption", icon == null ? null : Icon(icon, 16), T(caption))
        );
        button.AriaLabel = loading ? progress : caption;
        button.AriaDisabled = disabled || busy != "";
        if (disabled)
            button.TabIndex = -1;
        return button;
    }

    Div DialogTask(string caption, Func<Task> action, SvgDocument? icon, string css, string? id = null)
    {
        var key = id ?? caption;
        return ActionButton(caption, () => Run(PendingCaption(caption), action, key), css, key, icon);
    }

    Node Overlay()
    {
        if (dialogKind is DialogKind.Compare or DialogKind.FullPatch)
            return DialogScope(dialog!());
        if (askDiscard)
        {
            var question = Strings.DiscardUnsavedChanges;
            var prompt = Box(
                "modal",
                Box("line modalHeader", Box("warningMark", Icon(L.TriangleAlert, 17)), T(question, "headline grow"), Tool(L.X, Strings.KeepEditing, RequestDismiss, "modalClose")),
                Box("modalBody", T(Strings.ClosingWillDiscardTheseEdits(title), "small wrap")),
                Box(
                    "line modalFooter",
                    Gap(),
                    Btn(Strings.KeepEditing, RequestDismiss, null, "outline cancelDialog"),
                    Btn(Strings.DiscardChanges, Dismiss, null, "destructive discardDialog")
                )
            );
            prompt.Ref = dialogFrame;
            prompt.Role = Role.AlertDialog;
            prompt.AriaLabel = question;
            prompt.TabIndex = -1;
            return DialogScope(prompt);
        }
        var destructive = destructiveDialog;
        var blocked = busy != "" || canConfirm?.Invoke() == false;
        var primaryKey = (object?)confirm ?? dialogNext;
        var primary =
            primaryKey == null
                ? null
                : ActionButton(
                    accept,
                    Apply,
                    blocked && !Equals(busyButton, primaryKey)
                        ? "inactive blockedAction"
                        : (destructive ? "destructive" : "primary") + (blocked ? " blockedAction" : " applyDialog"),
                    primaryKey,
                    disabled: blocked
                );
        var css = dialogKind switch
        {
            DialogKind.CommandLog => "modal commandDialog",
            DialogKind.Tasks => "modal syncDialog",
            DialogKind.Reflog => "modal refLogDialog",
            DialogKind.Operation or DialogKind.Remote => "modal opDialog",
            DialogKind.Project => "modal projectDialog",
            DialogKind.FileLog => "modal fileLogDialog",
            DialogKind.Replay => "modal replayDialog",
            _ => "modal",
        };
        var expandable = dialogKind == DialogKind.FileLog;
        if (expandable && dialogExpanded)
            css += " expandedDialog";
        var panel = Box(
            css,
            Box(
                "line modalHeader",
                dialogKind == DialogKind.CommandLog ? Box("logTitleIcon", Icon(L.Terminal, 17))
                    : dialogKind == DialogKind.Tasks ? Box("logTitleIcon", Icon(L.RefreshCw, 17))
                    : dialogKind == DialogKind.Reflog ? Box("logTitleIcon", Icon(L.Clock, 17))
                    : dialogKind == DialogKind.Remote ? Box("logTitleIcon", Icon(L.Cloud, 17))
                    : destructive ? Box("warningMark", Icon(L.TriangleAlert, 17))
                    : null,
                T(title, "headline grow wrap"),
                expandable
                    ? Tool(
                        dialogExpanded ? RestoreCodeIcon : FocusCodeIcon,
                        dialogExpanded ? Strings.RestoreSize : Strings.ExpandView,
                        () => Update(() => dialogExpanded = !dialogExpanded),
                        "modalExpand"
                    )
                    : null,
                Tool(L.X, Strings.Close, RequestDismiss, "modalClose")
            ),
            Box("modalBody", dialog!()),
            Box(
                "line modalFooter",
                dialogFooter?.Invoke(),
                ShowDialogProgress && foregroundTrace is { Revision: > 0 }
                    ? Box("line grow dialogProgress", TaskStatus(foregroundTrace, Strings.ExecutionLog, inDialog: true))
                    : Gap(),
                Btn(primary == null ? Strings.Close : Strings.Cancel, RequestDismiss, null, "outline cancelDialog"),
                primary
            )
        );
        panel.Ref = dialogFrame;
        panel.Role = destructive ? Role.AlertDialog : Role.Dialog;
        panel.AriaLabel = title;
        panel.TabIndex = -1;
        return DialogScope(panel);
    }

    // Loop through the modal, while still allowing a dropdown or a toast to take focus.
    Node DialogScope(Node panel) =>
        new AwAUI.Controls.Primitives.FocusScope
        {
            Key = askDiscard ? "discardDialog" : dialog,
            Active = true,
            Loop = true,
            Children = [Box("veil", panel)],
            OnMountAutoFocus = e =>
            {
                e.PreventDefault();
                var frame = e.Container;
                Root!.RequestAfterLayout(() =>
                {
                    if (!IsMounted || frame.Root != Root)
                        return;
                    var initial = dialogFrame.Current;
                    if (initial == null || initial.Role == Role.AlertDialog)
                        initial = Root.FocusManager.GetTabOrder(frame).FirstOrDefault(x => x.HasClass("cancelDialog") || x.HasClass("closeComparison"));
                    else if (pickerFrame.Current is { } picker && frame.IsInclusiveAncestorOf(picker))
                        initial = picker;
                    initial?.Focus(new FocusOptions { PreventScroll = true, FocusVisible = false });
                });
            },
        };

    protected override Node Build()
    {
        palette.Resolve(AppearanceSettings, HostWindow);
        MeasurePanels();
        visibleDiff = null;
        visiblePatch = null;
        // Keep the repository sidebar at the same depth when leaving settings.
        var restoringHome = restoringTabs && home;
        var showRail = !InPreferences && !restoringHome && RailVisible;
        var main = Box(
            palette.Frame,
            Header(),
            !home && merge == null && !InPreferences
                ? data!.Rebase is { } rebase
                    ? RebaseBar(rebase)
                    : Bar()
                : null,
            Box(
                "body",
                InPreferences
                        ? Box(
                            "body",
                            !home && merge == null ? RepositorySidebar() : null,
                            !home && merge == null ? Splitter(Panel.Branches) : null,
                            Box("prefsSurface grow", dialog!())
                        )
                    : restoringHome ? null
                    : home ? HomeView()
                    : merge != null ? MergeView()
                    : RepositoryView(),
                showRail ? Splitter(Panel.Projects) : null,
                showRail ? Rail() : null
            ),
            Footer(),
            dialog != null && !InPreferences ? Overlay() : preferencesPrompt?.Invoke(),
            LivePanel(),
            MenuVisible ? ContextPopup() : null,
            updates.Popup && updates.Release is { IsNewer: true } release ? UpdatePopup(release) : null,
            Notifications()
        );
        if (HostWindow?.UsesClientSideDecorations == true && HostWindow.IsMaximized != true)
        {
            foreach (var edge in Enum.GetValues<WindowResizeEdge>())
                main.Children.Add(new Div { Class = "resize " + edge, OnPointerDown = _ => HostWindow!.BeginDragResize(edge) });
        }
        main.Style = FrameStyle + $"--sidebar-width:{sidebarWidth}px;--projects-width:{projectsWidth}px;";
        BindFolderDrop(main);
        main.OnPointerDownCapture = e =>
        {
            lastInput = Environment.TickCount64;
            if (expandedTrace != null && !InLiveControl(e.Target))
                Update(() => expandedTrace = null);
            CloseOutsideDropdown(e.Target);
            if (e.Button is PointerButtons.X1 or PointerButtons.X2 && dialog == null && !home && page == "history")
            {
                e.StopPropagation();
                e.PreventDefault();
                Travel(e.Button == PointerButtons.X1 ? -1 : 1);
            }
        };
        main.OnFocusIn = e => CloseOutsideDropdown(e.Target);
        main.OnClickCapture = e =>
        {
            branchLookup?.Cancel();
            CloseOutsideDropdown(e.Target);
            if (busy == "" || updates.Popup || InLiveControl(e.Target) || e.Target != null && updateBadge.Current?.IsInclusiveAncestorOf(e.Target) == true)
                return;
            for (var node = e.Target; node != null; node = node.Parent)
                if (node.Classes.Contains("windowBtn") || node.Classes.Contains("cancelScan") || node.Classes.Contains("cancelAi") || node.HasClass("closeToast"))
                    return;
            e.PreventDefault();
            e.StopPropagation();
        };
        main.OnKeyDownCapture = e =>
        {
            lastInput = Environment.TickCount64;
            if (updates.Popup)
                return;
            if (expandedTrace != null && e.Key == "Escape")
            {
                e.PreventDefault();
                e.StopPropagation();
                Update(() => expandedTrace = null);
                return;
            }
            if ((InLiveControl(e.Target) || e.Target?.HasClass("updateBadge") == true) && e.Key is "Enter" or " ")
                return;
            if (panelDrag != null)
            {
                if (e.Key == "Escape")
                    EndPanelDrag(false);
                e.PreventDefault();
                e.StopPropagation();
                return;
            }
            if (tabPress != null)
            {
                if (e.Key == "Escape")
                {
                    suppressTabClick = true;
                    EndTabPress();
                }
                e.PreventDefault();
                e.StopPropagation();
                return;
            }
            if (MenuVisible)
            {
                BranchMenuKey(e);
                return;
            }
            if (dropdown != Dropdown.None && e.Key == "Escape" && !e.IsComposing)
            {
                e.PreventDefault();
                e.StopPropagation();
                Update(CloseDropdown);
                return;
            }
            if (e.Key == "Escape" && busy == "" && dialog == null && ActiveGeneration is { } ai)
            {
                e.PreventDefault();
                e.StopPropagation();
                ai.Stop.Cancel();
                return;
            }
            if (busy != "")
            {
                if (e.Target?.HasClass("closeToast") == true && e.Key is "Enter" or " ")
                    return;
                if (e.Key == "Escape")
                {
                    folderScan?.Cancel();
                    aiRequest?.Cancel();
                }
                e.PreventDefault();
                e.StopPropagation();
            }
            else if (e.DefaultPrevented)
                return;
            else if (dialog == null && !home && repo != null && TabShortcut(e, repo.Root))
                return;
            else
                branchLookup?.Cancel();
        };
        main.OnKeyDown = e =>
        {
            if (e.DefaultPrevented || e.IsComposing || updates.Popup)
                return;
            if (e.Key == "Escape" && dialog != null)
                RequestDismiss();
            else if (e.Key == "Escape" && !home && page == "history" && selectedCommits.Count >= 2)
                EndSelection();
            else if (e.Key == "F5" && dialog == null)
                RefreshCurrent();
        };
        return main;
    }
}
