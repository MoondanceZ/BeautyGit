using System.Globalization;

namespace BeautyGit.Core;

public sealed record StashEntry(int Index, string Id, string[] Parents, DateTimeOffset When, string Subject)
{
    public string Reference => $"stash@{{{Index}}}";
    public string Branch =>
        Subject.IndexOf(": ", StringComparison.Ordinal) is > 0 and var i
            ? Subject[..i] switch
            {
                var s when s.StartsWith("On ") => s[3..],
                var s when s.StartsWith("WIP on ") => s[7..],
                _ => "",
            }
            : "";
    public string Message => Branch == "" ? Subject : Subject[(Subject.IndexOf(": ", StringComparison.Ordinal) + 2)..];
}

public enum StashMode
{
    All,
    KeepIndex,
    Staged,
}

public sealed record StashPreview(StashEntry Entry, bool Index, CommitDetail Changes, IReadOnlySet<string> Untracked);

public sealed partial class Repository
{
    public async Task<StashEntry[]> ReadStashes(CancellationToken ct = default)
    {
        var fields = (await Run(["stash", "list", "-z", "--format=%H%x00%P%x00%ct%x00%gs"], ct: ct)).Require().Split('\0');
        List<StashEntry> list = [];
        for (var i = 0; i + 3 < fields.Length; i += 4)
            list.Add(
                new(
                    list.Count,
                    fields[i],
                    fields[i + 1].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[i + 2], CultureInfo.InvariantCulture)).ToLocalTime(),
                    fields[i + 3]
                )
            );
        return [.. list];
    }

    async Task CheckStash(StashEntry entry)
    {
        if (entry.Index < 0 || await Optional("rev-parse", "--verify", entry.Reference) != CommitId(entry.Id))
            throw new InvalidOperationException(Strings.StashesChangedRefreshAndSelectAgain);
    }

    async Task CheckStashHead(Snapshot state, CancellationToken ct)
    {
        if (state.Head == null)
            throw new InvalidOperationException(Strings.CreateTheInitialCommitFirst);
        await ValidateHead(state.Branch, state.Head, ct);
        if ((await Git("ls-files", "--unmerged", "-z")).Length != 0)
            throw new InvalidOperationException(Strings.StashesResolveWorkingTreeConflictsFirst);
    }

    async Task VerifyStagedRemoval(string head, CancellationToken ct)
    {
        // Git can save a --staged entry before discovering that its reverse patch
        // no longer applies. Check against the worktree without touching the index.
        var patch = Path.Combine(gitDirectory, "beautygit-" + Guid.NewGuid().ToString("N") + ".patch");
        try
        {
            (
                await Run(
                    ["diff", "--cached", "--no-ext-diff", "--no-textconv", "--binary", "--no-color", "--src-prefix=a/", "--dst-prefix=b/", "--output=" + patch, head, "--"],
                    ct: ct
                )
            ).Require();
            var check = await Run(["apply", "--reverse", "--check", "--whitespace=nowarn", patch], ct: ct);
            if (check.Code != 0)
                throw new InvalidOperationException(Strings.StagedAndUnstagedChangesOverlapStashAll);
        }
        finally
        {
            File.Delete(patch);
        }
    }

    public async Task PushStash(
        Snapshot state,
        string message,
        StashMode mode = StashMode.All,
        bool includeUntracked = true,
        IReadOnlyList<Change>? selected = null,
        CancellationToken ct = default
    )
    {
        await CheckStashHead(state, ct);
        var actual = ParseStatus((await Run(["status", "--porcelain=v1", "-z", "--untracked-files=all"], ct: ct)).Require());
        if (!actual.SequenceEqual(state.Changes))
            throw new InvalidOperationException(Strings.WorkingTreeChangedRefreshAndSelectAgain);
        if (selected != null && mode != StashMode.All)
            throw new ArgumentException(Strings.StashingByFileIncludesAllChangesIn);
        if (mode == StashMode.Staged)
        {
            includeUntracked = false;
            if (actual.Any(c => c.Staged && c.Unstaged))
                await VerifyStagedRemoval(state.Head!, ct);
        }
        var scope = (selected ?? actual).Where(c => mode == StashMode.Staged ? c.Staged : includeUntracked || c.Index != '?').ToArray();
        if (scope.Length == 0)
            throw new InvalidOperationException(Strings.NoChangesToStashInThisScope);
        var available = actual.ToHashSet();
        if (scope.Any(c => !available.Contains(c)))
            throw new ArgumentException(Strings.SelectModifiedFilesInTheWorkingTree);
        var removed = selected == null ? [] : scope.Where(c => c.Index is 'D' or 'R').Select(c => c.From ?? c.Path).Distinct().ToArray();
        if (removed.Any(p => File.Exists(Path.Combine(Root, p)) || Directory.Exists(Path.Combine(Root, p))))
            throw new InvalidOperationException(Strings.ADeletedPathIsInUseAgain);
        var onlyDeletes = selected != null && scope.All(c => c.Index == 'D');
        if (onlyDeletes)
        {
            mode = StashMode.Staged;
            includeUntracked = false;
        }
        List<string> args = ["stash", "push", "--quiet"];
        if (includeUntracked)
            args.Add("--include-untracked");
        if (mode == StashMode.KeepIndex)
            args.Add("--keep-index");
        if (mode == StashMode.Staged)
            args.Add("--staged");
        if (!string.IsNullOrWhiteSpace(message))
            args.AddRange(["-m", message.Trim()]);
        string? input = null,
            indexFile = null,
            indexTree = null,
            resetPaths = null;
        static string Paths(IEnumerable<Change> changes) =>
            string.Concat(changes.SelectMany(c => c.From != null && c.Index == 'R' ? new[] { c.From, c.Path } : new[] { c.Path }).Distinct().Select(p => p + "\0"));
        var before = await ReadStashes(ct);
        try
        {
            if (selected != null)
            {
                // Staged removals are already in the stored index. Passing their old
                // paths makes Git fail during cleanup because they no longer exist.
                if (!onlyDeletes)
                {
                    input = string.Concat(scope.Where(c => c.Index != 'D').Select(c => c.Path).Distinct().Select(p => p + "\0"));
                    args.AddRange(["--pathspec-from-file=-", "--pathspec-file-nul"]);
                }
                // Even with pathspecs, Git snapshots the whole index. Give it only the
                // selected index entries so unrelated staged content stays private.
                if (removed.Length > 0 || actual.Except(scope).Any(c => c.Staged))
                {
                    indexFile = Path.Combine(gitDirectory, "beautygit-" + Guid.NewGuid().ToString("N") + ".index");
                    (await Run(["read-tree", state.Head!], ct: ct, indexFile: indexFile)).Require();
                    resetPaths = Paths(scope.Where(c => c.Staged));
                    if (resetPaths.Length > 0)
                    {
                        indexTree = (await Run(["write-tree"], ct: ct)).Require().Trim();
                        (
                            await Run(["restore", "--staged", "--source=" + indexTree, "--pathspec-from-file=-", "--pathspec-file-nul"], resetPaths, ct, indexFile: indexFile)
                        ).Require();
                    }
                }
            }
            // --keep-index internally checks out :/ and needs Git's pathspec magic.
            var result = await Run([.. args], input, ct, indexFile: indexFile, literalPaths: selected != null);
            var after = await ReadStashes(ct);
            var saved = after.Length != 0 && (after.Length != before.Length || after[0].Id != before[0].Id);
            if (result.Code != 0 && saved)
                throw new InvalidOperationException(Strings.StashSavedButCleanupWasIncompleteCheck + result.Error.Trim());
            result.Require();
            if (!saved)
                throw new InvalidOperationException(Strings.NoStashWasCreatedCheckTheSelected);
            if (indexTree != null)
            {
                if (await ResolveCommit("HEAD", ct) != state.Head || (await Git("write-tree")).Trim() != indexTree)
                    throw new InvalidOperationException(Strings.StashSavedTheIndexChangedSoSelected);
                (await Run(["restore", "--staged", "--source=" + state.Head, "--pathspec-from-file=-", "--pathspec-file-nul"], resetPaths, ct)).Require();
                // checkout-index without --force never overwrites a newly created file.
                if (removed.Length > 0 && !onlyDeletes)
                    (await Run(["checkout-index", "-z", "--stdin"], string.Join('\0', removed) + "\0", ct)).Require();
            }
        }
        finally
        {
            if (indexFile != null)
            {
                File.Delete(indexFile);
                File.Delete(indexFile + ".lock");
            }
        }
    }

    public async Task<StashPreview> PreviewStash(StashEntry entry, bool index = false, CancellationToken ct = default)
    {
        if (entry.Parents.Length < 2)
            throw new InvalidOperationException(Strings.StashBaseUnavailable);
        string[] opts = ["--no-ext-diff", "--no-textconv", "--raw", "--numstat", "-z", "-M"];
        var summary = Run(["diff", .. opts, entry.Parents[0], index ? entry.Parents[1] : entry.Id, "--"], ct: ct);
        if (index || entry.Parents.Length < 3)
            return new(entry, index, CommitDetail.ParseChanges((await summary).Require()), new HashSet<string>());
        var added = Run(["show", "--root", "--format=", "--no-show-signature", "--no-notes", .. opts, entry.Parents[2], "--"], ct: ct);
        await Task.WhenAll(summary, added);
        var tracked = CommitDetail.ParseChanges((await summary).Require());
        var extra = CommitDetail.ParseChanges((await added).Require()).Files;
        return new(entry, index, new("", [.. tracked.Files, .. extra]), extra.Select(f => f.Path).ToHashSet());
    }

    public async Task<string> StashFile(StashPreview preview, FileDelta file, CancellationToken ct = default)
    {
        if (file.Binary)
            return Strings.BinaryFile;
        var entry = preview.Entry;
        string[] paths = file.Previous == null ? [file.Path] : [file.Previous, file.Path];
        string[] args =
            preview.Untracked.Contains(file.Path) && file.Status == 'A'
                ? ["show", "--format=", "--root", "--no-show-signature", "--no-notes", entry.Parents[2]]
                : ["diff", entry.Parents[0], preview.Index ? entry.Parents[1] : entry.Id];
        return (await Run([.. args, DiffAlgorithmFlag, .. PreviewFlags, "--no-ext-diff", "--no-textconv", "-M", "--", .. paths], ct: ct)).Require();
    }

    public async Task ApplyStash(Snapshot state, StashEntry entry, bool pop, bool restoreIndex, CancellationToken ct = default)
    {
        await CheckStashHead(state, ct);
        await CheckStash(entry);
        if (restoreIndex && (await Git("diff", "--cached", "--name-only", "-z", "--")).Length > 0)
            throw new InvalidOperationException(Strings.SaveStagedChangesOrTurnOffRestore);
        string[] options = restoreIndex ? ["--index"] : [];
        (await Run(["stash", "apply", "--quiet", .. options, entry.Id], ct: ct)).Require();
        if (pop)
            await DropStash(entry, ct);
    }

    public async Task DropStash(StashEntry entry, CancellationToken ct = default)
    {
        await CheckStash(entry);
        (await Run(["stash", "drop", "--quiet", entry.Reference], ct: ct)).Require();
    }

    public async Task BranchFromStash(Snapshot state, StashEntry entry, string branch, CancellationToken ct = default)
    {
        branch = branch.Trim();
        await CheckStashHead(state, ct);
        if (branch.StartsWith('-') || branch == "HEAD" || (await Run(["check-ref-format", "refs/heads/" + branch], ct: ct)).Code != 0)
            throw new ArgumentException(Strings.EnterAValidNewBranchName);
        if (await HasLocalChanges())
            throw new InvalidOperationException(Strings.SaveYourWorkingTreeChangesFirst);
        await CheckStash(entry);
        (await Run(["stash", "branch", branch, entry.Reference], ct: ct)).Require();
    }

    public async Task ExportStash(StashEntry entry, string destination, CancellationToken ct = default)
    {
        var path = Path.GetFullPath(destination);
        if (File.Exists(path))
            throw new InvalidOperationException(Strings.FileAlreadyExistsChooseAnotherName);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            (await Run(["stash", "show", "--no-ext-diff", "--no-textconv", "--include-untracked", "--patch", "--binary", "--output=" + tmp, CommitId(entry.Id)], ct: ct)).Require();
            File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }
}
