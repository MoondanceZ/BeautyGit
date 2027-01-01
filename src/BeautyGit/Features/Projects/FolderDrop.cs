namespace BeautyGit;

public sealed partial class MainPage
{
    bool draggingFolders;

    static IEnumerable<string> LocalPaths(DataTransfer data)
    {
        foreach (var file in data.Files ?? [])
            if (file.Path is { Length: > 0 } path)
                yield return path;
        foreach (var uri in data.Uris ?? [])
            if (uri.IsAbsoluteUri && uri.IsFile)
                yield return uri.LocalPath;
    }

    void ShowDrop(bool visible)
    {
        if (draggingFolders == visible)
            return;
        draggingFolders = visible;
        Invalidate();
    }

    void BindFolderDrop(Div main)
    {
        void Receive(DragEvent e, bool drop)
        {
            // Never signal Move. The source owns the files and must leave them in place.
            var effect = e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : e.AllowedEffects & DragDropEffects.Link;
            var accept = busy == "" && dialog == null && merge == null && !MenuVisible && effect != DragDropEffects.None && LocalPaths(e.Data).Any();
            e.Effect = accept ? effect : DragDropEffects.None;
            ShowDrop(accept && !drop);
            if (!accept)
                return;
            e.PreventDefault();
            if (!drop)
                return;
            var paths = LocalPaths(e.Data).ToArray();
            Run(Strings.InspectingDroppedFolders, () => ImportFolders(ct => FolderDrop.Discover(paths, ct)));
        }
        main.OnDragEnter = e => Receive(e, false);
        main.OnDragOver = e => Receive(e, false);
        main.OnDragLeave = _ => ShowDrop(false);
        main.OnDrop = e => Receive(e, true);
        if (draggingFolders)
            main.Children.Add(
                Box(
                    "veil dropVeil",
                    Box(
                        "dropHint",
                        Box("dropIcon", Icon(L.FolderPlus, 24)),
                        T(Strings.DropToAddFolders, "headline"),
                        T(Strings.ParentFoldersBecomeProjectsRepositoriesOpenDirectly, "muted")
                    )
                )
            );
    }

    Task ImportFolder(string path) => ImportFolders(async ct => new FolderDrop([], [await ProjectFolder.Discover(path, ct)], 0));

    async Task ImportFolders(Func<CancellationToken, Task<FolderDrop>> discover)
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        folderScan = source;
        busy = Strings.FolderDropFindingGitRepositories;
        Invalidate();
        FolderDrop drop;
        try
        {
            drop = await discover(source.Token);
            source.Token.ThrowIfCancellationRequested();
        }
        finally
        {
            folderScan = null;
        }

        if (drop.Groups.Length == 0 && drop.Repositories.Length == 0)
            throw new InvalidOperationException(Strings.NoRepositoriesFoundDropAGitRepository);

        int added = 0,
            taken = 0,
            unreadable = 0,
            ignored = drop.Ignored;
        var imported = new List<ProjectGroup>();
        foreach (var scan in drop.Groups)
        {
            try
            {
                var result = projects.Import(scan, Array.IndexOf(Shapes, L.Folder), prefs.Projects.Count % Colors.Length);
                imported.Add(result.Group);
                added += result.Added;
                taken += result.AlreadyGrouped;
                unreadable += scan.Skipped;
            }
            catch (InvalidOperationException) when (drop.Groups.Length + drop.Repositories.Length > 1)
            {
                // A group whose repositories all belong elsewhere must not block valid siblings.
                ignored++;
            }
        }
        if (imported.Count == 0 && drop.Repositories.Length == 0)
            throw new InvalidOperationException(Strings.AllRepositoriesAlreadyBelongToOtherProjects);

        var messages = new List<string>();
        var refresh = new HashSet<string>(Projects.Paths);
        if (imported.Count > 0)
        {
            filter = "";
            prefs.HideProjects = false;
            Home(imported[^1]);
            foreach (var group in imported)
                refresh.UnionWith(group.Members);
            if (imported.Count > 1)
                messages.Add(Strings.ProjectsImported(imported.Count));
            messages.Add(added == 0 ? Strings.NoNewRepositories : Strings.RepositoriesAdded(added));
        }
        else
        {
            // Discovery is complete. Opening a dropped repository is cancellable
            // just like selecting it from the project rail.
            RunTabRead(async token =>
            {
                await Open(drop.Repositories[0], token: token);
                token.ThrowIfCancellationRequested();
                FinishImport();
            });
            return;
        }
        FinishImport();

        void FinishImport()
        {
            if (drop.Repositories.Length > 0)
            {
                foreach (var path in drop.Repositories.Skip(imported.Count == 0 ? 1 : 0))
                {
                    if (!tabs.Contains(path, Projects.Paths))
                        tabs.Add(path);
                    projects.Register(path);
                    refresh.Add(path);
                }
                messages.Add(Strings.RepositoriesOpened(drop.Repositories.Length));
            }
            if (taken > 0)
                messages.Add(Strings.AlreadyInOtherProjects(taken));
            if (unreadable > 0)
                messages.Add(Strings.UnreadableFolders(unreadable));
            if (ignored > 0)
                messages.Add(Strings.Skipped(ignored));
            if (imported.Count > 0 || drop.Repositories.Length > 1)
                Save();
            if (drop.Repositories.Length > 1 || imported.Count > 0)
                _ = PreloadTabs();
            foreach (var path in refresh)
                if (!tabs.Contains(path, Projects.Paths))
                    _ = Scan(path);
            var summary = string.Join(" · ", messages);
            if (unreadable == 0 && ignored == 0)
                notice = summary;
            else if (error == null)
                Notify(ToastKind.Warning, summary);
        }
    }
}
