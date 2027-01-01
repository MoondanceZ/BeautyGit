namespace BeautyGit;

public sealed partial class MainPage
{
    // The initial snapshot and cached view share a watcher. A change during
    // a read or while the tab is hidden invalidates the relevant data.
    sealed partial class TabSnapshot(Repository source, WorkspaceWatch watch, Snapshot state, long version, long metadata)
    {
        public readonly Repository Source = source;
        public readonly WorkspaceWatch Watch = watch;
        public Snapshot State { get; private set; } = state;
        public long FileVersion => version;
        RecentDetails? details;
        public RecentDetails Details => details ??= new();
        public long DetailBytes => details?.EstimatedBytes ?? 0;

        public bool HasDetail(CommitDetail detail) => details?.Contains(detail) == true;

        public GraphLayout? FirstGraph;
        public readonly List<(string Query, Revision[] Rows)> Searches = [];

        public Revision[]? FindSearch(string query) =>
            Watch.CoversRepository && Watch.MetadataVersion == metadata ? Searches.FirstOrDefault(x => x.Query.Equals(query, StringComparison.OrdinalIgnoreCase)).Rows : null;

        public void KeepSearch(string query, Revision[] rows)
        {
            if (!Watch.CoversRepository || Watch.MetadataVersion != metadata || rows.Length > 5000)
                return;
            Searches.RemoveAll(x => x.Query.Equals(query, StringComparison.OrdinalIgnoreCase));
            Searches.Insert(0, (query, rows));
            while (Searches.Count > 4 || Searches.Sum(x => x.Rows.Length) > 5000)
                Searches.RemoveAt(Searches.Count - 1);
        }

        public void ReleaseDetails()
        {
            details = null;
            FirstGraph = null;
            Searches.Clear();
            WarmPatch = null;
            TrimPreviews(0);
        }

        long readAt = Environment.TickCount64;
        readonly string git = GitInstallation.Executable;

        // Only a clean, watched history can temporarily display old ref labels.
        // Configuration, checkout, conflicts and operations still fail closed.
        public bool NetworkChanged { get; private set; }
        public bool VerifyingRefs;
        public long StatusAt { get; private set; } = Environment.TickCount64;
        public bool NeedsVerification => Environment.TickCount64 - readAt >= 120_000;
        public long MetadataVersion => metadata;
        bool CanReuseHistory =>
            !NetworkChanged
            && !Watch.RequiresFullRead(metadata)
            && git == GitInstallation.Executable
            && State is { Rebase: null, Pending: null, Merging: false }
            && !State.Changes.Any(c => c.Conflict);

        // Use the counters sampled BEFORE Git started. A save during that read
        // must still invalidate the result when this tab is next activated.
        public void AcceptSnapshot(Snapshot fresh, long start, long startMetadata)
        {
            if (Watch.RequiresFullRead(metadata))
                details = null;
            FirstGraph = null;
            Searches.Clear();
            WarmPatch = null;
            TrimPreviews(0);
            NetworkChanged = false;
            VerifyingRefs = false;
            State = fresh;
            version = start;
            metadata = startMetadata;
            readAt = StatusAt = Environment.TickCount64;
        }

        public void AcceptChanges(WorkspaceStatus status, long start)
        {
            if (State.StagedVersion != status.StagedVersion || !State.Changes.SequenceEqual(status.Changes))
            {
                TrimPreviews(0);
                State = State with { Changes = status.Changes, StagedVersion = status.StagedVersion };
            }
            version = start;
            StatusAt = Environment.TickCount64;
        }

        public async Task<bool> TryReuse(MainPage owner, bool historyPage, CancellationToken token)
        {
            // A disconnected drive may take seconds even for an existence check.
            if (!await Task.Run(() => Directory.Exists(Path.Combine(Source.Root, ".git")), token))
                return false;
            token.ThrowIfCancellationRequested();
            if (!CanReuseHistory)
                return false;
            var current = Watch.Version;
            // An editor save cannot move a ref. History can paint from the
            // verified graph while StartWorkspaceWatch checks the file badge.
            // Work and conflict views still require an up-to-date file list.
            if (historyPage)
                return true;
            if (Watch.MetadataVersion != metadata)
                return false;
            if (current == version)
                return true;
            var read = await Read(owner, ReadScope.Workspace, token);
            token.ThrowIfCancellationRequested();
            if (
                !CanReuseHistory
                || Watch.MetadataVersion != metadata
                || read.Status is not { } files
                || files.Changes.Any(c => c.Conflict)
                || files.Head != State.Head
                || (files.Branch ?? "HEAD") != State.Branch
            )
                return false;
            AcceptChanges(files, read.Version);
            return true;
        }
    }

    readonly List<TabSnapshot> snapshots = [];
    TabSnapshot? ActiveSnapshot => snapshots.Count > 0 && snapshots[0].Source == repo ? snapshots[0] : null;

