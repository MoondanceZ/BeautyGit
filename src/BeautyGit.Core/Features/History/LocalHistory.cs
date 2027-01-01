namespace BeautyGit.Core;

public sealed record RefLogEntry(string Id, string Ref, string Action, string Author);

public sealed partial class Repository
{
    public async Task<RefLogEntry[]> Reflog(int skip = 0, CancellationToken ct = default)
    {
        var result = await Run(
            ["log", "-g", "--all", "--no-show-signature", "--date=iso-local", "--format=%H%x00%gD%x00%gs%x00%gn", "-n", "150", "--skip=" + Math.Max(skip, 0), "--"],
            ct: ct
        );
        return Lines(result.Require()).Select(line => line.Split('\0')).Where(x => x.Length == 4).Select(x => new RefLogEntry(CommitId(x[0]), x[1], x[2], x[3])).ToArray();
    }

    public async Task RecoverBranch(string id, string branch, CancellationToken ct = default)
    {
        branch = branch.Trim();
        if (branch.StartsWith('-') || branch == "HEAD" || branch.Length == 0)
            throw new ArgumentException(Strings.LocalHistoryEnterAValidBranchName);
        (await Run(["check-ref-format", "refs/heads/" + branch], ct: ct)).Require();
        (await Run(["branch", "--no-track", "--", branch, CommitId(id)], ct: ct)).Require();
    }

    public async Task<string[]> PriorMessages(CancellationToken ct = default)
    {
        var result = await Run(["log", "-n", "40", "--no-show-signature", "--format=%B", "-z", "HEAD", "--"], ct: ct);
        return result.Require().Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(x => x.TrimEnd('\r', '\n')).Where(x => x.Length > 0).Distinct().ToArray();
    }
}
