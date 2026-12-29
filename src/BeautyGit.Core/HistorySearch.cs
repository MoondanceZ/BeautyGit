namespace BeautyGit.Core;

public sealed partial class Repository
{
    public static bool Matches(Revision revision,string query)=>
        revision.Subject.Contains(query,StringComparison.OrdinalIgnoreCase)||
        revision.Author.Contains(query,StringComparison.OrdinalIgnoreCase)||
        revision.Mail.Contains(query,StringComparison.OrdinalIgnoreCase)||
        revision.Id.Contains(query,StringComparison.OrdinalIgnoreCase);

    // One cancellable revision walk. Keep matches only, in graph order.
    public async Task<Revision[]> SearchHistory(string text,CancellationToken ct=default)
    {
        var query=text.Trim();
        if(query.Length==0)return [];
        List<Revision> matches=[];
        void Accept(string line)
        {
            if(ct.IsCancellationRequested||!line.Contains(query,StringComparison.OrdinalIgnoreCase))return;
            var fields=line.Split('\0');
            if(fields.Length!=7)return;
            var row=ReadRevision(fields,0);
            if(Matches(row,query))matches.Add(row);
        }
        (await Run(HistoryArgs,ct:ct,log:false,background:true,stdoutLine:Accept)).Require();
        return [..matches];
    }
}
