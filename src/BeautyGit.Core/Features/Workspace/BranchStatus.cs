using System.Globalization;

namespace BeautyGit.Core;

public sealed record WorkspaceStatus(string? Branch, string? Head, string? Upstream, int Ahead, int Behind, Change[] Changes, string StagedVersion);

public sealed partial class Repository
{
    // One status invocation gives a consistent branch, HEAD, tracking counts and file list.
    public async Task<WorkspaceStatus> ReadWorkspace(CancellationToken ct = default, bool lightweight = true)
    {
        var raw = (
            await Run(["status", "--porcelain=v2", "-z", "--branch", lightweight ? "--no-ahead-behind" : "--ahead-behind", "--untracked-files=all"], ct: ct, log: !lightweight)
        ).Require();
        return ParseWorkspace(raw, lightweight);
    }

    static WorkspaceStatus ParseWorkspace(string raw, bool lightweight)
    {
        var staged = new System.Text.StringBuilder();
        var text = raw.AsSpan();
        var rows = text.Split('\0');
        Span<Range> fields = stackalloc Range[11];
        string? branch = null,
            head = null,
            upstream = null;
        int ahead = 0,
            behind = 0;
        var tracking = false;
        List<Change> changes = [];
        while (rows.MoveNext())
        {
            var row = text[rows.Current];
            if (row.Length == 0)
                continue;
            if (row[0] == '#')
            {
                var n = row.Split(fields[..4], ' ');
                if (n < 3)
                    continue;
                var value = row[fields[2]];
                switch (row[fields[1]])
                {
                    case "branch.oid":
                        head = value.SequenceEqual("(initial)") ? null : value.ToString();
                        break;
                    case "branch.head":
                        branch = value.SequenceEqual("(detached)") ? null : value.ToString();
                        break;
                    case "branch.upstream":
                        upstream = value.ToString();
                        break;
                    case "branch.ab":
                        if (lightweight)
                            break;
                        if (n < 4)
                            throw new InvalidDataException(Strings.IncompleteGitBranchStatus);
                        ahead = int.Parse(value, CultureInfo.InvariantCulture);
                        behind = -int.Parse(row[fields[3]], CultureInfo.InvariantCulture);
                        tracking = true;
                        break;
                }
                continue;
            }
            if (row[0] == '?')
            {
                changes.Add(new(row[2..].ToString(), '?', '?'));
                continue;
            }
            if (row[0] == '!')
                continue;
            // Skip just the fixed fields. The remaining path may start with spaces or contain newlines.
            var count = row[0] switch
            {
                '1' => 8,
                '2' => 9,
                'u' => 10,
                _ => throw new InvalidDataException(Strings.UnknownGitFileStatus),
            };
            if (row.Split(fields[..(count + 1)], ' ') != count + 1 || row[fields[1]].Length != 2 || row[fields[count]].IsEmpty)
                throw new InvalidDataException(Strings.IncompleteGitFileStatus);
            var path = row[fields[count]];
            string? from = null;
            if (row[0] == '2')
            {
                if (!rows.MoveNext() || text[rows.Current].IsEmpty)
                    throw new InvalidDataException(Strings.IncompleteGitFileStatus);
                from = text[rows.Current].ToString();
            }
            // Fingerprint the actual index entries reported by this exact status read.
            // Ignore worktree-only changes, including further edits to a partially staged file.
            if (row[0] != 'u' && row[2] != '.')
            {
                staged.Append(row[2]).Append(row[fields[4]]).Append(row[fields[7]]).Append('\0').Append(path).Append('\0').Append(from).Append('\0');
            }
            changes.Add(new(path.ToString(), row[2] == '.' ? ' ' : row[2], row[3] == '.' ? ' ' : row[3], from));
        }
        // When upstream has been deleted, Git still prints its name but omits branch.ab.
        return new(branch, head, tracking ? upstream : null, ahead, behind, [.. changes], staged.ToString());
    }

    public async Task CheckCommitSnapshot(Snapshot expected, CancellationToken ct = default)
    {
        var live = await ReadWorkspace(ct);
        if (
            live.Head != expected.Head
            || (live.Branch ?? "HEAD") != expected.Branch
            || File.Exists(Path.Combine(gitDirectory, "MERGE_HEAD")) != expected.Merging
            || ReadRebase() != expected.Rebase
            || ReadPendingCommit() != expected.Pending
            || live.StagedVersion != expected.StagedVersion
            || live.Changes.Any(c => c.Conflict)
        )
            throw new InvalidOperationException(Strings.BranchOrIndexChangedDraftKeptReview);
    }
}
