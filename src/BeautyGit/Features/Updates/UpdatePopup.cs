namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly SvgDocument UpdateIcon = BranchIcon("M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M12 17V7m-4 4 4-4 4 4");
    static readonly SvgDocument UpdatePointer = Pointer("#fff", "#dfe3e8");
    static readonly SvgDocument DarkUpdatePointer = Pointer("#182233", "#384a62");
    static readonly SvgDocument BlackUpdatePointer = Pointer("#111111", "#393939");

    static SvgDocument Pointer(string fill, string line) =>
        SvgDocument.Parse($"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 18 18"><path d="M0 10 9 1l9 9" fill="{fill}" stroke="{line}" stroke-linejoin="round"/></svg>""");

    readonly Ref<Element> updateBadge = new();

    void CloseUpdatePopup()
    {
        if (updates.Popup)
            Update(() => updates.Popup = false);
    }

    void RemindLater(ReleaseUpdate release)
    {
        updates.DownloadError = null;
        prefs.UpdateReminder = new(release.Tag, DateTimeOffset.UtcNow.AddHours(24));
        if (!SaveProfile())
            Notify(ToastKind.Warning, Strings.ReminderSavedOnlyForThisSession);
        CloseUpdatePopup();
    }

    Node? UpdateBadge()
    {
        if (updates.Release is not { IsNewer: true } release)
            return null;
        if (!updates.Popup && !updates.Active && updates.DownloadError == null && prefs.UpdateReminder?.Hides(release.Tag, DateTimeOffset.UtcNow) == true)
            return null;

        var (icon, label) =
            updates.Preparing ? (L.LoaderCircle, Strings.UpdatePopupPreparing)
            : updates.Ready != null ? (L.RefreshCw, Strings.UpdatePopupRestartAndUpdate)
            : updates.Download != null ? (L.Download, updates.Progress.Verifying ? Strings.UpdatePopupVerifying : $"{updates.Progress.Percent}%")
            : updates.DownloadError != null ? (L.CircleAlert, Strings.UpdateFailed)
            : (UpdateIcon, Strings.UpdatePopupUpdateAvailable);
        var badge = Hit(
            "tool line updateBadge" + (updates.Popup ? " updateOpen" : ""),
            () =>
                Update(() =>
                {
                    expandedTrace = null;
                    updates.Popup = !updates.Popup;
                }),
            Icon(icon, 15, updates.Preparing ? "actionRing" : ""),
            T(label, "small medium")
        );
        badge.Ref = updateBadge;
        badge.AriaLabel = $"BeautyGit {release.Tag} · {label}";
        return badge;
    }

    Node UpdatePopup(ReleaseUpdate release)
    {
        var title =
            updates.Ready != null ? Strings.UpdateReady
            : updates.Download != null
                ? updates.Progress.Verifying ? Strings.UpdatePopupVerifying2
                    : Strings.UpdatePopupDownloading
            : updates.DownloadError != null ? Strings.UpdateFailed
            : Strings.NewVersionAvailable;
        var card = Box(
            "column updateCard",
            Icon(
                palette.Black ? BlackUpdatePointer
                    : palette.Dark ? DarkUpdatePointer
                    : UpdatePointer,
                18,
                "updatePointer"
            ),
            Box("line", T(title, "strong"), T(release.Tag, "tiny aboutVersion"), Gap(), Tool(L.X, Strings.Close, CloseUpdatePopup, "closeUpdate")),
            T(Strings.UpdatePopupCurrentVersion(AppVersion), "small muted")
        );
        var right = headerRef.Current!.BoundingRect.Right - updateBadge.Current!.BoundingRect.Right;
        card.Style = $"right:{(int)Math.Round(right)}px;width:{Math.Max(350, prefs.Fonts.UiSize * 25)}px";
        if (updates.Active)
            AddUpdateProgress(card);
        else
        {
            var package = InstalledEdition.Value ? release.Installer : release.Portable;
            if (updates.DownloadError is { } reason)
                card.Children.Add(T(reason, "small error wrap"));
            if (package == null)
                card.Children.Add(T(Strings.NoCompatibleUpdateForThisVersion, "small muted"));
            card.Children.Add(
                Box(
                    "line updateActions",
                    Hit("line releaseNotes", () => OpenGitHub(release.ReleaseUrl), T(Strings.ViewChanges, "small"), Icon(L.ExternalLink, 14)),
                    Gap(),
                    Btn(Strings.RemindLater, () => RemindLater(release), null, "outline remindLater"),
                    package == null ? null
                        : package.CanDownload
                            ? Btn(
                                updates.DownloadError == null ? Strings.DownloadUpdate : Strings.DownloadAgain,
                                () => _ = DownloadUpdate(package),
                                L.Download,
                                "primary startUpdate"
                            )
                        : Btn(Strings.ManualDownload, () => OpenGitHub(package.Url), L.ExternalLink, "primary manualUpdate")
                )
            );
        }
        card.Role = Role.Dialog;
        card.AriaLabel = $"{title} {release.Tag}";
        var layer = Box("branchMenuLayer updateLayer", card);
        layer.TabIndex = -1;
        layer.OnPointerDown = e =>
        {
            if (e.Target != e.CurrentTarget)
                return;
            e.PreventDefault();
            e.StopPropagation();
            CloseUpdatePopup();
        };
        return new AwAUI.Controls.Primitives.FocusScope
        {
            Active = true,
            Loop = true,
            Children = [layer],
            OnMountAutoFocus = e =>
            {
                e.PreventDefault();
                e.Container.Focus(new FocusOptions { PreventScroll = true, FocusVisible = false });
            },
        };
    }
}
