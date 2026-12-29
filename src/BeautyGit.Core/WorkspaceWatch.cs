namespace BeautyGit.Core;

/// <summary>Only signals possible changes. Git remains the source of truth, including ignored files.</summary>
public sealed class WorkspaceWatch : IDisposable
{
    readonly List<FileSystemWatcher> watchers=[];
    long version,metadataVersion,lastSignal;
    public long Version=>Interlocked.Read(ref version);
    public long MetadataVersion=>Interlocked.Read(ref metadataVersion);
    public long LastSignal=>Interlocked.Read(ref lastSignal);
    // A linked worktree may also depend on a common directory outside both watched paths.
    public bool CoversRepository {get;}

    internal WorkspaceWatch(string root,string gitDirectory)
    {
        Watch(root,false);
        // A linked worktree has its own index and HEAD outside the working directory.
        if(!Projects.Paths.Equals(Path.Combine(root,".git"),gitDirectory))Watch(gitDirectory,true);
        else CoversRepository=watchers.Count==1;
    }

    void Watch(string path,bool metadataOnly)
    {
        FileSystemWatcher? watcher=null;
        try
        {
            watcher=new(path){
                IncludeSubdirectories=true,
                NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite|NotifyFilters.Size,
                InternalBufferSize=32768
            };
            string refsPrefix=(metadataOnly?"refs":Path.Combine(".git","refs"))+Path.DirectorySeparatorChar;
            void Changed(object sender,FileSystemEventArgs e)
            {
                // Windows can flush a directory timestamp after a ref was read.
                // Writes to ref files, creations, deletions and renames must
                // still invalidate the snapshot independently.
                if(e.ChangeType==WatcherChangeTypes.Changed&&e.Name!=null&&
                    e.Name.StartsWith(refsPrefix,StringComparison.OrdinalIgnoreCase)&&Directory.Exists(e.FullPath))return;
                Notify(e.Name,metadataOnly);
            }
            watcher.Changed+=Changed;
            watcher.Created+=Changed;
            watcher.Deleted+=Changed;
            watcher.Renamed+=(_,e)=>{Notify(e.OldName,metadataOnly);Notify(e.Name,metadataOnly);};
            watcher.Error+=(_,_)=>Signal(true);
            watcher.EnableRaisingEvents=true;
            watchers.Add(watcher);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            // Polling and checking on activation also cover unavailable filesystem notifications.
            watcher?.Dispose();
        }
    }

    void Notify(string? name,bool metadataOnly)
    {
        if(string.IsNullOrEmpty(name)){Signal(true);return;}
        if(!metadataOnly)
        {
            if(name.Equals(".git",StringComparison.OrdinalIgnoreCase)){Signal(true);return;}
            if(!name.StartsWith(".git"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            {
                Signal(false);return;
            }
            name=name[5..];
        }
        // Ignore transient lock files and the object database, even during large fetches.
        if(name.EndsWith(".lock",StringComparison.Ordinal))return;
        if(name=="index")Signal(false);
        else if(name is "HEAD" or "MERGE_HEAD" or "CHERRY_PICK_HEAD" or "REVERT_HEAD" or "REBASE_HEAD"
            or "packed-refs" or "config" or "config.worktree" or "shallow" ||
            name.StartsWith("refs"+Path.DirectorySeparatorChar,StringComparison.Ordinal)||
            name.StartsWith("worktrees"+Path.DirectorySeparatorChar,StringComparison.Ordinal)||
            name.StartsWith("reftable"+Path.DirectorySeparatorChar,StringComparison.Ordinal)||
            name.StartsWith("rebase-",StringComparison.Ordinal)||
            name==Path.Combine("logs","refs","stash"))
            Signal(true);
    }

    void Signal(bool metadata)
    {
        Interlocked.Exchange(ref lastSignal,Environment.TickCount64);
        if(metadata)Interlocked.Increment(ref metadataVersion);
        Interlocked.Increment(ref version);
    }

    public void Dispose()
    {
        foreach(var watcher in watchers)watcher.Dispose();
        watchers.Clear();
    }
}
