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
        var syncExplorer = OperatingSystem.IsWindows() && (explorerChanged || (nextExplorer.Active && explorerStatus?.State != ExplorerMenuState.Active));

        if ((pathChanged || globalChanged) && transfers.Any(t => t.Running) || localChanged && git.Source != null && WriteBlocked(git.Source.Root))
            throw new InvalidOperationException("请等相关仓库任务完成后再修改 Git 配置。");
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
                    ExplorerContextMenu.Apply(explorerStatus?.State == ExplorerMenuState.Disabled ? new() : previousExplorer, restoreExe);
                }
            }
            catch (Exception ex)
            {
                issues.Add("右键菜单：" + ex.Message);
            }
            try
            {
                if (wroteGlobal)
                    await GitIdentity.SaveGlobal(defaults, git.OriginalGlobal!);
            }
            catch (Exception ex)
            {
                issues.Add("全局配置：" + ex.Message);
            }
            try
            {
                if (wroteLocal)
                    await git.Source!.SaveGitSettings(next, original!);
            }
            catch (Exception ex)
            {
                issues.Add("仓库配置：" + ex.Message);
            }
            if (pathChanged)
                GitInstallation.Use(previousGit);
            if (issues.Count > 0)
                throw new InvalidOperationException("保存失败，请核对未能恢复的设置。" + string.Join(" ", issues), failure);
            if (!savingProfile)
                throw;
            throw new IOException("无法保存设置。" + failure.Message, failure);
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
            return (null, "设置已保存，但仓库刷新失败。" + ex.Message);
        }
    }
}
