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
                updates.DownloadError = Strings.DownloadTimedOutCheckYourConnectionAnd;
        }
        catch (Exception ex)
        {
            updates.DownloadError = ex switch
            {
                InvalidDataException => ex.Message,
                IOException or UnauthorizedAccessException => Strings.CannotSaveUpdateCheckDiskSpaceAnd,
                _ => Strings.DownloadFailedCheckYourConnectionAndRetry,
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
            Notify(ToastKind.Info, Strings.FinishTheCurrentOperationBeforeRestartingTo);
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
            updates.DownloadError = Strings.CouldNotPrepareUpdate + ex.Message;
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
            ready ? Strings.DownloadedAndVerified(release.Tag)
            : downloading ? (updates.Progress.Verifying ? Strings.Verifying : Strings.Downloading) + release.Tag
            : Strings.UpdateAvailable(release.Tag);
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
                Btn(Strings.ReleaseNotes, () => OpenGitHub(release.ReleaseUrl), L.ExternalLink, "flat aboutReleaseLink")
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
                    Btn(updates.DownloadError == null ? Strings.UpdateNow : Strings.DownloadAgain, () => _ = DownloadUpdate(asset), L.Download, "primary startUpdate"),
                    T($"{(asset.IsInstaller ? Strings.MSIInstaller : Strings.PortableZIP)} · {UpdateSize(asset.Size)}", "tiny muted grow"),
                    updates.DownloadError == null ? null : Btn(Strings.ManualDownload, () => OpenGitHub(asset.Url), L.ExternalLink, "flat aboutReleaseLink")
                )
            );
        }
        else
        {
            panel.Children.Add(T(Strings.NoAutomaticUpdateAvailableForThisVersion, "small muted wrap"));
            var manual = Box("line aboutDownloads");
            if (release.InstallerUrl is { } msi)
                manual.Children.Add(Btn(Strings.DownloadMSI, () => OpenGitHub(msi), L.Download, "outline downloadInstaller"));
            if (release.PortableUrl is { } zip)
                manual.Children.Add(Btn(Strings.DownloadPortableZIP, () => OpenGitHub(zip), L.Download, "outline downloadPortable"));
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
                    Btn(
                        updates.Preparing ? Strings.Preparing : Strings.RestartAndUpdate,
                        RestartForUpdate,
                        updates.Preparing ? L.LoaderCircle : L.RefreshCw,
                        "primary restartUpdate"
                    ),
                    updates.Preparing ? null : Btn(Strings.CancelUpdate, CancelUpdate, null, "flat cancelUpdate")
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
                Btn(Strings.Cancel, CancelUpdate, null, "outline cancelUpdate")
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
            failed ? Strings.UpdateFailed
            : updates.Preparing ? Strings.Preparing
            : ready ? Strings.RestartAndUpdate
            : progress.Verifying ? Strings.AppUpdatesVerifying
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
        link.AriaLabel = ready ? label : Strings.ShowUpdateProgress + label;
        return link;
    }
}
