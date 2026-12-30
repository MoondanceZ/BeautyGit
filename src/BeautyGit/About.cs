using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace BeautyGit;

public sealed partial class MainPage
{
    const string RepositoryUrl = "https://github.com/MoondanceZ/BeautyGit";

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

    Node AboutView(bool showDeviconNotice, Action toggleDeviconNotice)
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

        void CopyVersionInfo() => Run("复制版本信息", async () =>
            {
                var summary = $"BeautyGit {AppVersion}\n运行环境：{RuntimeSummary()}\n操作系统：{RuntimeInformation.OSDescription}";
                await Platform.Clipboard.SetTextAsync(summary);
                Notify(ToastKind.Success, "已复制版本信息");
            });

        void OpenGitHub()
        {
            try
            {
                Process.Start(new ProcessStartInfo(RepositoryUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Notify(ToastKind.Error, "无法打开浏览器：" + ex.Message);
            }
        }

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

        return Box(
            "column scroll grow appearance aboutPage",
            Box(
                "line aboutHero",
                Logo("brand", 42),
                Box(
                    "column grow aboutIdentity",
                    Box("line aboutTitleRow", T("BeautyGit", "strong aboutAppName"), T(AppVersion, "tiny mono aboutVersion")),
                    T("基于 .NET 10 与 AwAUI 构建的 Windows 轻量级原生 Git 客户端", "small muted wrap"),
                    T(RuntimeSummary(), "tiny muted")
                ),
                Box("line aboutHeroActions", Btn("复制版本", CopyVersionInfo, L.Copy, "outline copyVersionInfo"), Btn("GitHub", OpenGitHub, L.ExternalLink, "outline openGitHub"))
            ),
            Box("column appearanceSection", T("开源技术与组件", "strong"), T("BeautyGit 基于以下开源项目与工具构建，感谢所有开源社区贡献者。", "small muted wrap"), list)
        );
    }
}
