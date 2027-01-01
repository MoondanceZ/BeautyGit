namespace BeautyGit;

public sealed partial class MainPage
{
    long saveVersion;
    Task pendingWrite = Task.CompletedTask;

    // Take a stable snapshot on the UI context after a burst of switches.
    // Disk work is serialized, including explicit saves and normal shutdown.
    async void SaveSoon()
    {
        if (failedSettings || lifetime.IsCancellationRequested)
            return;
        prefs.Session = CurrentSession();
        var version = ++saveVersion;
        try
        {
            await Task.Delay(280, lifetime.Token);
            if (version != saveVersion)
                return;
            try
            {
                await pendingWrite;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (version != saveVersion || lifetime.IsCancellationRequested)
                return;
            string json = prefs.Serialize(),
                path = SettingsPath;
            pendingWrite = Task.Run(() => Preferences.Write(json, path));
            await pendingWrite;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (version == saveVersion && IsMounted)
                NotifyError(Strings.CouldNotSaveSettings + ex.Message);
        }
    }

    void DrainNavigation()
    {
        ++saveVersion;
        try
        {
            pendingWrite.GetAwaiter().GetResult();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        pendingWrite = Task.CompletedTask;
    }
}
