namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly Lazy<bool> InstalledEdition = new(() => UpdateInstaller.Installed(Environment.ProcessPath!));

    async Task DownloadUpdate(ReleaseAsset package)
    {
        if (updates.Active)
            return;
        // Pin the selected release for the lifetime of this download.
        updates.CancelCheck();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        updates.Download = request;
        updates.Error = null;
        updates.DownloadError = null;
        updates.Progress = new(0, package.Size, 0);
        Invalidate();
        var progress = new Progress<UpdateProgress>(value =>
        {
            if (IsMounted && updates.Download == request && !request.IsCancellationRequested)
                Update(() => updates.Progress = value);
        });
        try
        {
            var file = await new UpdateDownload().Download(package, progress, request.Token);
            if (request.IsCancellationRequested || !IsMounted)
                file.Dispose();
            else
                updates.Ready = file;
        }
        catch (OperationCanceledException)
        {
            if (!request.IsCancellationRequested)
                updates.DownloadError = "下载超时，请检查网络后重试。";
        }
        catch (Exception ex)
        {
            updates.DownloadError = ex switch
            {
                InvalidDataException => ex.Message,
                IOException or UnauthorizedAccessException => "无法保存更新包，请检查磁盘空间和写入权限。",
                _ => "下载失败，请检查网络后重试。",
            };
        }
        finally
        {
            updates.Download = null;
            if (IsMounted)
                Invalidate();
        }
    }

    void CancelUpdate()
    {
        if (updates.Preparing)
            return;
        updates.Download?.Cancel();
        updates.Ready?.Dispose();
        updates.Ready = null;
        Invalidate();
    }

    bool CanRestart()
    {
        if (busy != "" || transfers.Any(t => t.Running) || aiRequest != null || merge != null || (dialog != null && !InPreferences))
        {
            Notify(ToastKind.Info, "请先完成当前操作，再重启更新。");
            return false;
        }
        return !ProtectPreferences(RestartForUpdate);
    }

    void RestartForUpdate()
    {
        CloseUpdatePopup();
        if (updates.Ready is { } file && !updates.Preparing && CanRestart())
            _ = PrepareRestart(file);
    }

    async Task PrepareRestart(DownloadedUpdate file)
    {
        updates.Preparing = true;
        Invalidate();
        try
        {
            var worker = await UpdateInstaller.Prepare(file, lifetime.Token);
            if (!IsMounted || lifetime.IsCancellationRequested || !CanRestart())
            {
                await UpdateInstaller.Abort(worker, file.Id);
                if (!IsMounted)
                    file.Dispose();
                return;
            }
            updates.Worker = worker;
            HostWindow!.Close();
        }
        catch (Exception ex)
        {
            updates.Worker?.StandardInput.Close();
            updates.Worker?.Dispose();
            updates.Worker = null;
            file.Dispose();
            UpdateInstaller.Cleanup(file.Id);
            updates.Ready = null;
            updates.DownloadError = "无法准备更新。" + ex.Message;
        }
        finally
        {
            if (updates.Worker == null)
            {
                updates.Preparing = false;
                if (IsMounted)
                    Invalidate();
            }
        }
    }

    void CloseUpdates()
    {
        // Only a confirmed restart passes ownership to the helper. A normal close never installs an update.
        if (updates.Worker is { } worker)
        {
            using (worker)
            {
                try
                {
                    worker.StandardInput.WriteLine("install");
                    worker.StandardInput.Close();
                    return;
                }
                catch (IOException) { }
            }
        }
        updates.Ready?.Dispose();
    }

    void OpenUpdates()
    {
        if (InPreferences)
            showUpdates?.Invoke();
        else if (dialog == null)
            PreferencesPage(7);
    }

    static Node UpdateMeter(int percent, bool compact = false)
    {
        var fill = Box("meterFill updateFill");
        fill.Style = $"width:{percent}%";
        return Box(compact ? "meter updateMini" : "meter updateTrack", fill);
    }

    static string UpdateSize(double bytes) => bytes >= 1048576 ? $"{bytes / 1048576:F1} MB" : $"{bytes / 1024:F0} KB";

    Node AvailableUpdate(ReleaseUpdate release)
    {
        var asset = InstalledEdition.Value ? release.Installer : release.Portable;
        var downloading = updates.Download != null;
        var ready = updates.Ready != null;
        var title =
            ready ? $"{release.Tag} 已下载并通过校验"
            : downloading ? (updates.Progress.Verifying ? "正在校验 " : "正在下载 ") + release.Tag
            : $"发现新版本 {release.Tag}";
        var panel = Box(
            "column aboutUpdate",
            Box(
                "line aboutUpdateStatus",
                Icon(
                    ready ? L.CircleCheck
                        : downloading ? L.Download
                        : L.Package,
                    16,
                    "accent"
                ),
                T(title, "small strong grow wrap"),
                Btn("更新说明", () => OpenGitHub(release.ReleaseUrl), L.ExternalLink, "flat aboutReleaseLink")
            )
        );
        if (updates.Active)
            AddUpdateProgress(panel);
        else if (asset?.CanDownload == true)
        {
            if (updates.DownloadError != null)
                panel.Children.Add(T(updates.DownloadError, "small error wrap"));
            panel.Children.Add(
                Box(
                    "line aboutDownloads",
                    Btn(updates.DownloadError == null ? "立即更新" : "重新下载", () => _ = DownloadUpdate(asset), L.Download, "primary startUpdate"),
                    T($"{(asset.IsInstaller ? "MSI 安装版" : "ZIP 便携版")} · {UpdateSize(asset.Size)}", "tiny muted grow"),
                    updates.DownloadError == null ? null : Btn("手动下载", () => OpenGitHub(asset.Url), L.ExternalLink, "flat aboutReleaseLink")
                )
            );
        }
        else
        {
            panel.Children.Add(T("当前版本暂无可自动安装的更新包。", "small muted wrap"));
            var manual = Box("line aboutDownloads");
            if (release.InstallerUrl is { } msi)
                manual.Children.Add(Btn("下载 MSI 安装包", () => OpenGitHub(msi), L.Download, "outline downloadInstaller"));
            if (release.PortableUrl is { } zip)
                manual.Children.Add(Btn("下载 ZIP 便携版", () => OpenGitHub(zip), L.Download, "outline downloadPortable"));
            if (manual.Children.Count > 0)
                panel.Children.Add(manual);
        }
        return panel;
    }

    void AddUpdateProgress(Div panel)
    {
        if (updates.Ready != null)
        {
            panel.Children.Add(
                Box(
                    "line aboutDownloads",
                    Btn(updates.Preparing ? "准备中…" : "重启并更新", RestartForUpdate, updates.Preparing ? L.LoaderCircle : L.RefreshCw, "primary restartUpdate"),
                    updates.Preparing ? null : Btn("取消更新", CancelUpdate, null, "flat cancelUpdate")
                )
            );
            return;
        }
        var progress = updates.Progress;
        var speed = progress.BytesPerSecond > 0 ? $"{UpdateSize(progress.BytesPerSecond)}/s" : "";
        panel.Children.Add(UpdateMeter(progress.Percent));
        panel.Children.Add(
            Box(
                "line aboutDownloads",
                T($"{progress.Percent}%", "small strong accent"),
                T($"{UpdateSize(progress.Received)} / {UpdateSize(progress.Total)}", "tiny muted"),
                T(speed, "tiny muted grow"),
                Btn("取消", CancelUpdate, null, "outline cancelUpdate")
            )
        );
    }

    Node? UpdateFooter()
    {
        if (!updates.Active && updates.DownloadError == null)
            return null;
        var progress = updates.Progress;
        var ready = updates.Ready != null;
        var failed = updates.DownloadError != null;
        var label =
            failed ? "更新失败"
            : updates.Preparing ? "准备中…"
            : ready ? "重启并更新"
            : progress.Verifying ? "校验中…"
            : $"{progress.Percent}%";
        var link = Hit(
            "line footerUpdate " + (failed ? "error" : "accent"),
            ready ? RestartForUpdate : OpenUpdates,
            Icon(
                failed ? L.CircleAlert
                    : ready ? L.RefreshCw
                    : L.Download,
                14
            ),
            updates.Download == null ? null : UpdateMeter(progress.Percent, true),
            T(label, "tiny " + (failed ? "error" : "accent"))
        );
        link.AriaLabel = ready ? label : "查看更新进度 " + label;
        return link;
    }
}
