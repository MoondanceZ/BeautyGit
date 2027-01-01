namespace BeautyGit.Core;

public enum ResetMode
{
    Soft,
    Mixed,
    Hard,
}

public enum CommitAction
{
    CherryPick,
    Revert,
}

public sealed record PendingCommit(CommitAction Action, string Id);

public sealed record HistoryTarget(Revision Commit, string Branch, string? Head)
{
    public string Id => Commit.Id;
    public string Caption =>
        Commit
            .Labels.Where(l => l.Reference.StartsWith("refs/heads/") || l.Remote || l.Tag)
            .OrderBy(l =>
                l.Current ? 0
                : l.Tag ? 3
                : l.Remote ? 2
                : 1
            )
            .FirstOrDefault()
            ?.Name
        ?? Id[..10];
}

public sealed record CommitText(string Message, string Author, string Committer, string AuthorDate, string CommitDate);

public sealed partial class Repository
{
    static string CommitId(string id) => id.Length is 40 or 64 && id.All(char.IsAsciiHexDigit) ? id : throw new ArgumentException(Strings.InvalidCommitID);

    public async Task<bool> IsAncestor(string id, string head, CancellationToken ct = default)
    {
        var result = await Run(["merge-base", "--is-ancestor", CommitId(id), CommitId(head)], ct: ct);
        if (result.Code != 0 && result.Code != 1)
            result.Require();
        return result.Code == 0;
    }

    public async Task<CommitText> ReadCommitText(string id, CancellationToken ct = default)
    {
        var fields = (await Run(["show", "-s", "--no-show-signature", "--no-notes", "--format=%B%x00%an <%ae>%x00%cn <%ce>%x00%ai%x00%ci", CommitId(id), "--"], ct: ct))
            .Require()
            .TrimEnd('\r', '\n')
            .Split('\0');
        return new(fields[0].TrimEnd('\r', '\n'), fields[1], fields[2], fields[3], fields[4]);
    }

    async Task VerifyTarget(HistoryTarget target, CancellationToken ct)
    {
        CommitId(target.Id);
        if (target.Head == null)
            throw new InvalidOperationException(Strings.CheckOutACommitFirst);
        await ValidateHead(target.Branch, target.Head, ct);
    }

    public async Task CreateAt(HistoryTarget target, string name, bool tag, bool checkout = false, string? annotation = null, CancellationToken ct = default)
    {
        var id = CommitId(target.Id);
        name = name.Trim();
        if (name.Length == 0 || name.StartsWith('-') || name == "HEAD" || (await Run(["check-ref-format", (tag ? "refs/tags/" : "refs/heads/") + name], ct: ct)).Code != 0)
            throw new ArgumentException(tag ? Strings.EnterAValidTagName : Strings.EnterAValidBranchName);
        if (tag)
        {
            if (string.IsNullOrWhiteSpace(annotation))
                await Git("tag", "--no-sign", "--", name, id);
            else
                (await Run(["tag", "--no-sign", "-a", "-F", "-", "--", name, id], annotation.Trim() + "\n", ct)).Require();
        }
        else if (checkout)
        {
            await VerifyTarget(target, ct);
            (await Run(["switch", "--no-track", "-c", name, id], ct: ct)).Require();
        }
        else
            await Git("branch", "--no-track", "--", name, id);
    }

    public async Task DetachAt(HistoryTarget target, CancellationToken ct = default)
    {
        await VerifyTarget(target, ct);
        (await Run(["switch", "--detach", target.Id], ct: ct)).Require();
    }

