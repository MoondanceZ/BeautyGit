namespace BeautyGit;

public sealed partial class MainPage
{
    static Node WorkNames(Change[] files, string[]? removed = null)
    {
        var deletions = removed?.ToHashSet() ?? [];
        return ListBox(
            "column scroll workNames",
            files.Select(f =>
                Box(
                    "line workName",
                    FileIcon(f.Path),
                    T(f.Path, "small grow wrap"),
                    deletions.Contains(f.Path) ? T(f.Index == '?' ? Strings.RecycleBin : Strings.Delete, "tiny error") : null
                )
            )
        );
    }

    string SideCaption(bool ours) =>
        data?.Rebase != null
            ? ours
                ? Strings.UseRebaseTarget
                : Strings.UseReplayedCommit
            : ours
                ? Strings.UseCurrentVersionOurs
                : Strings.UseIncomingVersionTheirs;

    void ReviewFiles(Change[] files, WorkAction action, bool wholeGroup = false) =>
        QueryRepository(async token =>
        {
            var source = repo!;
            var review = await source.ReviewWork(files, action, token);
            token.ThrowIfCancellationRequested();
            var trash = action == WorkAction.Discard && review.Removed.Length > 0;
            var onlyTrash = trash && review.Removed.Length == files.Length;
            var heading = action switch
            {
                WorkAction.Discard => wholeGroup ? Strings.DiscardAllUnstagedChanges
                : onlyTrash ? Strings.Recycle
                : Strings.DiscardUnstagedChanges,
                WorkAction.MarkResolved => Strings.MarkResolved,
                _ => SideCaption(action == WorkAction.Ours),
            };
            var detail = action switch
            {
                WorkAction.Discard => (onlyTrash ? "" : Strings.RestoreTrackedFilesFromTheIndexStaged)
                    + (trash ? Strings.UntrackedFilesWillMoveToTheRecycle : "")
                    + Strings.YouCanUndoTheLastDiscardDuring,
                WorkAction.MarkResolved => Strings.StageCurrentContentsOrDeletionsCheckThat,
                _ => Strings.OverwriteEditsWithTheEntireSelectedVersion + (review.Removed.Length > 0 ? Strings.FilesMissingFromThatVersionWillBe(review.Removed.Length) : ""),
            };
            var accept = action switch
            {
                WorkAction.Discard => onlyTrash ? Strings.Recycle : Strings.ConfirmDiscard,
                WorkAction.MarkResolved => Strings.MarkAndStage,
                _ => Strings.OverwriteAndStage,
            };
            Show(
                heading,
                () =>
                    Box(
                        "form",
                        Box("line", Logo("branch", 15), T(data!.Branch, "small strong grow wrap"), T(Strings.Files(files.Length), "count")),
                        WorkNames(files, review.Removed),
                        T(detail, "small wrap")
                    ),
                accept,
                () => action == WorkAction.Discard ? DiscardFiles(source, review) : WithRefresh(() => source.ApplyWork(review, lifetime.Token)),
                destructive: action != WorkAction.MarkResolved
            );
        });

    Task DiscardFiles(Repository source, WorkReview review)
    {
        if (source != repo)
            throw new InvalidOperationException(Strings.RepositoryChangedSelectFilesAgain);
        return ChangeRepository(
            Strings.FileExplorerDiscardChanges,
            async () =>
            {
                try
                {
                    var backup = await source.DiscardWithUndo(review, lifetime.Token);
                    if (discardBackups.Remove(source.Root, out var old))
                        old.Dispose();
                    discardBackups[source.Root] = backup;
                }
                catch (WorkReviewChangedException)
                {
                    throw new InvalidOperationException(Strings.FileOrIndexChangedNothingDiscardedReview);
                }
                var targets = review.Files.Select(f => f.Path).ToHashSet(Projects.Paths);
                var status = await source.ReadWorkspace(lifetime.Token);
                if (status.Changes.Any(c => c.Unstaged && targets.Contains(c.Path)))
                    throw new InvalidOperationException(Strings.UnstagedChangesRemainCheckTheLatestDiff);
            },
            filesOnly: true,
            success: Strings.FilesWithDiscardedChanges(review.Files.Length),
            undo: () => discardBackups.GetValueOrDefault(source.Root)
        );
    }

