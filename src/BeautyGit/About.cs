using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly string AppVersion = ResolveAppVersion();
    static readonly string DeviconLicenseText = ReadEmbeddedResource("DeviconNotice");

    static string ResolveAppVersion()
    {
        var asm = typeof(MainPage).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Trim();
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            if (plus > 0)
                info = info[..plus];
            return info.StartsWith('v') ? info : "v" + info;
        }
        var ver = asm.GetName().Version;
        if (ver != null)
            return $"v{ver.Major}.{ver.Minor}.{ver.Build}";
        return "v0.0.0-dev";
    }

    static string ReadEmbeddedResource(string logicalName)
    {
        using var stream = typeof(MainPage).Assembly.GetManifestResourceStream(logicalName);
        if (stream == null)
            return "";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }

    static string RuntimeSummary() => $"{RuntimeInformation.FrameworkDescription} · {RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";

    sealed class UpdateCheck
    {
        public CancellationTokenSource? Request;
        public ReleaseUpdate? Release;
        public string? Error;
        public bool Finished;

        public void Cancel()
        {
            var pending = Request;
            Request = null;
            pending?.Cancel();
        }
    }

    async Task CheckForUpdates(UpdateCheck state)
    {
        if (state.Request != null)
            return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        state.Request = request;
        state.Finished = false;
        Invalidate();
        ReleaseUpdate? release = null;
        string? failure = null;
        try
        {
            release = await new ReleaseChecker().Check(AppVersion, request.Token);
        }
        catch (OperationCanceledException)
        {
            failure = "检查更新超时，请稍后重试。";
        }
        catch (HttpRequestException ex)
        {
            failure = ex.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests
                ? "GitHub 暂时限制了访问，请稍后重试。"
                : "无法连接 GitHub，请检查网络后重试。";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            failure = "无法读取版本信息，请稍后重试或查看发布页。";
        }
        if (!IsMounted || state.Request != request || request.IsCancellationRequested)
            return;
        state.Request = null;
        state.Release = release;
        state.Error = failure;
        state.Finished = true;
        Invalidate();
    }

    void OpenGitHub(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Notify(ToastKind.Error, "无法打开浏览器：" + ex.Message);
        }
    }

    Node UpdateResult(UpdateCheck state)
    {
        var release = state.Release;
        var available = release?.IsNewer == true;
        var message = state.Error
            ?? (
                release == null ? "GitHub 上暂无正式版。"
                : available ? $"发现新版本 {release.Tag}"
                : $"当前无需更新，最新正式版为 {release.Tag}。"
            );
        var status = Box(
            "line aboutUpdateStatus",
            Icon(
                state.Error != null ? L.CircleAlert
                    : release == null ? L.Info
                    : available ? L.Package
                    : L.CircleCheck,
                16,
                state.Error != null ? "error"
                    : release == null ? "muted"
                    : "accent"
            ),
            T(message, "grow small wrap" + (available ? " strong" : "")),
            Btn(release == null ? "查看发布页" : "更新说明", () => OpenGitHub(release?.ReleaseUrl ?? ReleaseChecker.ReleasesUrl), L.ExternalLink, "flat aboutReleaseLink")
        );
        var result = Box("column aboutUpdate", status);
        if (release is { IsNewer: true })
        {
            var downloads = Box("line aboutDownloads");
            if (release.InstallerUrl is { } msi)
                downloads.Children.Add(Btn("下载 MSI 安装包", () => OpenGitHub(msi), L.Download, "primary downloadInstaller"));
            if (release.PortableUrl is { } zip)
                downloads.Children.Add(Btn("下载 ZIP 便携版", () => OpenGitHub(zip), L.Download, "outline downloadPortable"));
            result.Children.Add(downloads.Children.Count > 0 ? downloads : T("安装包暂未就绪，请稍后再试。", "small muted wrap"));
        }
        return result;
    }

    Node AboutView(UpdateCheck updates, bool showDeviconNotice, Action toggleDeviconNotice)
    {
        (string Name, string License, string Description, bool HasNotice)[] stacks =
        [
            (".NET 10 / Native AOT", "MIT", "跨平台运行时与 Windows x64 原生单文件编译", false),
            ("AwAUI 0.3.32", "桌面界面框架", "提供原生渲染、布局与控件系统（AwAUI.Desktop.App）", false),
            ("Lucide Icons", "ISC", "简洁统一的矢量界面图标库（AwAUI.Icons.Lucide 0.3.32）", false),
            ("Devicon 2.18.0", "MIT", "仓库编程语言与框架技术栈图标", true),
            ("Git", "GPLv2", "底层版本控制引擎，直接调用本机安装的 Git", false),
            ("WiX Toolset 5", "Ms-RL", "Windows MSI 安装包打包与升级目录记忆支持", false),
        ];

        Node StackRow((string Name, string License, string Description, bool HasNotice) item)
        {
            var row = Box(
                "line displayRow aboutStackRow",
                Box(
                    "column grow aboutStackInfo",
                    Box("line aboutStackHead", T(item.Name, "medium"), T(item.License, "tiny aboutLicense")),
                    T(item.Description, "small muted wrap")
                ),
                item.HasNotice && DeviconLicenseText.Length > 0 ? Btn(showDeviconNotice ? "收起许可" : "查看许可", toggleDeviconNotice, null, "flat aboutLicenseToggle") : null
            );
            return row;
        }

        var list = Box("column displayCard aboutStacks");
        foreach (var item in stacks)
        {
            list.Children.Add(StackRow(item));
            if (item.HasNotice && showDeviconNotice && DeviconLicenseText.Length > 0)
                list.Children.Add(Box("column aboutNoticeBox", T(DeviconLicenseText, "tiny mono wrap selectable")));
        }

        var checking = updates.Request != null;
        var check = Hit(
            "btn outline checkUpdates" + (checking ? " checkingUpdates" : ""),
            () => _ = CheckForUpdates(updates),
            checking ? Icon(L.LoaderCircle, 16, "actionRing") : Icon(L.RefreshCw, 16),
            T(checking ? "检查中…" : "检查更新")
        );
        check.AriaDisabled = checking;
        return Box(
            "column scroll grow appearance aboutPage",
            Box(
                "column aboutHero",
                Box(
                    "line aboutHeroMain",
                    Logo("brand", 42),
                    Box(
                        "column grow aboutIdentity",
                        Box("line aboutTitleRow", T("BeautyGit", "strong aboutAppName"), T(AppVersion, "tiny mono aboutVersion")),
                        T("基于 .NET 10 与 AwAUI 构建的 Windows 轻量级原生 Git 客户端", "small muted wrap"),
                        T(RuntimeSummary(), "tiny muted")
                    ),
                    Box("line aboutHeroActions", check, Btn("GitHub", () => OpenGitHub(ReleaseChecker.RepositoryUrl), L.ExternalLink, "outline openGitHub"))
                ),
                updates.Finished ? UpdateResult(updates) : null
            ),
            Box("column appearanceSection", T("开源技术与组件", "strong"), T("BeautyGit 基于以下开源项目与工具构建，感谢所有开源社区贡献者。", "small muted wrap"), list)
        );
    }
}
