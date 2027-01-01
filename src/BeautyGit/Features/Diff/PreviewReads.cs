namespace BeautyGit;

public sealed partial class MainPage
{
    CancellationTokenSource? previewRead;
    string? pendingFile;
    bool pendingIndex;
    string? pendingDelta;

    void CancelPreview()
    {
        StopHover();
        var previous = previewRead;
        previewRead = null;
        pendingFile = pendingDelta = null;
        if (previous != null)
            _ = previous.CancelAsync();
    }

    // Reads never occupy the operation button lock. Only the latest request
    // belonging to the same view can publish data or report a failure.
    async void ReadView<T>(Func<Repository, CancellationToken, Task<T>> load, Action<T> display, Action? starting = null)
    {
        CancelTabNavigation();
        CancelPreview();
        var source = repo!;
        var section = page;
        var modal = dialog;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var ct = request.Token;
        previewRead = request;
        starting?.Invoke();
        Invalidate();
        bool Current() => IsMounted && !ct.IsCancellationRequested && previewRead == request && !home && source == repo && page == section && dialog == modal;
        try
        {
            var result = await Task.Run(() => load(source, ct), ct);
            if (Current())
                display(result);
        }
        catch (Exception ex)
        {
            if (Current())
                NotifyError(ex.Message);
        }
        finally
        {
            if (previewRead == request)
            {
                previewRead = null;
                pendingFile = pendingDelta = null;
                if (IsMounted)
                    Invalidate();
            }
        }
    }

    void ViewChange(Change file, bool index, bool zoom = false)
    {
        if (file.Conflict)
        {
            QueryRepository(token => PreviewChange(file, token: token));
            return;
        }
        var tab = ActiveSnapshot;
        var stamp = tab?.Watch.TrackPreview(file.Path) ?? -1;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        ReadDiff(
            new(file, index, null, null, repo!.IgnoreCrAtEol),
            result =>
            {
                if (tab != null)
                    tab.PreviewStamp = stamp;
                picked = file;
                patch = result.Source;
                stagedSide = index;
                mainDiff.Prepared = result;
                performance.Record(Strings.WorkingTreeDiff, started);
                closedGroups.Remove(index ? Strings.Staged : Strings.Unstaged);
                if (zoom)
                    focusDiff = true;
            },
            () =>
            {
                pendingFile = file.Path;
                pendingIndex = index;
            }
        );
    }

    void OpenWorkView() =>
        Update(() =>
        {
            CancelPreview();
            page = "work";
            checkWorkspace = true;
            SaveNavigation();
        });

    Node ReadingFile(string path) => Box("empty", Icon(L.LoaderCircle, 18, "actionRing muted"), T(Strings.Loading + Path.GetFileName(path), "muted small"));
}
