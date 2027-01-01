namespace BeautyGit.Core;

public sealed record ComparedRef(string Name, string Reference, string Id)
{
    public bool WorkingTree => Reference == "";
    public string Short => WorkingTree ? "worktree" : Id[..8];
}

public sealed record BranchComparison(ComparedRef Left, ComparedRef Right, CommitDetail Changes, int LeftCount, int RightCount);

public sealed partial class Repository
{
    static string[] DiffRange(ComparedRef left, ComparedRef right) =>
        left.WorkingTree ? ["-R", right.Id]
        : right.WorkingTree ? [left.Id]
        : [left.Id, right.Id];

    public Task<BranchComparison> CompareWorkingTree(HistoryTarget target, CancellationToken ct = default) =>
        CompareBranches(new(target.Caption, target.Id, CommitId(target.Id)), new(Strings.WorkingTreeTrackedFiles, "", ""), ct);

    public async Task<BranchComparison> CompareBranches(string left, string leftName, string right, string rightName, CancellationToken ct = default)
    {
        var ids = await Task.WhenAll(ResolveCommit(left, ct), ResolveCommit(right, ct));
        var a = new ComparedRef(leftName, left, ids[0]);
        var b = new ComparedRef(rightName, right, ids[1]);
        return await CompareBranches(a, b, ct);
    }

    public async Task<BranchComparison> CompareBranches(ComparedRef left, ComparedRef right, CancellationToken ct = default)
    {
        int lc = 0,
            rc = 0;
        var summary = Run(["diff", "--no-ext-diff", "--no-textconv", "--raw", "--numstat", "-z", "-M", .. DiffRange(left, right), "--"], ct: ct);
        if (!left.WorkingTree && !right.WorkingTree)
        {
            var counts = Run(["rev-list", "--left-right", "--count", left.Id + "..." + right.Id, "--"], ct: ct);
            await Task.WhenAll(summary, counts);
            var pair = (await counts).Require().Trim().Split('\t');
            lc = int.Parse(pair[0]);
            rc = int.Parse(pair[1]);
        }
        return new(left, right, CommitDetail.ParseChanges((await summary).Require()), lc, rc);
    }

    public async Task<string> FileComparison(BranchComparison comparison, FileDelta file, CancellationToken ct = default)
    {
        if (file.Binary)
            return Strings.BinaryFile;
        string[] paths = file.Previous == null ? [file.Path] : [file.Previous, file.Path];
        return (
            await Run(["diff", DiffAlgorithmFlag, .. PreviewFlags, "--no-ext-diff", "--no-textconv", "-M", .. DiffRange(comparison.Left, comparison.Right), "--", .. paths], ct: ct)
        ).Require();
    }

    public async Task SaveComparison(BranchComparison comparison, string destination, CancellationToken ct = default)
    {
        var path = Path.GetFullPath(destination);
        if (File.Exists(path))
            throw new InvalidOperationException(Strings.FileAlreadyExistsChooseAnotherName);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            (await Run(["diff", "--no-ext-diff", "--no-textconv", "-M", "--binary", "--output=" + tmp, .. DiffRange(comparison.Left, comparison.Right), "--"], ct: ct)).Require();
            File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }
}
