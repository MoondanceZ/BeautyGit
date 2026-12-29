namespace BeautyGit.Core;

// File paths inside a Git tree are case-sensitive, including on Windows.
public sealed class ChangeListing
{
    public sealed record Row(string Path,int Depth,FileDelta? File,int Count=0);
    public readonly List<Row> Rows=[];
    public readonly List<FileDelta> Files=[];
    public readonly HashSet<string> Folders=new(StringComparer.Ordinal);
    readonly Dictionary<string,int> positions=new(StringComparer.Ordinal);
    readonly Dictionary<string,int> rows=new(StringComparer.Ordinal);
    public int RowOf(string path)=>rows.GetValueOrDefault(path,-1);
    public bool Contains(string path)=>positions.ContainsKey(path);

    // Navigate the complete filtered result. The view opens only the target's ancestors.
    public FileDelta? Step(string? path,int direction)
    {
        if(Files.Count==0)return null;
        if(path==null||!positions.TryGetValue(path,out int index))return direction<0?Files[^1]:Files[0];
        return Files[(index+direction+Files.Count)%Files.Count];
    }

    static long Lines(FileDelta file)=>(long)file.Added+file.Deleted;
    sealed class Folder(string path)
    {
        public readonly string Path=path;
        public readonly Dictionary<string,Folder> Children=new(StringComparer.Ordinal);
        public readonly List<FileDelta> Files=[];
        public int Count;
        public long Total;
        public void Include(FileDelta file){Count++;Total+=Lines(file);}
    }

    public ChangeListing(FileDelta[] source,string query,char? status,bool tree,bool largest,IReadOnlySet<string> collapsed)
    {
        string term=query.Trim().Replace('\\','/');
        var matches=source.Where(f=>(status==null||f.Status==status)&&(term.Length==0||
            f.Path.Contains(term,StringComparison.OrdinalIgnoreCase)||f.Previous?.Contains(term,StringComparison.OrdinalIgnoreCase)==true));

        void AddFiles(IEnumerable<FileDelta> files,int depth,bool visible)
        {
            if(largest)files=files.OrderByDescending(Lines).ThenBy(f=>f.Path,StringComparer.Ordinal);
            foreach(var file in files)
            {
                positions[file.Path]=Files.Count;
                Files.Add(file);
                if(!visible)continue;
                rows[file.Path]=Rows.Count;
                Rows.Add(new(file.Path,depth,file));
            }
        }

        if(!tree){AddFiles(matches,0,true);return;}
        var root=new Folder("");
        foreach(var file in matches)
        {
            var parent=root;
            var path=file.Path;
            for(int i=path.IndexOf('/');i>=0;i=path.IndexOf('/',i+1))
            {
                string prefix=path[..i];
                if(!parent.Children.TryGetValue(prefix,out var folder))
                {
                    Folders.Add(prefix);
                    parent.Children[prefix]=folder=new(prefix);
                }
                parent=folder;
                parent.Include(file);
            }
            parent.Files.Add(file);
        }
        void Visit(Folder parent,int depth,bool visible)
        {
            foreach(var folder in parent.Children.Values.OrderByDescending(f=>largest?f.Total:0).ThenBy(f=>f.Path,StringComparer.Ordinal))
            {
                if(visible)Rows.Add(new(folder.Path,depth,null,folder.Count));
                Visit(folder,depth+1,visible&&!collapsed.Contains(folder.Path));
            }
            AddFiles(parent.Files.OrderBy(f=>f.Path,StringComparer.Ordinal),depth,visible);
        }
        Visit(root,0,true);
    }
}