    public async Task ResetAt(HistoryTarget target, ResetMode mode, CancellationToken ct = default)
    {
        if (target.Branch == "HEAD")
            throw new InvalidOperationException(Strings.CheckOutALocalBranchFirst);
        var flag = mode switch
        {
            ResetMode.Soft => "--soft",
            ResetMode.Mixed => "--mixed",
            ResetMode.Hard => "--hard",
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        await VerifyTarget(target, ct);
        (await Run(["reset", flag, "--no-recurse-submodules", target.Id, "--"], ct: ct)).Require();
    }

    internal PendingCommit? ReadPendingCommit()
    {
        if (ReadRebase() != null)
            return null;
        foreach (var (file, kind) in new[] { ("CHERRY_PICK_HEAD", CommitAction.CherryPick), ("REVERT_HEAD", CommitAction.Revert) })
        {
            var path = Path.Combine(gitDirectory, file);
            if (File.Exists(path))
                return new(kind, File.ReadAllText(path).Trim());
        }
        return null;
    }

    static string Operation(CommitAction action) =>
        action switch
        {
            CommitAction.CherryPick => "cherry-pick",
            CommitAction.Revert => "revert",
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

    public async Task ApplyCommit(HistoryTarget target, CommitAction action, bool autoCommit = true, bool appendSource = true, int mainline = 0, CancellationToken ct = default)
    {
        await VerifyTarget(target, ct);
        if (await HasStagedChanges(ct))
            throw new InvalidOperationException(Strings.CommitOrUnstageExistingChangesFirst);
        var args = new List<string> { Operation(action), "--no-edit" };
        if (target.Commit.Parents.Length > 1)
        {
            if (mainline < 1 || mainline > target.Commit.Parents.Length)
                throw new ArgumentException(Strings.ChooseTheMainlineParent);
            args.AddRange(["-m", mainline.ToString()]);
        }
        if (!autoCommit)
            args.Add("--no-commit");
        if (action == CommitAction.CherryPick && appendSource)
            args.Add("-x");
        args.Add(target.Id);
        var result = await Run([.. args], ct: ct);
        // Git may also pause on an empty cherry-pick. Keep its continue/skip/abort controls available.
        if (result.Code != 0 && ReadPendingCommit()?.Id == target.Id)
            return;
        await FinishIntegration(result);
    }

    public async Task ResumeCommit(PendingCommit expected, RebaseAction action, CancellationToken ct = default)
    {
        if (ReadPendingCommit() != expected)
            throw new InvalidOperationException(Strings.OperationChangedRefreshAndTryAgain);
        if (action == RebaseAction.Continue && await HasConflicts())
            throw new InvalidOperationException(Strings.ResolveAndStageConflictsFirst);
        var flag = action switch
        {
            RebaseAction.Continue => "--continue",
            RebaseAction.Skip => "--skip",
            RebaseAction.Abort => "--abort",
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        var result = await Run(["-c", "core.editor=true", Operation(expected.Action), flag], ct: ct);
        if (action != RebaseAction.Abort && result.Code != 0 && await HasConflicts())
            return;
        result.Require();
    }

    public async Task SaveCommit(Revision revision, string destination, bool archive, CancellationToken ct = default)
    {
        var id = CommitId(revision.Id);
        if (archive)
        {
            await ArchiveRevision(id, destination, ct);
            return;
        }
        var path = Path.GetFullPath(destination);
        if (File.Exists(path))
            throw new InvalidOperationException(Strings.FileAlreadyExistsChooseAnotherName);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // format-patch normally skips merges. Explicitly export the first-parent delta for those.
            string[] args =
                revision.Parents.Length > 1
                    ? ["diff", "--no-ext-diff", "--no-textconv", "--binary", "--output=" + tmp, CommitId(revision.Parents[0]), id, "--"]
                    : ["format-patch", "--no-signature", "--no-ext-diff", "--no-textconv", "--binary", "--root", "--always", "-1", "--output=" + tmp, id, "--"];
            (await Run(args, ct: ct)).Require();
            File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }

    public async Task PushThrough(HistoryTarget target, RemoteRef upstream, CancellationToken ct = default)
    {
        await VerifyTarget(target, ct);
        var reference = await Optional("rev-parse", "--symbolic-full-name", "@{upstream}");
        if (
            reference != upstream.Reference
            || await ResolveCommit(reference, ct) != upstream.Tip
            || await Optional("config", "--get", "branch." + target.Branch + ".remote") != upstream.Remote
            || await Optional("config", "--get", "branch." + target.Branch + ".merge") != upstream.Source
            || !await IsAncestor(upstream.Tip, target.Id, ct)
            || !await IsAncestor(target.Id, target.Head!, ct)
        )
            throw new InvalidOperationException(Strings.UpstreamChangedOrFastForwardUnavailableFetch);
        (await Run(["push", "--no-follow-tags", "--", upstream.Remote, target.Id + ":" + upstream.Source], ct: ct)).Require();
    }

    public async Task UpdateTagAt(string tag, string id, string? pushRemote, CancellationToken ct = default)
    {
        var reference = "refs/tags/" + tag;
        var value = (await Run(["rev-parse", "--verify", "--end-of-options", reference], ct: ct)).Require().Trim();
        if (await ResolveCommit(value, ct) != CommitId(id))
            throw new InvalidOperationException(Strings.TheTagTargetChangedRefreshAndTry);
        if (pushRemote == null)
            await Git("update-ref", "--no-deref", "-d", reference, value);
        else
        {
            if (!Lines(await Git("remote")).Contains(pushRemote))
                throw new ArgumentException(Strings.SelectAConfiguredRemote);
            (await Run(["push", "--no-follow-tags", "--", pushRemote, value + ":" + reference], ct: ct)).Require();
        }
    }
}
