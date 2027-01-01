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

    readonly UpdateCheck updates = new();

    sealed class UpdateCheck
    {
        public DateTimeOffset NextCheck;
        public bool Automatic;
        public bool Popup;
        public CancellationTokenSource? Request;
        public ReleaseUpdate? Release;
        public string? Error;
        public bool Finished;
        public CancellationTokenSource? Download;
        public UpdateProgress Progress;
        public DownloadedUpdate? Ready;
        public string? DownloadError;
        public bool Preparing;
        public Process? Worker;
        public bool Active => Download != null || Ready != null;

        public void CancelCheck()
        {
            var pending = Request;
            Request = null;
            pending?.Cancel();
        }
    }

    async Task WatchUpdates(CancellationToken token)
    {
#if DEBUG
        // UI snapshots must not contact GitHub or depend on the latest public build.
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BEAUTYGIT_CAPTURE")))
            return;
#endif
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            while (!token.IsCancellationRequested)
            {
                PollUpdates();
                // Re-evaluate wall time after sleep and when a reminder expires.
                await Task.Delay(TimeSpan.FromMinutes(1), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    void PollUpdates()
    {
        var now = DateTimeOffset.UtcNow;
        if (prefs.UpdateReminder is { } reminder && now >= reminder.Until)
        {
            prefs.UpdateReminder = null;
            Invalidate();
        }
        if (!prefs.AutoCheckUpdates || failedSettings || updates.Popup || updates.Active || now < updates.NextCheck)
            return;
        _ = CheckForUpdates(automatic: true);
    }

    async Task CheckForUpdates(bool automatic = false)
    {
        var state = updates;
        if (state.Request != null || state.Active || lifetime.IsCancellationRequested)
            return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        state.NextCheck = DateTimeOffset.UtcNow.AddHours(1);
        state.Automatic = automatic;
        state.Request = request;
        if (!automatic)
            state.DownloadError = null;
        Invalidate();
        ReleaseUpdate? release = null;
        string? failure = null;
        try
        {
            release = await new ReleaseChecker().Check(AppVersion, request.Token);
        }
        catch (OperationCanceledException)
        {
            failure = Strings.UpdateCheckTimedOutTryAgainLater;
        }
        catch (HttpRequestException ex)
        {
            failure = ex.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests
                ? Strings.GitHubRateLimitReachedTryAgainLater
                : Strings.CannotReachGitHubCheckYourConnectionAnd;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            failure = Strings.CannotReadVersionInformationTryAgainOr;
        }
        if (!IsMounted || state.Request != request)
            return;
        state.Request = null;
        if (request.IsCancellationRequested)
            return;
        if (automatic && failure != null)
        {
            Invalidate();
            return;
        }
        if (failure == null)
        {
            if (release?.Tag != state.Release?.Tag)
            {
                state.DownloadError = null;
                state.Popup = false;
            }
            state.Release = release;
        }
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
            Notify(ToastKind.Error, Strings.CannotOpenBrowser + ex.Message);
        }
    }

    Node UpdateResult(UpdateCheck state)
    {
        var release = state.Release;
        if (state.Error == null && release is { IsNewer: true })
            return AvailableUpdate(release);
        var message = state.Error ?? (release == null ? Strings.NoStableReleaseOnGitHub : Strings.UpToDateLatestStableVersion(release.Tag));
        var status = Box(
            "line aboutUpdateStatus",
            Icon(
                state.Error != null ? L.CircleAlert
                    : release == null ? L.Info
                    : L.CircleCheck,
                16,
                state.Error != null ? "error"
                    : release == null ? "muted"
                    : "accent"
            ),
            T(message, "grow small wrap"),
            Btn(
                release == null ? Strings.ViewReleases : Strings.ReleaseNotes,
                () => OpenGitHub(release?.ReleaseUrl ?? ReleaseChecker.ReleasesUrl),
                L.ExternalLink,
                "flat aboutReleaseLink"
            )
        );
        return Box("column aboutUpdate", status);
    }

    Node AboutView(bool showDeviconNotice, Action toggleDeviconNotice, bool autoCheck, Action toggleAutoCheck)
    {
        (string Name, string License, string Description, bool HasNotice)[] stacks =
        [
            (".NET 10 / Native AOT", "MIT", Strings.CrossPlatformRuntimeAndNativeWindowsX64, false),
            ("AwAUI 0.3.32", Strings.DesktopUIFramework, Strings.NativeRenderingLayoutAndControlsAwAUIDesktop, false),
            ("Lucide Icons", "ISC", Strings.VectorInterfaceIconsAwAUIIconsLucide0, false),
            ("Devicon 2.18.0", "MIT", Strings.LanguageAndFrameworkIcons, true),
            ("Git", "GPLv2", Strings.VersionControlUsingTheInstalledGitExecutable, false),
            ("WiX Toolset 5", "Ms-RL", Strings.WindowsMSIPackagingAndInstallPathRetention, false),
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
                item.HasNotice && DeviconLicenseText.Length > 0
                    ? Btn(showDeviconNotice ? Strings.HideLicense : Strings.ViewLicense, toggleDeviconNotice, null, "flat aboutLicenseToggle")
                    : null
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
            () => _ = CheckForUpdates(),
            checking ? Icon(L.LoaderCircle, 16, "actionRing") : Icon(L.RefreshCw, 16),
            T(checking ? Strings.Checking : Strings.CheckForUpdates)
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
                        T(Strings.ALightweightNativeGitClientForWindows, "small muted wrap"),
                        T(RuntimeSummary(), "tiny muted")
                    ),
                    Box("line aboutHeroActions", updates.Active ? null : check, Btn("GitHub", () => OpenGitHub(ReleaseChecker.RepositoryUrl), L.ExternalLink, "outline openGitHub"))
                ),
                Option("autoCheckUpdates", Strings.CheckForUpdatesAutomatically, autoCheck, toggleAutoCheck),
                updates.Finished && !checking ? UpdateResult(updates) : null
            ),
            Box("column appearanceSection", T(Strings.OpenSourceComponents, "strong"), T(Strings.BeautyGitUsesTheFollowingOpenSourceTools, "small muted wrap"), list)
        );
    }
}
