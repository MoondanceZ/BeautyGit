namespace BeautyGit;

public sealed partial class MainPage
{
    // A summary and each subsequent file read are tied to one immutable pair or stash.
    sealed record FileSet(CommitDetail Detail, Func<FileDelta, CancellationToken, Task<string>> Read, BranchComparison? Pair = null, StashPreview? Stash = null);

    sealed class PreviewBrowser(MainPage owner)
    {
        CancellationTokenSource? reading;
        public FileSet? Files { get; private set; }
        public FileDelta? File { get; private set; }
        public string? Patch { get; private set; }
        public string? Failure { get; private set; }
        public int Limit = 120;
        public bool Ready => reading == null && Failure == null && Files != null && (File == null || Patch != null);

        public void Cancel()
        {
            if (reading != null)
                _ = reading.CancelAsync();
        }

        public async void Load(Func<CancellationToken, Task<FileSet>> get, string? prefer = null)
        {
            await Request(async ct =>
            {
                var files = await get(ct);
                ct.ThrowIfCancellationRequested();
                Files = files;
                File = files.Detail.Files.FirstOrDefault(f => f.Path == prefer) ?? files.Detail.Files.FirstOrDefault();
                if (File == null)
                    return;
                if (owner.IsMounted)
                    owner.Invalidate();
                await Read(ct);
            });
        }

        public void Select(FileDelta file)
        {
            File = file;
            Patch = null;
            _ = Request(Read);
        }

        async Task Read(CancellationToken ct)
        {
            var file = File!;
            var files = Files!;
            var tab = owner.ActiveSnapshot;
            var stamp = tab?.Watch.Version ?? -1;
            var key = new PreviewTarget(
                null,
                files.Stash?.Index == true,
                files.Pair?.Left.Id ?? files.Stash!.Entry.Id,
                file,
                owner.repo!.IgnoreCrAtEol,
                files.Pair?.Right.Id,
                files.Stash != null
            );
            var options = owner.DiffSettings;
            var prepared = tab?.FindPreview(key, stamp);
            if (prepared == null)
            {
                var text = await files.Read(file, ct);
                prepared = await Task.Run(() => options.Parse(file.Path, text, ct), ct);
                ct.ThrowIfCancellationRequested();
                if (tab != null && tab == owner.ActiveSnapshot)
                    tab.RememberPreview(key, stamp, prepared, PreviewBudget(owner.tabCacheBudget));
            }
            else
            {
                owner.performance.Skipped++;
                prepared = prepared.NewView();
            }
            ct.ThrowIfCancellationRequested();
            owner.mainDiff.Prepared = prepared;
            Patch = prepared.Source;
        }

        async Task Request(Func<CancellationToken, Task> task)
        {
            Cancel();
            Failure = null;
            using var request = CancellationTokenSource.CreateLinkedTokenSource(owner.lifetime.Token);
            reading = request;
            owner.Invalidate();
            try
            {
                await task(request.Token);
            }
            catch (Exception ex)
            {
                if (!request.IsCancellationRequested)
                    Failure = ex.Message;
            }
            finally
            {
                if (reading == request)
                    reading = null;
                if (!request.IsCancellationRequested && owner.IsMounted)
                    owner.Invalidate();
            }
        }
    }

    Node BrowseFiles(PreviewBrowser browser, string key, string empty, bool compact)
    {
        Node Info(string? problem) =>
            Box("empty grow", problem == null ? null : Icon(L.FileText, 23), T(problem ?? Strings.LoadingDiff, problem == null ? "small muted" : "small wrap error"));
        if (browser.Files is not { } files)
            return Info(browser.Failure);
        var changes = files.Detail;
        if (changes.Files.Length == 0)
            return Box("empty grow", Icon(L.CircleCheck, 24, "accent"), T(empty, "small muted"));
        Node Row(FileDelta file)
        {
            var folder = Path.GetDirectoryName(file.Path)?.Replace('\\', '/') ?? "";
            var secondary = file.Previous != null ? Strings.Was + file.Previous : folder;
            var untracked = file.Status == 'A' && files.Stash?.Untracked.Contains(file.Path) == true;
            var row = Hit(
                "line previewFile" + (file == browser.File ? " chosen" : ""),
                () => browser.Select(file),
                Box("deltaKind kind" + file.Status, T(untracked ? "?" : file.Status.ToString(), "medium")),
                FileIcon(file.Path),
                Box("column grow", T(Path.GetFileName(file.Path), "small medium wrap"), secondary == "" ? null : T(secondary, "tiny muted wrap")),
                compact ? null
                    : file.Binary ? T(Strings.Binary, "tiny muted")
                    : Box("line deltaNumbers", file.Added == 0 ? null : T("+" + file.Added, "addedText mono"), file.Deleted == 0 ? null : T("−" + file.Deleted, "deletedText mono"))
            );
            row.Key = file.Status + file.Path;
            row.AriaLabel = file.Path;
            return row;
        }
        var list = ListBox("scroll grow previewFiles", changes.Files.Take(browser.Limit).Select(Row));
        list.Key = key;
        TrackPanel(compact ? "pairFiles" : "stashFiles", list);
        if (changes.Files.Length > browser.Limit)
            GrowAtEnd(list, () => browser.Limit += 120);
        return Box(
            "body",
            Box(
                "browserPane" + (compact ? "" : " storedFiles"),
                Box(
                    "deltaSummary",
                    T(Strings.FilesChanged(changes.Files.Length), "small strong grow"),
                    T("+" + changes.Added, "addedText mono"),
                    T("−" + changes.Deleted, "deletedText mono")
                ),
                list
            ),
            browser.File == null || browser.Patch == null
                ? Info(browser.Failure)
                : DiffView(files.Pair != null ? FileVersion.At(files.Pair, browser.File) : FileVersion.At(files.Stash!, browser.File), browser.Patch)
        );
    }
}
