using System.Globalization;

namespace BeautyGit.Core;

public sealed partial class Repository
{
    // One status invocation gives a consistent branch, HEAD, tracking counts and file list.
    async Task<(string? Branch,string? Head,string? Upstream,int Ahead,int Behind,Change[] Changes)> ReadBranchStatus(CancellationToken ct)
    {
        var raw=(await Run(["status","--porcelain=v2","-z","--branch","--ahead-behind","--untracked-files=all"],ct:ct)).Require();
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
            changes.Add(new(row[start..],row[2]=='.'?' ':row[2],row[3]=='.'?' ':row[3],from));
        }
        // When upstream has been deleted, Git still prints its name but omits branch.ab.
        return (branch,head,tracking?upstream:null,ahead,behind,[..changes]);
    }
}
