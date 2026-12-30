namespace BeautyGit.Core;

/// <summary>Only signals possible changes. Git remains the source of truth, including ignored files.</summary>
public sealed class WorkspaceWatch : IDisposable
{
    readonly List<FileSystemWatcher> watchers = [];
    long version,
        metadataVersion,
        lastSignal,
        lastFullChange;
    readonly object gate = new();

    // One pending wake-up per repository. Event storms only advance the
    // counters, never enqueue a UI callback for every filesystem event.
    readonly SemaphoreSlim signal = new(0, 1);

    public Task<bool> WaitForChange(int timeoutMs, CancellationToken ct) => signal.WaitAsync(timeoutMs, ct);

    public void Wake()
    {
        lock (gate)
            if (signal.CurrentCount == 0)
                signal.Release();
    }

    string? previewPath;
    long previewVersion;
    public long Version => Interlocked.Read(ref version);
    public long MetadataVersion => Interlocked.Read(ref metadataVersion);
    public long LastSignal => Interlocked.Read(ref lastSignal);

    // A ref update can reuse configuration, remotes and stashes. Unknown
    // metadata, missed events and operation state must force a complete read.
    public bool RequiresFullRead(long since) => !CoversRepository || Interlocked.Read(ref lastFullChange) > since;

    // One selected file per repository. Include index replacement and changes
    // to ancestor folders (atomic saves, renames) without retaining every path.
    public long TrackPreview(string path)
    {
        lock (gate)
        {
            if (!Projects.Paths.Equals(path, previewPath))
            {
                previewPath = path;
                previewVersion++;
            }
            return previewVersion;
        }
    }

    public bool IsPreviewCurrent(string path, long stamp)
    {
        lock (gate)
            return CoversRepository && previewVersion == stamp && Projects.Paths.Equals(path, previewPath);
    }

    // A linked worktree may also depend on a common directory outside both watched paths.
    public bool CoversRepository { get; }

    internal WorkspaceWatch(string root, string gitDirectory)
    {
        Watch(root, false);
        // A linked worktree has its own index and HEAD outside the working directory.
        if (!Projects.Paths.Equals(Path.Combine(root, ".git"), gitDirectory))
            Watch(gitDirectory, true);
        else
            CoversRepository = watchers.Count == 1;
    }

    void Watch(string path, bool metadataOnly)
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new(path)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 32768,
            };
            string refsPrefix = (metadataOnly ? "refs" : Path.Combine(".git", "refs")) + Path.DirectorySeparatorChar;
            void Changed(object sender, FileSystemEventArgs e)
            {
                // Windows also reports the .git directory timestamp on every
                // temporary lock. Ignore directory timestamps only. Replacement
                // of the directory or a linked worktree's .git file still counts.
                if (
                    e.ChangeType == WatcherChangeTypes.Changed
                    && e.Name != null
                    && (e.Name.StartsWith(refsPrefix, StringComparison.OrdinalIgnoreCase) || !metadataOnly && e.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                    && Directory.Exists(e.FullPath)
                )
                    return;
                Notify(e.Name, metadataOnly);
            }
            watcher.Changed += Changed;
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Renamed += (_, e) =>
            {
                Notify(e.OldName, metadataOnly);
                Notify(e.Name, metadataOnly);
            };
            watcher.Error += (_, _) => Signal(true);
            watcher.EnableRaisingEvents = true;
            watchers.Add(watcher);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            // Polling and checking on activation also cover unavailable filesystem notifications.
            watcher?.Dispose();
        }
    }

    void Notify(string? name, bool metadataOnly)
    {
        if (string.IsNullOrEmpty(name))
        {
            Signal(true);
            return;
        }
        if (!metadataOnly)
        {
            if (name.Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                Signal(true);
                return;
            }
            if (!name.StartsWith(".git" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                Signal(false, file: name);
                return;
            }
            name = name[5..];
        }
        // Ignore transient lock files and the object database, even during large fetches.
        if (name.EndsWith(".lock", StringComparison.Ordinal))
            return;
        if (name == "index" || name == Path.Combine("info", "attributes"))
            Signal(false);
        else if (
            name.StartsWith("refs" + Path.DirectorySeparatorChar + "heads" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || name.StartsWith("refs" + Path.DirectorySeparatorChar + "remotes" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || name.StartsWith("refs" + Path.DirectorySeparatorChar + "tags" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        )
            Signal(true, refsOnly: true);
        else if (
            name is "HEAD" or "MERGE_HEAD" or "CHERRY_PICK_HEAD" or "REVERT_HEAD" or "REBASE_HEAD" or "packed-refs" or "config" or "config.worktree" or "shallow"
            || name.StartsWith("refs" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || name.StartsWith("worktrees" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || name.StartsWith("reftable" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || name.StartsWith("rebase-", StringComparison.Ordinal)
            || name == Path.Combine("logs", "refs", "stash")
        )
            Signal(true);
    }

    void Signal(bool metadata, bool refsOnly = false, string? file = null)
    {
        lock (gate)
        {
            Interlocked.Exchange(ref lastSignal, Environment.TickCount64);
            if (metadata)
            {
                if (!refsOnly)
                    Interlocked.Exchange(ref lastFullChange, metadataVersion + 1);
                Interlocked.Increment(ref metadataVersion);
            }
            if (file == null)
                previewVersion++;
            else if (previewPath != null)
            {
                var path = file.Replace(Path.DirectorySeparatorChar, '/');
                if (
                    Projects.Paths.Equals(previewPath, path)
                    || path.EndsWith(".gitattributes", StringComparison.OrdinalIgnoreCase)
                    || previewPath.StartsWith(path + "/", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                )
                    previewVersion++;
            }
            Interlocked.Increment(ref version);
            if (signal.CurrentCount == 0)
                signal.Release();
        }
    }

    public void Dispose()
    {
        foreach (var watcher in watchers)
            watcher.Dispose();
        watchers.Clear();
    }
}
