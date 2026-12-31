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

    void DetectGit(GitDraft draft) => Run("检测 Git 版本", () => draft.Detect(lifetime.Token));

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
        void Browse() => Run("选择 Git", async () =>
            {
                var files = await Platform.Files.OpenFilesAsync(new FilePickerOptions { Title = "选择 git.exe", AllowMultiple = false });
                if (files.FirstOrDefault()?.Path is not { Length: > 0 } path)
                    return;
                SetPath(path);
                await d.Detect(lifetime.Token);
            });
        void SetWorktreeDirectory(string value) => Change(() => d.Form.WorktreeDirectory = value);
        void BrowseWorktrees() => Run("选择工作树目录", async () =>
            {
                var folder = await Platform.Files.OpenFolderAsync(new FilePickerOptions { Title = "选择存放新工作树的目录" });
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
            "true" => "提交时将 CRLF 转为 LF，检出时转为 CRLF。",
            "input" => "提交时将 CRLF 转为 LF，检出时不转换。",
            _ => "不自动转换换行符。",
        };
        return Box(
            "column scroll grow gitSettings",
            Box(
                "column gitBlock",
                Box(
                    "line",
                    T("Git 安装路径", "strong"),
                    T("所有仓库", "tiny muted"),
                    Gap(),
                    T(d.Version == null ? "" : $"Git {d.Version}", "small accent"),
                    Btn("检测版本", () => DetectGit(d), L.RefreshCw, "flat testGit")
                ),
                Box(
                    "line",
                    Txt(d.Detected, d.Form.GitPath, SetPath, "gitPath"),
                    Btn("选择 git.exe", Browse, L.FolderOpen, "outline browseGit"),
                    Btn(
                        "使用系统 PATH",
                        () =>
                        {
                            SetPath("");
                            DetectGit(d);
                        },
                        null,
                        "outline useSystemGit"
                    )
                ),
                Option("ignoreCr", "对比文件时忽略 CRLF 与 LF 的差异", d.Form.IgnoreCrAtEol, () => Change(() => d.Form.IgnoreCrAtEol = !d.Form.IgnoreCrAtEol))
            ),
            Box(
                "column gitBlock repoConfig worktreeConfig",
                Box("line", T("工作树默认目录", "strong"), T("所有仓库", "tiny muted")),
                Box(
                    "line",
                    Txt(Repository.DefaultWorktreeDirectory, d.Form.WorktreeDirectory, SetWorktreeDirectory, "worktreeDirectory"),
                    Btn("选择目录", BrowseWorktrees, L.FolderOpen, "outline browseWorktrees"),
                    Btn("恢复默认", () => SetWorktreeDirectory(Repository.DefaultWorktreeDirectory), L.RotateCcw, "flat resetWorktrees")
                ),
                T("相对路径从主仓库根目录解析。仓库内的新工作树仅在本地忽略。", "small muted wrap")
            ),
            Box(
                "column gitBlock repoConfig globalIdentity",
                Box("line", T("全局提交身份", "strong"), T("默认用于所有仓库，也适用于其他 Git 客户端。", "tiny muted wrap grow")),
                d.OriginalGlobal == null
                    ? T(busy != "" ? "正在读取 Git 配置…" : "未能读取全局设置，请检查 Git 安装路径后重新检测。", "small muted wrap")
                    : Box(
                        "line gitIdentity",
                        IdentityField("用户名", "提交记录中显示的名字", d.Global.UserName, "globalUser", s => d.Global = d.Global with { UserName = s }),
                        IdentityField("邮箱", "name@example.com", d.Global.Email, "globalEmail", s => d.Global = d.Global with { Email = s })
                    ),
                clearing ? T("保存后会移除已清空的全局配置项。", "small error wrap") : null
            ),
            d.Original == null
                ? T("打开仓库后，可以单独设置该仓库的提交身份、换行转换和 HTTPS 证书验证。", "muted small wrap")
                : Box(
                    "column gitBlock repoConfig",
                    Box(
                        "line",
                        T("当前仓库", "strong"),
                        T(d.Source!.Name, "accent small grow"),
                        Box(
                            "line opMethods identityScope",
                            Strategy("inheritIdentity", "使用全局", !d.Custom, () => Change(() => d.Custom = false)),
                            Strategy("customIdentity", "单独设置", d.Custom, () => Change(() => d.Custom = true))
                        )
                    ),
                    d.Custom
                        ? Box(
                            "line gitIdentity",
                            IdentityField("仓库用户名", "留空使用全局用户名", d.Local.UserName, "repoUser", s => d.Local = d.Local with { UserName = s }),
                            IdentityField("仓库邮箱", "留空使用全局邮箱", d.Local.Email, "repoEmail", s => d.Local = d.Local with { Email = s })
                        )
                        : null,
                    Box(
                        "line identityPreview",
                        T("提交时使用", "small muted"),
                        T((preview.UserName ?? "未设置用户名") + "  <" + (preview.Email ?? "未设置邮箱") + ">", "small medium wrap grow")
                    ),
                    Field("自动换行转换", Box("line opMethods", Eol(null, "继承"), Eol("true", "TRUE"), Eol("input", "INPUT"), Eol("false", "FALSE"))),
                    T($"{d.Eol.ToUpperInvariant()} · {hint} 文件属性规则仍然生效。", "small muted wrap"),
                    Field("HTTPS 证书验证", Box("line opMethods", Verify(null, "继承"), Verify("true", "开启"), Verify("false", "关闭"))),
                    d.ConfirmationNeeded
                        ? Option("confirmInsecure", "我了解风险，关闭验证后无法确认服务器身份", d.ConfirmInsecure, () => Change(() => d.ConfirmInsecure = !d.ConfirmInsecure), true)
                        : T(d.Insecure ? "当前配置已关闭证书验证，建议开启。" : "当前配置会验证服务器证书。", d.Insecure ? "small error wrap" : "small muted wrap"),
                    !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_SSL_NO_VERIFY"))
                        ? T("检测到 GIT_SSL_NO_VERIFY 环境变量，可能覆盖仓库的证书验证设置。", "tiny error wrap")
                        : T("继承使用上级配置。地址专属设置和环境变量可能覆盖此处的选择。", "tiny muted wrap")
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
            (ExplorerMenuState.Outdated, true, _) => ("指向旧路径", "tiny error"),
            (ExplorerMenuState.Active, false, _) => ("保存后移除", "tiny muted"),
            (ExplorerMenuState.Active, true, _) => ("已启用", "tiny accent"),
            (ExplorerMenuState.Disabled, true, true) => ("未注册到系统", "tiny error"),
            _ => ("未启用", "tiny muted"),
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

        void Repair() => Run("更新右键菜单", () =>
            {
                var target = menu.Active ? menu.Normalize() : prefs.ExplorerMenu.Normalize();
                ExplorerContextMenu.Apply(target, CurrentExecutablePath);
                d.ExplorerStatus = ExplorerContextMenu.Inspect(CurrentExecutablePath);
                Notify(ToastKind.Success, stale ? "已更新为当前程序路径" : "已重新注册右键菜单");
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
                    Strategy("explorerSubmenu", "收进子菜单", menu.Submenu, () => SetMenu(menu with { Submenu = true })),
                    Strategy("explorerFlat", "直接平铺", !menu.Submenu, () => SetMenu(menu with { Submenu = false }))
                )
                : null;

        var headerToggle = Hit(
            "line grow explorerToggle explorerEnabled",
            ToggleEnabled,
            Icon(menu.Enabled ? OptionChecked : L.Square, 16, menu.Enabled ? "accent" : "muted"),
            T("在文件夹右键菜单中显示 BeautyGit", "small grow wrap")
        );
        headerToggle.AriaLabel = "在文件夹右键菜单中显示 BeautyGit";

        return Box(
            "column gitBlock repoConfig explorerConfig",
            Box(
                "line",
                T("文件资源管理器右键菜单", "strong"),
                T(badgeText, badgeClass + " explorerStatusBadge"),
                Gap(),
                menu.Active && (stale || missing) ? Btn(stale ? "更新为当前程序" : "重新注册", Repair, L.RefreshCw, "flat repairExplorer") : null
            ),
            Box(
                "column displayCard explorerCard",
                Box("line displayRow explorerHeaderRow", headerToggle, styleControl),
                menu.Enabled ? ActionRow("explorerOpen", ExplorerContextMenu.OpenLabel, "仅在 Git 仓库或工作树根目录显示", menu.ShowOpen, () => ToggleAction(true)) : null,
                menu.Enabled ? ActionRow("explorerClone", ExplorerContextMenu.CloneLabel, "在独立小窗中克隆并查看进度", menu.ShowClone, () => ToggleAction(false)) : null
            ),
            stale && status.RegisteredExecutable is { Length: > 0 } oldExe ? T("当前注册路径：" + oldExe, "tiny error wrap") : null,
            T(
                menu.Active && !(menu.ShowOpen && menu.ShowClone)
                    ? "仅勾选一项时自动单行显示，不额外折叠子菜单。仅写入当前用户，无需管理员权限。"
                    : "仅写入当前用户配置，无需管理员权限。Win10 显示在一级菜单，Win11 位于「显示更多选项」或经典右键菜单。",
                "tiny muted wrap"
            )
        );
    }
}