    void EvictSnapshot(string root)
    {
        CancelTabRead(root);
        if (!tabs.Contains(root, Projects.Paths))
            tabViews.Remove(root);
        else if (tabViews.TryGetValue(root, out var saved))
            saved.Content = null;
        var i = snapshots.FindIndex(t => Projects.Paths.Equals(t.Source.Root, root));
        if (i < 0)
            return;
        snapshots[i].Close();
        snapshots.RemoveAt(i);
    }

    void TrimSnapshots()
    {
        var open = new HashSet<string>(tabs, Projects.Paths);
        foreach (var key in tabViews.Keys.ToArray())
            if (!open.Contains(key))
                tabViews.Remove(key);
        foreach (var key in trails.Keys.ToArray())
            if (!open.Contains(key))
                trails.Remove(key);
        foreach (var item in snapshots.ToArray())
            if (!open.Contains(item.Source.Root))
                EvictSnapshot(item.Source.Root);
        foreach (var pending in pendingTabs)
            if (!open.Contains(pending.Path))
                CancelTabRead(pending.Path);
        BalanceTabCache(changed: true);
    }

    async Task<TabSnapshot> LoadTab(string path, bool exactRoot, CancellationToken token)
    {
        if (PendingFor(path) is { } pending)
            await pending.Ready.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        var hit = snapshots.Find(t => Projects.Paths.Equals(t.Source.Root, path));
        var history = !tabViews.TryGetValue(path, out var view) || view.Target.Page == "history";
        if (hit != null && await hit.TryReuse(this, history, token))
        {
            performance.Hits++;
            return hit;
        }
        token.ThrowIfCancellationRequested();
        performance.Misses++;
        return await ReadSnapshot(path, exactRoot, false, token);
    }

    async Task<TabSnapshot> ReadSnapshot(string path, bool exactRoot, bool preload, CancellationToken token)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var probe = TakeProbe(path);
        var loaded = await Task.Run(
            async () =>
            {
                var next = probe == null ? null : await probe.WaitAsync(token);
                next ??= await Repository.Open(path, token);
                if (exactRoot && !Projects.Paths.Equals(next.Root, path))
                    throw new InvalidOperationException(Strings.FolderIsNoLongerAStandaloneGit);
                next.CommandLogged += RecordCommand;
                var watch = next.WatchWorkspace();
                try
                {
                    long version = watch.Version,
                        metadata = watch.MetadataVersion;
                    var state = preload ? await next.Preload(token) : await next.Load(token);
                    token.ThrowIfCancellationRequested();
                    var snapshot = new TabSnapshot(next, watch, state, version, metadata);
                    if (state.History.Length > 0)
                        snapshot.FirstGraph = BuildGraph(state.History, state.Head);
                    return snapshot;
                }
                catch
                {
                    watch.Dispose();
                    throw;
                }
            },
            token
        );
        if (token.IsCancellationRequested)
            loaded.Watch.Dispose();
        token.ThrowIfCancellationRequested();
        performance.Record(preload ? Strings.BackgroundPreload : Strings.OpenRepository, started);
        return loaded;
    }

    void ActivateSnapshot(TabSnapshot tab)
    {
        StopWorkspaceWatch();
        if (!snapshots.Remove(tab))
            EvictSnapshot(tab.Source.Root);
        snapshots.Insert(0, tab);
        // Saved folder choices always win, including an explicitly empty set.
        // Don't materialize thousands of off-screen branch rows on first open.
        var root = tab.Source.Root;
        if (tab.State.Branches.Length > 200 && !tabViews.ContainsKey(root) && !foldedBranches.ContainsKey(root))
            foldedBranches[root] = InitialBranchFolds(tab.State.BranchTree, tab.State.Branch, prefs.PinnedBranches.GetValueOrDefault(root) ?? []);
        TrimSnapshots();
        StartWorkspaceWatch(tab);
    }

    static HashSet<string> InitialBranchFolds(BranchNode[] roots, string current, IEnumerable<string> pinned)
    {
        var folded = new HashSet<string>(StringComparer.Ordinal);
        void Visit(BranchNode node)
        {
            if (!node.IsFolder)
                return;
            // Keep the hierarchy browsable. Fold only directories with a
            // screenful of direct branch rows, not their common ancestors.
            if (node.Children.Count(child => !child.IsFolder) >= 20)
                folded.Add(node.Path);
            foreach (var child in node.Children)
                Visit(child);
        }
        foreach (var node in roots)
            Visit(node);
        foreach (var path in pinned.Prepend(current))
            for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
                folded.Remove(path[..slash]);
        return folded;
    }

    void UpdateSummary(Repository source, Snapshot state, bool scanTechnology = false)
    {
        var path = source.Root;
        var old = summaries.GetValueOrDefault(path);
        summaries[path] = new(state.Branch, state.Changes.Length, old?.Technology ?? Technology.Empty, null, state.Ahead, state.Behind, state.Changes.Any(c => c.Conflict))
        {
            IsLinkedWorktree = state.Worktrees.Any(tree => tree.Current && !tree.Main),
        };
        if (scanTechnology || old == null && !versions.ContainsKey(path) || old?.Error != null)
            _ = Scan(path, source);
    }
}
