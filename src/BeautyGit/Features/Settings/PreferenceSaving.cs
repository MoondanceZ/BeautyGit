namespace BeautyGit;

public sealed partial class MainPage
{
    async Task<(Snapshot? Refreshed, string? Warning)> SavePreferences(Preferences pending, GitDraft git, string sessionKey)
    {
        var original = git.Original;
        var next = git.Normalized;
        var localChanged = original != null && original != next;
        var defaults = git.Defaults;
        var globalChanged = git.GlobalChanged;
        var pathChanged = prefs.GitPath != pending.GitPath;
        var imagesChanged =
            prefs.AvatarSource != pending.AvatarSource
            || prefs.AvatarCacheDays != pending.AvatarCacheDays
            || prefs.AvatarStyle != pending.AvatarStyle
            || prefs.AvatarUrls != pending.AvatarUrls
            || prefs.Avatars != pending.Avatars
            || prefs.DetailAvatars != pending.DetailAvatars;
        var refresh = globalChanged || localChanged || pathChanged || pending.IgnoreCrAtEol != prefs.IgnoreCrAtEol;
        var timerChanged = pending.Sync.AutoFetch != prefs.Sync.AutoFetch || pending.Sync.FetchMinutes != prefs.Sync.FetchMinutes;
        var updateCheckChanged = pending.AutoCheckUpdates != prefs.AutoCheckUpdates;
        var previousGit = GitInstallation.Executable;
        var previousExplorer = prefs.ExplorerMenu.Normalize();
        var nextExplorer = pending.ExplorerMenu.Normalize();
        var explorerStatus = OperatingSystem.IsWindows() ? ExplorerContextMenu.Inspect(CurrentExecutablePath) : null;
        var explorerChanged = previousExplorer != nextExplorer;
        var syncExplorer =
            OperatingSystem.IsWindows()
            && (explorerChanged || (nextExplorer.Active && (explorerStatus?.State != ExplorerMenuState.Active || pending.UiLanguage != prefs.UiLanguage)));

        if ((pathChanged || globalChanged) && transfers.Any(t => t.Running) || localChanged && git.Source != null && WriteBlocked(git.Source.Root))
            throw new InvalidOperationException(Strings.WaitForRelatedTasksToFinishBefore);
        if (globalChanged)
            defaults.Validate(git.OriginalGlobal!);
        bool wroteLocal = false,
            wroteGlobal = false,
            wroteExplorer = false,
            savingProfile = false;
        try
        {
            if (pathChanged)
                GitInstallation.Use(pending.GitPath);
            if (localChanged)
            {
                await git.Source!.SaveGitSettings(original!, next, lifetime.Token);
                wroteLocal = true;
            }
            if (globalChanged)
            {
                await GitIdentity.SaveGlobal(git.OriginalGlobal!, defaults, lifetime.Token);
                wroteGlobal = true;
            }
            if (syncExplorer)
            {
                ExplorerContextMenu.Apply(nextExplorer, CurrentExecutablePath);
                wroteExplorer = true;
            }
            savingProfile = true;
            DrainNavigation();
            prefs.SaveSettings(pending, CurrentSession(), SettingsPath);
        }
        catch (Exception failure)
        {
            // Each scope checks for intervening edits before restoring its old values.
            var issues = new List<string>();
            try
            {
                if (wroteExplorer)
                {
                    var restoreExe = explorerStatus?.RegisteredExecutable ?? CurrentExecutablePath;
                    try
                    {
                        UiLocale.Use(prefs.UiLanguage);
                        ExplorerContextMenu.Apply(explorerStatus?.State == ExplorerMenuState.Disabled ? new() : previousExplorer, restoreExe);
                    }
                    finally
                    {
                        UiLocale.Use(pending.UiLanguage);
                    }
                }
            }
            catch (Exception ex)
            {
                issues.Add(Strings.ContextMenu + ex.Message);
            }
            try
            {
                if (wroteGlobal)
                    await GitIdentity.SaveGlobal(defaults, git.OriginalGlobal!);
            }
            catch (Exception ex)
            {
                issues.Add(Strings.GlobalSettings + ex.Message);
            }
            try
            {
                if (wroteLocal)
                    await git.Source!.SaveGitSettings(next, original!);
            }
            catch (Exception ex)
            {
                issues.Add(Strings.RepositorySettings + ex.Message);
            }
            if (pathChanged)
                GitInstallation.Use(previousGit);
            if (issues.Count > 0)
                throw new InvalidOperationException(Strings.SaveFailedReviewSettingsThatCouldNot + string.Join(" ", issues), failure);
            if (!savingProfile)
                throw;
            throw new IOException(Strings.CouldNotSaveSettings + failure.Message, failure);
        }
        apiKey = sessionKey;
        if (updateCheckChanged)
        {
            if (updates.Automatic)
                updates.CancelCheck();
            updates.NextCheck = DateTimeOffset.UtcNow;
            if (prefs.AutoCheckUpdates)
                PollUpdates();
        }
        if (imagesChanged)
            ResetPhotos();
        // Repository watchers cannot see a global config change outside the repository.
        if (globalChanged || pathChanged)
        {
            foreach (var activeRead in pendingTabs)
                _ = activeRead.Stop.CancelAsync();
            foreach (var tab in snapshots.ToArray())
                if (home || tab.Source != repo)
                    EvictSnapshot(tab.Source.Root);
        }
        if (repo != null)
            repo.IgnoreCrAtEol = prefs.IgnoreCrAtEol;
        if (timerChanged)
            ResetFetchTimer();
        if (!refresh || home)
            return (null, null);
        try
        {
            await Refresh();
            return (data, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (null, Strings.SettingsSavedRepositoryRefreshFailed + ex.Message);
        }
    }
}
