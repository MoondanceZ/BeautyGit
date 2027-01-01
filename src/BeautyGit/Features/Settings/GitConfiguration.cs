namespace BeautyGit;

public sealed partial class MainPage
{
    sealed class GitDraft(Preferences form, Snapshot? state, Repository? source)
    {
        public readonly Repository? Source = source;
        public readonly Preferences Form = form;
        public readonly string Detected = GitInstallation.Discover();
        public readonly GitSettings? Original = state?.LocalConfig;
        public readonly GitSettings Inherited = state?.InheritedConfig ?? new();
        public GitSettings Local = state?.LocalConfig ?? new();
        public GitIdentity? OriginalGlobal;
        public GitIdentity Global = new();
        public bool Custom = state?.LocalConfig is { UserName: not null } or { Email: not null };
        public string? Version;
        public bool ConfirmInsecure;
        public ExplorerMenuStatus ExplorerStatus = ExplorerContextMenu.Inspect(CurrentExecutablePath);
        public string Eol => (Local.AutoCrlf == Original?.AutoCrlf ? state?.EffectiveConfig.AutoCrlf : Local.AutoCrlf) ?? Inherited.AutoCrlf ?? "false";
        public bool Insecure => ((Local.SslVerify == Original?.SslVerify ? state?.EffectiveConfig.SslVerify : Local.SslVerify) ?? Inherited.SslVerify) == "false";
        public bool ConfirmationNeeded => Insecure && Local.SslVerify != Original?.SslVerify;

        static string? Clean(string? value, string? original) =>
            value == original ? original
            : string.IsNullOrWhiteSpace(value) ? null
            : value.Trim();

        public GitSettings Normalized =>
            Local with
            {
                UserName = Custom ? Clean(Local.UserName, Original?.UserName) : null,
                Email = Custom ? Clean(Local.Email, Original?.Email) : null,
            };
        public GitIdentity Defaults => new(Clean(Global.UserName, OriginalGlobal?.UserName), Clean(Global.Email, OriginalGlobal?.Email));
        public bool GlobalChanged => OriginalGlobal != null && Defaults != OriginalGlobal;
        public bool ConfigChanged => GlobalChanged || Original != null && Normalized != Original;

        public GitDraft AfterSave(Preferences saved, Snapshot? refreshed)
        {
            var local = Normalized;
            var global = Defaults;
            var snapshot = refreshed ?? state;
            // Keep the written baseline even if the repository could not be reloaded.
            if (refreshed == null && state != null && local != Original)
                snapshot = state with { LocalConfig = local, EffectiveConfig = local };
            return new(saved, snapshot, Source)
            {
                Version = Version,
                Global = global,
                OriginalGlobal = OriginalGlobal == null ? null : global,
                ExplorerStatus = ExplorerContextMenu.Inspect(CurrentExecutablePath),
            };
        }

        public GitIdentity Preview()
        {
            var local = Normalized;
            var defaults = Defaults;
            // Includes and system settings can give this repository a different inherited value.
            var name = defaults.UserName == OriginalGlobal?.UserName ? Inherited.UserName ?? defaults.UserName : defaults.UserName;
            var mail = defaults.Email == OriginalGlobal?.Email ? Inherited.Email ?? defaults.Email : defaults.Email;
            return new(local.UserName ?? name, local.Email ?? mail);
        }

        public async Task Detect(CancellationToken token)
        {
            var path = Form.GitPath;
            var version = await GitInstallation.Version(path, token);
            if (Form.GitPath != path)
                return;
            Version = version;
            if (OriginalGlobal == null)
                Global = OriginalGlobal = await GitIdentity.ReadGlobal(token, path);
        }
    }

    void DetectGit(GitDraft draft) => Run(Strings.DetectGitVersion, () => draft.Detect(lifetime.Token));

