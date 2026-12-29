namespace BeautyGit.Core;

public sealed record ComparedRef(string Name,string Reference,string Id)
{
    public bool WorkingTree=>Reference=="";
    public string Short=>WorkingTree?"worktree":Id[..8];
}
public sealed record BranchComparison(ComparedRef Left,ComparedRef Right,CommitDetail Changes,int LeftCount,int RightCount);

public sealed partial class Repository
{
    static string[] DiffRange(ComparedRef left,ComparedRef right)=>left.WorkingTree?["-R",right.Id]:
        right.WorkingTree?[left.Id]:[left.Id,right.Id];

    public Task<BranchComparison> CompareWorkingTree(HistoryTarget target,CancellationToken ct=default)=>
        CompareBranches(new(target.Caption,target.Id,CommitId(target.Id)),new("工作区 · 已跟踪文件","",""),ct);

    public async Task<BranchComparison> CompareBranches(string left,string leftName,string right,string rightName,CancellationToken ct=default)
    {
        var a=new ComparedRef(leftName,left,await ResolveCommit(left,ct));
        var b=new ComparedRef(rightName,right,await ResolveCommit(right,ct));
        return await CompareBranches(a,b,ct);
    }

    public async Task<BranchComparison> CompareBranches(ComparedRef left,ComparedRef right,CancellationToken ct=default)
    {
        int lc=0,rc=0;
        if(!left.WorkingTree&&!right.WorkingTree)
        {
            var counts=await Run(["rev-list","--left-right","--count",left.Id+"..."+right.Id,"--"],ct:ct);
            var pair=counts.Require().Trim().Split('\t');
            lc=int.Parse(pair[0]);rc=int.Parse(pair[1]);
        }
        var summary=await Run(["diff","--no-ext-diff","--no-textconv","--raw","--numstat","-z","-M",
            ..DiffRange(left,right),"--"],ct:ct);
        return new(left,right,CommitDetail.ParseChanges(summary.Require()),lc,rc);
    }

    public async Task<string> FileComparison(BranchComparison comparison,FileDelta file,CancellationToken ct=default)
    {
        if(file.Binary)return "二进制文件";
        string[] paths=file.Previous==null?[file.Path]:[file.Previous,file.Path];
        return (await Run(["diff",..PreviewFlags,"--no-ext-diff","--no-textconv","-M",..DiffRange(comparison.Left,comparison.Right),"--",..paths],ct:ct)).Require();
    }

    public async Task SaveComparison(BranchComparison comparison,string destination,CancellationToken ct=default)
    {
        var path=Path.GetFullPath(destination);
        if(File.Exists(path))throw new InvalidOperationException("文件已存在，请选择其他文件名。");
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            (await Run(["diff","--no-ext-diff","--no-textconv","-M","--binary","--output="+tmp,
                ..DiffRange(comparison.Left,comparison.Right),"--"],ct:ct)).Require();
            File.Move(tmp,path);
        }
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}
