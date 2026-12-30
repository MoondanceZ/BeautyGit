namespace BeautyGit.Core;

public sealed partial class Repository
{
    public static bool Matches(Revision revision, string query) =>
        revision.Subject.Contains(query, StringComparison.OrdinalIgnoreCase)
        || revision.Author.Contains(query, StringComparison.OrdinalIgnoreCase)
        || revision.Mail.Contains(query, StringComparison.OrdinalIgnoreCase)
        || revision.Id.Contains(query, StringComparison.OrdinalIgnoreCase);

    // One cancellable revision walk. Keep matches only, in graph order.
    public async Task<Revision[]> SearchHistory(string text, CancellationToken ct = default, IProgress<Revision[]>? progress = null)
    {
        var query = text.Trim();
        if (query.Length == 0)
            return [];
        List<Revision> matches = [];
        int next = 32;
        void Accept(ReadOnlySpan<char> line)
        {
            if (ct.IsCancellationRequested || !line.Contains(query, StringComparison.OrdinalIgnoreCase))
                return;
            // A parent hash or a decoration alone must not match. Materialize
            // only results that outlive the current read from Git.
            Span<Range> fields = stackalloc Range[8];
            if (line.Split(fields, '\0') != 7)
                return;
            if (
                !line[fields[6]].Contains(query, StringComparison.OrdinalIgnoreCase)
                && !line[fields[2]].Contains(query, StringComparison.OrdinalIgnoreCase)
                && !line[fields[3]].Contains(query, StringComparison.OrdinalIgnoreCase)
                && !line[fields[0]].Contains(query, StringComparison.OrdinalIgnoreCase)
            )
                return;
            matches.Add(ReadRevision(line, fields));
            // Geometric batches keep copying bounded even for very broad queries.
            if (progress != null && matches.Count == next)
            {
                progress.Report([.. matches]);
                next *= 2;
            }
        }
        (await Run(HistoryArgs, ct: ct, log: false, background: true, stdoutLine: Accept)).Require();
        return [.. matches];
    }
}