    Node GitConfiguration(GitDraft d)
    {
        void Change(Action edit) =>
            Update(() =>
            {
                edit();
                error = null;
            });
        void SetPath(string value) =>
            Change(() =>
            {
                d.Form.GitPath = value;
                d.Version = null;
            });
        void Browse() => Run(Strings.ChooseGit, async () =>
            {
                var files = await Platform.Files.OpenFilesAsync(new FilePickerOptions { Title = Strings.SelectGitExe, AllowMultiple = false });
                if (files.FirstOrDefault()?.Path is not { Length: > 0 } path)
                    return;
                SetPath(path);
                await d.Detect(lifetime.Token);
            });
        void SetWorktreeDirectory(string value) => Change(() => d.Form.WorktreeDirectory = value);
        void BrowseWorktrees() => Run(Strings.ChooseWorktreeFolder, async () =>
            {
                var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = Strings.ChooseAFolderForNewWorktrees });
                if (folder?.Path is { Length: > 0 } path)
                    SetWorktreeDirectory(path);
            });
        Node IdentityField(string label, string hint, string? value, string key, Action<string> set) =>
            Box("column field grow " + key, T(label, "medium small"), Txt(hint, value ?? "", s => Change(() => set(s)), key));
        var preview = d.Preview();
        var clearing = d.OriginalGlobal != null && (d.OriginalGlobal.UserName != null && d.Defaults.UserName == null || d.OriginalGlobal.Email != null && d.Defaults.Email == null);
        Node Eol(string? value, string name) =>
            Strategy("gitEol" + (value ?? "Default"), name, d.Local.AutoCrlf == value, () => Change(() => d.Local = d.Local with { AutoCrlf = value }));
        Node Verify(string? value, string name) =>
            Strategy("gitSsl" + (value ?? "Default"), name, d.Local.SslVerify == value, () =>
                Change(() =>
                {
                    d.ConfirmInsecure = false;
                    d.Local = d.Local with { SslVerify = value };
                })
            );
        var hint = d.Eol switch
        {
            "true" => Strings.ConvertCRLFToLFOnCommitAnd,
            "input" => Strings.ConvertCRLFToLFOnCommitOnly,
            _ => Strings.DoNotConvertLineEndingsAutomatically,
        };
        return Box(
            "column scroll grow gitSettings",
            Box(
                "column gitBlock",
                Box(
                    "line",
                    T(Strings.GitPath, "strong"),
                    T(Strings.GitConfigurationAllRepos, "tiny muted"),
                    Gap(),
                    T(d.Version == null ? "" : $"Git {d.Version}", "small accent"),
                    Btn(Strings.CheckVersion, () => DetectGit(d), L.RefreshCw, "flat testGit")
                ),
                Box(
                    "line",
                    Txt(d.Detected, d.Form.GitPath, SetPath, "gitPath"),
                    Btn(Strings.SelectGitExe, Browse, L.FolderOpen, "outline browseGit"),
                    Btn(
                        Strings.UseSystemPATH,
                        () =>
                        {
                            SetPath("");
                            DetectGit(d);
                        },
                        null,
                        "outline useSystemGit"
                    )
                ),
                Option("ignoreCr", Strings.IgnoreCRLFVsLFInDiffs, d.Form.IgnoreCrAtEol, () => Change(() => d.Form.IgnoreCrAtEol = !d.Form.IgnoreCrAtEol))
            ),
            Box(
                "column gitBlock repoConfig worktreeConfig",
                Box("line", T(Strings.WorktreeFolder, "strong"), T(Strings.GitConfigurationAllRepos, "tiny muted")),
                Box(
                    "line",
                    Txt(Repository.DefaultWorktreeDirectory, d.Form.WorktreeDirectory, SetWorktreeDirectory, "worktreeDirectory"),
                    Btn(Strings.Browse, BrowseWorktrees, L.FolderOpen, "outline browseWorktrees"),
                    Btn(Strings.GitConfigurationReset, () => SetWorktreeDirectory(Repository.DefaultWorktreeDirectory), L.RotateCcw, "flat resetWorktrees")
                ),
                T(Strings.RelativePathsStartAtTheMainRepository, "small muted wrap")
            ),
            Box(
                "column gitBlock repoConfig globalIdentity",
                Box("line", T(Strings.GlobalIdentity, "strong"), T(Strings.AppliesToAllRepositoriesAndOtherGit, "tiny muted wrap grow")),
                d.OriginalGlobal == null
                    ? T(busy != "" ? Strings.ReadingGitSettings : Strings.CannotReadGlobalSettingsCheckTheGit, "small muted wrap")
                    : Box(
                        "line gitIdentity",
                        IdentityField(Strings.Name, Strings.CommitAuthorName, d.Global.UserName, "globalUser", s => d.Global = d.Global with { UserName = s }),
                        IdentityField(Strings.Email, "name@example.com", d.Global.Email, "globalEmail", s => d.Global = d.Global with { Email = s })
                    ),
                clearing ? T(Strings.ClearedGlobalValuesWillBeRemovedOn, "small error wrap") : null
            ),
            d.Original == null
                ? T(Strings.OpenARepositoryToConfigureItsIdentity, "muted small wrap")
                : Box(
                    "column gitBlock repoConfig",
                    Box(
                        "line",
                        T(Strings.CurrentRepository, "strong"),
                        T(d.Source!.Name, "accent small grow"),
                        Box(
                            "line opMethods identityScope",
                            Strategy("inheritIdentity", Strings.Global, !d.Custom, () => Change(() => d.Custom = false)),
                            Strategy("customIdentity", Strings.Override, d.Custom, () => Change(() => d.Custom = true))
                        )
                    ),
                    d.Custom
                        ? Box(
                            "line gitIdentity",
                            IdentityField(Strings.RepositoryName, Strings.LeaveBlankForGlobalName, d.Local.UserName, "repoUser", s => d.Local = d.Local with { UserName = s }),
                            IdentityField(Strings.RepositoryEmail, Strings.LeaveBlankForGlobalEmail, d.Local.Email, "repoEmail", s => d.Local = d.Local with { Email = s })
                        )
                        : null,
                    Box(
                        "line identityPreview",
                        T(Strings.CommitAs, "small muted"),
                        T((preview.UserName ?? Strings.NameNotSet) + "  <" + (preview.Email ?? Strings.EmailNotSet) + ">", "small medium wrap grow")
                    ),
                    Field(Strings.LineEndings, Box("line opMethods", Eol(null, Strings.Inherit), Eol("true", "TRUE"), Eol("input", "INPUT"), Eol("false", "FALSE"))),
                    T(Strings.AttributesStillApply(d.Eol.ToUpperInvariant(), hint), "small muted wrap"),
                    Field(Strings.HTTPSVerification, Box("line opMethods", Verify(null, Strings.Inherit), Verify("true", Strings.On), Verify("false", Strings.Close))),
                    d.ConfirmationNeeded
                        ? Option(
                            "confirmInsecure",
                            Strings.IUnderstandThatTurningThisOffPrevents,
                            d.ConfirmInsecure,
                            () => Change(() => d.ConfirmInsecure = !d.ConfirmInsecure),
                            true
                        )
                        : T(
                            d.Insecure ? Strings.CertificateVerificationIsOffEnablingItIs : Strings.ServerCertificatesAreVerified,
                            d.Insecure ? "small error wrap" : "small muted wrap"
                        ),
                    !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_SSL_NO_VERIFY"))
                        ? T(Strings.GITSSLNOVERIFYMayOverrideRepository, "tiny error wrap")
                        : T(Strings.InheritUsesParentSettingsURLSpecificSettings, "tiny muted wrap")
                ),
            OperatingSystem.IsWindows() ? ExplorerMenuSection(d, Change) : null
        );
    }

    Node ExplorerMenuSection(GitDraft d, Action<Action> change)
    {
        var menu = d.Form.ExplorerMenu;
        var status = d.ExplorerStatus;
        var savedActive = prefs.ExplorerMenu.Active;
        var stale = status.State == ExplorerMenuState.Outdated;
        var missing = savedActive && status.State == ExplorerMenuState.Disabled;
        var (badgeText, badgeClass) = (status.State, menu.Active, savedActive) switch
        {
            (ExplorerMenuState.Outdated, true, _) => (Strings.OldPath, "tiny error"),
            (ExplorerMenuState.Active, false, _) => (Strings.RemoveOnSave, "tiny muted"),
            (ExplorerMenuState.Active, true, _) => (Strings.Enabled, "tiny accent"),
            (ExplorerMenuState.Disabled, true, true) => (Strings.NotRegistered, "tiny error"),
            _ => (Strings.Disabled, "tiny muted"),
        };

        void SetMenu(ExplorerMenuPreferences next) => change(() => d.Form.ExplorerMenu = next);

        void ToggleEnabled() =>
            SetMenu(
                menu.Enabled ? menu with { Enabled = false }
                : menu.AnyAction ? menu with { Enabled = true }
                : new(true, menu.Submenu, true, true)
            );

        void ToggleAction(bool open)
        {
            var next = open ? menu with { ShowOpen = !menu.ShowOpen } : menu with { ShowClone = !menu.ShowClone };
            SetMenu(next.AnyAction ? next : next with { Enabled = false });
        }

        void Repair() => Run(Strings.UpdateContextMenu, () =>
            {
                var target = menu.Active ? menu.Normalize() : prefs.ExplorerMenu.Normalize();
                ExplorerContextMenu.Apply(target, CurrentExecutablePath);
                d.ExplorerStatus = ExplorerContextMenu.Inspect(CurrentExecutablePath);
                Notify(ToastKind.Success, stale ? Strings.UpdatedToTheCurrentExecutable : Strings.ContextMenuRegisteredAgain);
                return Task.CompletedTask;
            });

        Node ActionRow(string css, string label, string tag, bool active, Action toggle)
        {
            var row = Hit(
                "line displayRow displayToggle " + css,
                toggle,
                Icon(active ? OptionChecked : L.Square, 16, active ? "accent" : "muted"),
                T(label, "small grow wrap"),
                T(tag, "tiny muted")
            );
            row.AriaLabel = label;
            return row;
        }

        var styleControl =
            menu.Active && menu.ShowOpen && menu.ShowClone
                ? Box(
                    "line opMethods explorerStyleChoices",
                    Strategy("explorerSubmenu", Strings.Submenu, menu.Submenu, () => SetMenu(menu with { Submenu = true })),
                    Strategy("explorerFlat", Strings.Flat, !menu.Submenu, () => SetMenu(menu with { Submenu = false }))
                )
                : null;

        var headerToggle = Hit(
            "line grow explorerToggle explorerEnabled",
            ToggleEnabled,
            Icon(menu.Enabled ? OptionChecked : L.Square, 16, menu.Enabled ? "accent" : "muted"),
            T(Strings.ShowBeautyGitInFolderContextMenus, "small grow wrap")
        );
        headerToggle.AriaLabel = Strings.ShowBeautyGitInFolderContextMenus;

        return Box(
            "column gitBlock repoConfig explorerConfig",
            Box(
                "line",
                T(Strings.FileExplorerContextMenu, "strong"),
                T(badgeText, badgeClass + " explorerStatusBadge"),
                Gap(),
                menu.Active && (stale || missing) ? Btn(stale ? Strings.UseCurrentApp : Strings.ReRegister, Repair, L.RefreshCw, "flat repairExplorer") : null
            ),
            Box(
                "column displayCard explorerCard",
                Box("line displayRow explorerHeaderRow", headerToggle, styleControl),
                menu.Enabled ? ActionRow("explorerOpen", ExplorerContextMenu.OpenLabel, Strings.OnlyAtTheRootOfARepository, menu.ShowOpen, () => ToggleAction(true)) : null,
                menu.Enabled
                    ? ActionRow("explorerClone", ExplorerContextMenu.CloneLabel, Strings.CloneInASeparateWindowWithProgress, menu.ShowClone, () => ToggleAction(false))
                    : null
            ),
            stale && status.RegisteredExecutable is { Length: > 0 } oldExe ? T(Strings.RegisteredPath + oldExe, "tiny error wrap") : null,
            T(menu.Active && !(menu.ShowOpen && menu.ShowClone) ? Strings.ASingleItemIsShownDirectlyChanges : Strings.ForThisUserOnlyNoAdministratorAccess, "tiny muted wrap")
        );
    }
}
