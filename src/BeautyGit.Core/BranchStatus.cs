using System.Globalization;

namespace BeautyGit.Core;

public sealed record WorkspaceStatus(string? Branch,string? Head,string? Upstream,int Ahead,int Behind,Change[] Changes,string StagedVersion);

public sealed partial class Repository
{
    // One status invocation gives a consistent branch, HEAD, tracking counts and file list.
    public async Task<WorkspaceStatus> ReadWorkspace(CancellationToken ct=default,bool lightweight=true)
    {
        var raw=(await Run(["status","--porcelain=v2","-z","--branch",lightweight?"--no-ahead-behind":"--ahead-behind","--untracked-files=all"],ct:ct,log:!lightweight)).Require();
        var staged=new System.Text.StringBuilder();
        var rows=raw.Split('\0');
        string? branch=null,head=null,upstream=null;
        int ahead=0,behind=0;
        bool tracking=false;
        List<Change> changes=[];
        for(int i=0;i<rows.Length;i++)
        {
            var row=rows[i];
            if(row.Length==0)continue;
            if(row[0]=='#')
            {
                var fields=row.Split(' ',4);
                if(fields.Length<3)continue;
                switch(fields[1])
                {
                    case "branch.oid":head=fields[2]=="(initial)"?null:fields[2];break;
                    case "branch.head":branch=fields[2]=="(detached)"?null:fields[2];break;
                    case "branch.upstream":upstream=fields[2];break;
                    case "branch.ab":
                        if(lightweight)break;
                        ahead=int.Parse(fields[2],CultureInfo.InvariantCulture);
                        behind=-int.Parse(fields[3],CultureInfo.InvariantCulture);
                        tracking=true;
                        break;
                }
                continue;
            }
            if(row[0]=='?'){changes.Add(new(row[2..],'?','?'));continue;}
            if(row[0]=='!')continue;
            // Skip just the fixed fields. The remaining path may start with spaces or contain newlines.
            int count=row[0] switch{'1'=>8,'2'=>9,'u'=>10,_=>throw new InvalidDataException("无法识别 Git 文件状态。")};
            int start=0;
            for(int k=0;k<count;k++)
            {
                start=row.IndexOf(' ',start)+1;
                if(start==0)throw new InvalidDataException("Git 文件状态不完整。");
            }
            string? from=row[0]=='2'?rows[++i]:null;
            // Fingerprint the actual index entries reported by this exact status read.
            // Ignore worktree-only changes, including further edits to a partially staged file.
            if(row[0]!='u'&&row[2]!='.')
            {
                var fields=row[..start].Split(' ');
                staged.Append(row[2]).Append(fields[4]).Append(fields[7]).Append('\0')
                    .Append(row.AsSpan(start)).Append('\0').Append(from).Append('\0');
            }
            changes.Add(new(row[start..],row[2]=='.'?' ':row[2],row[3]=='.'?' ':row[3],from));
        }
        // When upstream has been deleted, Git still prints its name but omits branch.ab.
        return new(branch,head,tracking?upstream:null,ahead,behind,[..changes],staged.ToString());
    }

    public async Task CheckCommitSnapshot(Snapshot expected,CancellationToken ct=default)
    {
        var live=await ReadWorkspace(ct);
        if(live.Head!=expected.Head||(live.Branch??"HEAD")!=expected.Branch||
            File.Exists(Path.Combine(gitDirectory,"MERGE_HEAD"))!=expected.Merging||
            ReadRebase()!=expected.Rebase||ReadPendingCommit()!=expected.Pending||
            live.StagedVersion!=expected.StagedVersion||live.Changes.Any(c=>c.Conflict))
            throw new InvalidOperationException("分支或暂存内容已变化，已保留草稿。请检查最新差异后重试。");
    }
}