    void IgnoreMenu(Change[] files, MenuItem add, Action divider)
    {
        void Rule(string key, string title, IgnoreScope scope) => add(key, IgnoreFileIcon, title, () =>
            {
                var patterns = Repository.IgnoreRules(files, scope);
                Show(
                    Strings.AddToGitignore,
                    () => Box("form", T(Strings.AppendTheseRulesToGitignoreAtThe, "small wrap"), ListBox("column scroll workNames", patterns.Select(p => T(p, "mono small wrap")))),
                    Strings.AddRules,
                    () => WithRefresh(() => repo!.AddIgnored(files, scope, lifetime.Token))
                );
            });
        Rule("ignoreExact", files.Length == 1 ? Strings.ThisFileOnly : Strings.SelectedFilesOnly(files.Length), IgnoreScope.Files);
        if (files.Length != 1)
            return;
        var path = files[0].Path;
        var ext = Path.GetExtension(path);
        var folder = path.Contains('/');
        if (ext.Length > 0)
        {
            Rule("ignoreExt", Strings.WorkDialogsAll + ext + Strings.WorkDialogsFiles, IgnoreScope.Extension);
            Rule("ignoreLocal", Strings.InThisFolderOnly + ext + Strings.WorkDialogsFiles, IgnoreScope.ExtensionInFolder);
        }
        if (folder)
        {
            divider();
            Rule("ignoreFolder", Strings.EntireFolder + path[..(path.LastIndexOf('/') + 1)], IgnoreScope.Folder);
        }
    }

    void AssumeFiles(Change[] files) =>
        Show(
            Strings.IgnoreLocalChangesTemporarily,
            () => Box("form", WorkNames(files), T(Strings.GitWillStopCheckingTheseTrackedFiles, "small wrap")),
            Strings.IgnoreChanges,
            () => WithRefresh(() => repo!.SetAssumed(files.Select(f => f.Path).ToArray(), true, lifetime.Token))
        );

    void ManageAssumed() =>
        QueryRepository(async token =>
        {
            var files = await repo!.AssumedFiles(token);
            token.ThrowIfCancellationRequested();
            var filter = "";
            async Task Restore(string[] names) => await WithRefresh(() => repo.SetAssumed(names, false, lifetime.Token));
            Node Item(string path) =>
                Box(
                    "line workName",
                    FileIcon(path),
                    T(path, "small wrap grow"),
                    DialogTask(
                        Strings.ResumeTracking,
                        async () =>
                        {
                            await Restore([path]);
                            Dismiss();
                        },
                        null,
                        "flat accent restoreOne",
                        path
                    )
                );
            if (files.Length == 0)
            {
                Show(Strings.IgnoredTrackedFiles, () => T(Strings.NoTrackedFilesWithChecksPaused, "small muted"));
                return;
            }
            Show(
                Strings.IgnoredTrackedFiles,
                () =>
                    Box(
                        "form",
                        Search(Strings.FindFile, filter, v => Update(() => filter = v), "assumedSearch"),
                        ListBox("column scroll assumedList", files.Where(f => Match(f, filter)).Select(Item))
                    ),
                Strings.ResumeAllTracking,
                () => Restore(files)
            );
        });

    void ExternalWork(Change file, bool staged, string tool)
    {
        var conflict = file.Conflict;
        Show(
            conflict ? Strings.ExternalMergeTool : Strings.ExternalDiffTool,
            () => Box("form", WorkNames([file]), T(Strings.OpenFromGitSettingsTheWorkingTree(tool), "small wrap")),
            Strings.OpenTool,
            () => WithRefresh(() => repo!.ExternalFileTool(file, staged, tool, lifetime.Token))
        );
    }

    void LfsMenu(Change file, bool staged, MenuItem add, Action divider)
    {
        var remotes = data!.Remotes;
        void Track(bool ext)
        {
            var pattern = ext ? "*" + Path.GetExtension(file.Path) : file.Path;
            Show(
                Strings.TrackWithGitLFS,
                () => Box("form", T(pattern, "small strong wrap"), T(Strings.UpdatesGitattributesReviewAndStageTheRules, "small wrap")),
                Strings.AddTrackingRule,
                () => WithRefresh(() => repo!.TrackLfs(file, ext, lifetime.Token))
            );
        }
        if (!staged)
        {
            add("lfsFile", L.File, Strings.TrackThisFile, () => Track(false));
            if (Path.GetExtension(file.Path) is { Length: > 1 } ext && ext.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_'))
                add("lfsExt", L.Layers, Strings.Track + ext, () => Track(true));
        }
        if (remotes.Length > 0)
        {
            divider();
            void Lock(bool unlock)
            {
                var remote = remotes[0];
                var action = unlock ? Strings.Unlock : Strings.Lock;
                Show(
                    "Git LFS " + action,
                    () =>
                        Box(
                            "form",
                            WorkNames([file]),
                            T(Strings.SendAnLFSRequestToTheSelected(action), "small wrap"),
                            Field(Strings.Remote, RemoteField(Dropdown.LfsRemote, remotes, remote, n => Update(() => remote = n)))
                        ),
                    action,
                    () => WithRefresh(() => repo!.LockLfs(file, remote, unlock, lifetime.Token))
                );
            }
            add("lfsLock", L.Pin, Strings.LockFile, () => Lock(false));
            add("lfsUnlock", L.CircleX, Strings.UnlockFile, () => Lock(true));
        }
    }
}
