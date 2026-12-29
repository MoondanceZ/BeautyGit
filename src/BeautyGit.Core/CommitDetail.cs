namespace BeautyGit.Core;

public sealed record FileDelta(string Path,string? Previous,char Status,int Added,int Deleted,bool Binary);

public sealed record CommitDetail(string Body,FileDelta[] Files)
{
    public int Added { get; }=Files.Sum(f=>f.Added);
    public int Deleted { get; }=Files.Sum(f=>f.Deleted);

    // git show --raw --numstat -z emits the status records first. Names can contain tabs or newlines.
    public static CommitDetail Parse(string output)
    {
        var chunks=output.Split('\0');
        var status=new Dictionary<string,(char Type,string? From)>(StringComparer.Ordinal);
        var changes=new List<FileDelta>();
        int i=1;
        string Read()=>i<chunks.Length?chunks[i++]:throw new InvalidDataException("提交文件信息不完整。");
        while(i<chunks.Length)
        {
            var record=Read().TrimStart('\n','\r');
            if(record.Length==0)continue;
            if(record.StartsWith(':'))
            {
                var kind=record[record.LastIndexOf(' ')+1];
                var previous=kind is 'R' or 'C'?Read():null;
                status[Read()]=(kind,previous);
                continue;
            }
            var fields=record.Split('\t',3);
            if(fields.Length!=3)throw new InvalidDataException("无法读取提交的文件统计。");
            var name=fields[2];
            if(name.Length==0){Read();name=Read();}
            var meta=status[name];
            var binary=fields[0]=="-"||fields[1]=="-";
            changes.Add(new(name,meta.From,meta.Type,binary?0:int.Parse(fields[0]),binary?0:int.Parse(fields[1]),binary));
        }
        return new(chunks[0].TrimEnd('\n','\r'),changes.ToArray());
    }
}
