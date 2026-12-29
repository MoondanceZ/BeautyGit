namespace BeautyGit.Core;

public sealed partial class Repository
{
    public static bool Matches(Revision revision,string query)=>
        revision.Subject.Contains(query,StringComparison.OrdinalIgnoreCase)||
        revision.Author.Contains(query,StringComparison.OrdinalIgnoreCase)||
        revision.Mail.Contains(query,StringComparison.OrdinalIgnoreCase)||
        revision.Id.Contains(query,StringComparison.OrdinalIgnoreCase);

    // One cancellable revision walk. Keep matches only, in graph order.
    public async Task<Revision[]> SearchHistory(string text,CancellationToken ct=default,IProgress<Revision[]>? progress=null)
    {
        var query=text.Trim();
        if(query.Length==0)return [];
        List<Revision> matches=[];
        int next=32;
        void Accept(string line)
        {
            if(ct.IsCancellationRequested||!line.Contains(query,StringComparison.OrdinalIgnoreCase))return;
            var fields=line.Split('\0');
            if(fields.Length!=7)return;
            var row=ReadRevision(fields,0);
            if(!Matches(row,query))return;
            matches.Add(row);
            // Geometric batches keep copying bounded even for very broad queries.
            if(progress!=null&&matches.Count==next)
            {
                progress.Report([..matches]);
                next*=2;
            }
        }
        (await Run(HistoryArgs,ct:ct,log:false,background:true,stdoutLine:Accept)).Require();
        return [..matches];
    }
}
