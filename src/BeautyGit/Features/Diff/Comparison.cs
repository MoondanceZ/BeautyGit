namespace BeautyGit;

public sealed partial class MainPage
{
    void CompareBranch(string branch, string other, string label, bool remote = false) => CompareRefs(other, label, Repository.BranchReference(branch, remote), branch);

    void CompareRevision(HistoryTarget target, bool worktree = false) => CompareRefs(target.Head!, target.Branch, target.Id, target.Caption, worktree ? target : null);

    void CompareRefs(string other, string label, string reference, string branch, HistoryTarget? worktree = null) =>
        QueryRepository(async token =>
        {
            var repository = repo!;
            var comparison = worktree != null ? await repository.CompareWorkingTree(worktree, token) : await repository.CompareBranches(other, label, reference, branch, token);
            token.ThrowIfCancellationRequested();
            var heading =
                worktree != null ? Strings.CompareWithWorkingTree
                : reference == comparison.Right.Id ? Strings.CompareCommits
                : Strings.CompareBranches;
            ShowComparison(comparison, heading);
        });

    void ShowComparison(BranchComparison comparison, string heading, string? path = null)
    {
        var repository = repo!;
        var working = comparison.Left.WorkingTree || comparison.Right.WorkingTree;
        var expandedDiff = new DiffState();
        FileDelta? selectedFile = null;
        var search = "";
        string? diff = null;
        CancellationTokenSource? reading = null;
        var limit = 150;
        var hideFiles = false;
        bool Matches(FileDelta f) => Match(f.Path, search) || Match(f.Previous, search);
        // A slow diff must not replace the latest search result or block another file selection.
        async void SelectFile(FileDelta? file, bool filtering = false)
        {
            reading?.Cancel();
            selectedFile = file;
            diff = null;
            error = null;
            Invalidate();
            if (file == null)
                return;
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            reading = request;
            try
            {
                if (filtering)
                    await Task.Delay(130, request.Token);
                if (dialog != Content)
                    return;
                var text = await repository.FileComparison(comparison, file, request.Token);
                if (!request.IsCancellationRequested && dialog == Content)
                    diff = text;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!request.IsCancellationRequested && dialog == Content)
                    error = ex.Message;
            }
            finally
            {
                if (reading == request)
                    reading = null;
                if (IsMounted && dialog == Content)
                    Invalidate();
            }
        }
        void Filter(string value)
        {
            search = value;
            limit = 150;
            if (selectedFile != null && Matches(selectedFile))
                Invalidate();
            else
                SelectFile(comparison.Changes.Files.FirstOrDefault(Matches), true);
        }
        void Swap() =>
            QueryRepository(async token =>
            {
                var next = await repository.CompareBranches(comparison.Right, comparison.Left, token);
                token.ThrowIfCancellationRequested();
                if (dialog != Content)
                    return;
                var previous = selectedFile?.Previous ?? selectedFile?.Path;
                comparison = next;
                limit = 150;
                SelectFile(next.Changes.Files.FirstOrDefault(f => f.Path == previous && Matches(f)) ?? next.Changes.Files.FirstOrDefault(Matches));
            });
        void Export() => Run(Strings.ExportPatch, async () =>
            {
                var file = await Platform.Files.SaveFileAsync(
                    new FilePickerOptions
                    {
                        Title = Strings.ExportFullPatch,
                        SuggestedFileName = comparison.Left.Short + "-" + comparison.Right.Short + ".patch",
                        DefaultExtension = "patch",
                    }
                );
                if (file?.Path is { Length: > 0 } path)
                {
                    var snapshot = comparison;
                    Dismiss();
                    ExportRepository(path, () => repository.SaveComparison(snapshot, path, lifetime.Token));
                }
            });
        Node Side(ComparedRef item, int count)
        {
            var icon =
                item.WorkingTree ? L.FolderOpen
                : item.Reference.StartsWith("refs/remotes/") ? L.Cloud
                : item.Reference.StartsWith("refs/tags/") ? L.Tag
                : item.Reference == item.Id ? PickCommitIcon
                : Graphic("branch");
            return Box(
                "line compareRef grow",
                Icon(icon, 16, "accent"),
                T(item.Name, "strong grow wrap"),
                item.WorkingTree ? null : T(item.Short, "mono muted tiny"),
                working ? null : T(Strings.Unique(count), "count")
            );
        }
        Node FileRow(FileDelta file, int max)
        {
            var directory = Path.GetDirectoryName(file.Path)?.Replace('\\', '/') ?? "";
            var row = Hit(
                "line comparedFile" + (selectedFile == file ? " chosen" : ""),
                () => SelectFile(file),
                Box("deltaKind kind" + file.Status, T(file.Status.ToString(), "medium")),
                FileIcon(file.Path),
                Box(
                    "column grow",
                    T(Path.GetFileName(file.Path), "small medium wrap"),
                    file.Previous != null ? T(Strings.Was + file.Previous, "tiny muted wrap")
                        : directory.Length == 0 ? null
                        : T(directory, "tiny muted wrap")
                ),
                DeltaMeter(file, max)
            );
            row.Key = file.Path;
            row.AriaLabel = file.Path;
            return row;
        }
        Node Content()
        {
            var changes = comparison.Changes;
            var visible = search.Length == 0 ? changes.Files : changes.Files.Where(Matches).ToArray();
            var max = visible.Length == 0 ? 1 : Math.Max(1, visible.Max(f => f.Added + f.Deleted));
            var files = ListBox("column scroll grow comparedFiles", visible.Take(limit).Select(f => FileRow(f, max)));
            files.Key = comparison.Left.Id + search;
            if (visible.Length > limit)
                GrowAtEnd(files, () => limit += 150);
            var layout =
                changes.Files.Length == 0 ? " emptySheet"
                : hideFiles ? " expandedSheet"
                : "";
            return Box(
                "column compareSheet" + layout,
                Box(
                    "line compareTitle",
                    Icon(SwitchIcon, 19, "accent"),
                    T(heading, "headline"),
                    Gap(),
                    changes.Files.Length == 0 ? null : Btn(Strings.ExportPatch, Export, L.Download, "outline exportPatch"),
                    selectedFile == null ? null : Box("vline"),
                    selectedFile == null
                        ? null
                        : Tool(
                            hideFiles ? L.Minimize2 : L.Maximize2,
                            hideFiles ? Strings.ShowFiles : Strings.ExpandDiff,
                            () => Update(() => hideFiles = !hideFiles),
                            "zoomComparison"
                        ),
                    Tool(L.X, Strings.Close, Dismiss, "closeComparison")
                ),
                Box(
                    "line compareDirection",
                    Side(comparison.Left, comparison.LeftCount),
                    LabeledTool(SwitchIcon, Strings.Swap, Swap, "swapRefs", Strings.SwapComparisonSides),
                    Side(comparison.Right, comparison.RightCount)
                ),
                changes.Files.Length == 0
                    ? Box("empty grow", Icon(L.CircleCheck, 29, "accent"), T(Strings.BothVersionsHaveTheSameContent, "medium"))
                    : Box(
                        "body",
                        hideFiles
                            ? null
                            : Box(
                                "column compareFilesPane",
                                Box(
                                    "line deltaSummary",
                                    T(Strings.Files(visible.Length), "small strong grow"),
                                    T("+" + visible.Sum(f => f.Added), "addedText mono"),
                                    T("−" + visible.Sum(f => f.Deleted), "deletedText mono")
                                ),
                                Search(Strings.SearchFilesOrPaths, search, Filter, "compareSearch"),
                                visible.Length == 0 ? Box("empty grow", T(Strings.NoMatchingFiles, "small muted")) : files
                            ),
                        selectedFile == null || diff == null ? null : DiffView(FileVersion.At(comparison, selectedFile), diff, state: expandedDiff)
                    )
            );
        }
        Show(Strings.CompareBranches, Content, kind: DialogKind.Compare);
        SelectFile(comparison.Changes.Files.FirstOrDefault(f => f.Path == path) ?? comparison.Changes.Files.FirstOrDefault());
    }
}
