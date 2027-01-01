namespace BeautyGit.Core;

public sealed record TagMetadata(string Name, string Reference, string ObjectId, string CommitId, bool Annotated, string Message);

public sealed record TagRemoteFailure(string Remote, string Error);

public sealed record TagSyncResult(string[] Succeeded, TagRemoteFailure[] Failed);

public sealed record TagOverview(bool Annotated, string Tagger, string Date, string Message, Revision? Commit);

public sealed partial class Repository
{
    public async Task<TagOverview> ReadTagOverview(string name, CancellationToken ct = default)
    {
        var reference = "refs/tags/" + name;
        const string format = "--format=%(objectname)%00%(objecttype)%00%(taggername) %(taggeremail)%00%(taggerdate:short)%00%(contents)";
        var fields = (await Run(["for-each-ref", format, "--", reference], ct: ct)).Require().Split('\0', 5);
        if (fields.Length != 5)
            throw new InvalidOperationException(Strings.TheTagChangedRefreshAndTryAgain);
        var annotated = fields[1] == "tag";
        // Peel annotated tags against the same object even if the ref moves while loading.
        var target = await Run(["rev-parse", "--verify", "--quiet", CommitId(fields[0]) + "^{commit}"], ct: ct);
        if (target.Code != 0)
            return new(annotated, "", "", await TagInfo(name), null);
        var commit = ParseHistory((await Run(["log", "--no-walk", .. HistoryFormat, "-z", CommitId(target.Output.Trim()), "--"], ct: ct)).Require()).Single();
        return new(annotated, fields[2].Trim(), fields[3], annotated ? fields[4].TrimEnd() : "", commit);
    }

    public async Task<TagMetadata> ReadTag(string tag, CancellationToken ct = default)
    {
        var reference = "refs/tags/" + tag;
        var objectId = (await Run(["rev-parse", "--verify", "--end-of-options", reference], ct: ct)).Require().Trim();
        var commitId = await ResolveCommit(objectId, ct);
        var type = (await Run(["cat-file", "-t", objectId], ct: ct)).Require().Trim();
        var annotated = string.Equals(type, "tag", StringComparison.Ordinal);
        var message = annotated ? (await Run(["for-each-ref", "--format=%(contents)", "--", reference], ct: ct)).Require().TrimEnd('\r', '\n') : "";
        return new(tag, reference, objectId, commitId, annotated, message);
    }

    public async Task CreateTag(string targetRef, string name, bool annotated, string? message = null, CancellationToken ct = default)
    {
        var id = await ResolveCommit(targetRef, ct);
        name = name.Trim();
        if (name.Length == 0 || name.StartsWith('-') || name == "HEAD" || (await Run(["check-ref-format", "refs/tags/" + name], ct: ct)).Code != 0)
            throw new ArgumentException(Strings.EnterAValidTagName);
        if (!annotated)
            await Git("tag", "--no-sign", "--", name, id);
        else if (string.IsNullOrWhiteSpace(message))
            (await Run(["tag", "--no-sign", "-a", "-m", "", "--", name, id], ct: ct)).Require();
        else
            (await Run(["tag", "--no-sign", "-a", "-F", "-", "--", name, id], message.Trim() + "\n", ct)).Require();
    }

    public async Task CreateBranchAt(string targetRef, string name, bool checkout = false, CancellationToken ct = default)
    {
        var id = await ResolveCommit(targetRef, ct);
        name = name.Trim();
        if (name.Length == 0 || name.StartsWith('-') || name == "HEAD" || (await Run(["check-ref-format", "refs/heads/" + name], ct: ct)).Code != 0)
            throw new ArgumentException(Strings.EnterAValidBranchName);
        if (checkout)
            (await Run(["switch", "--no-track", "-c", name, id], ct: ct)).Require();
        else
            await Git("branch", "--no-track", "--", name, id);
    }

    public async Task<TagSyncResult> PushTagToRemotes(string tag, string[] remotes, string? expectedCommit = null, CancellationToken ct = default)
    {
        var reference = "refs/tags/" + tag;
        var value = (await Run(["rev-parse", "--verify", "--end-of-options", reference], ct: ct)).Require().Trim();
        if (expectedCommit != null && await ResolveCommit(value, ct) != CommitId(expectedCommit))
            throw new InvalidOperationException(Strings.TheTagTargetChangedRefreshAndTry);
        var configured = Lines(await Git("remote")).ToHashSet(StringComparer.Ordinal);
        var targets = remotes.Distinct(StringComparer.Ordinal).ToArray();
        if (targets.Length == 0 || targets.Any(r => !configured.Contains(r)))
            throw new ArgumentException(Strings.SelectAConfiguredRemote);
        List<string> succeeded = [];
        List<TagRemoteFailure> failed = [];
        foreach (var remote in targets)
        {
            var result = await Run(["push", "--no-follow-tags", "--", remote, value + ":" + reference], ct: ct);
            if (result.Code == 0)
                succeeded.Add(remote);
            else
                failed.Add(new(remote, FirstTagError(result)));
        }
        return new([.. succeeded], [.. failed]);
    }

    public async Task DeleteLocalTag(string tag, string? expectedCommit = null, CancellationToken ct = default)
    {
        var reference = "refs/tags/" + tag;
        var value = (await Run(["rev-parse", "--verify", "--end-of-options", reference], ct: ct)).Require().Trim();
        if (expectedCommit != null && await ResolveCommit(value, ct) != CommitId(expectedCommit))
            throw new InvalidOperationException(Strings.TheTagTargetChangedRefreshAndTry);
        await Git("update-ref", "--no-deref", "-d", reference, value);
    }

    public async Task<TagSyncResult> DeleteRemoteTag(string tag, string[] remotes, CancellationToken ct = default)
    {
        var reference = "refs/tags/" + tag;
        var configured = Lines(await Git("remote")).ToHashSet(StringComparer.Ordinal);
        var targets = remotes.Distinct(StringComparer.Ordinal).ToArray();
        if (targets.Length == 0 || targets.Any(r => !configured.Contains(r)))
            throw new ArgumentException(Strings.SelectAConfiguredRemote);
        List<string> succeeded = [];
        List<TagRemoteFailure> failed = [];
        foreach (var remote in targets)
        {
            var result = await Run(["push", "--no-follow-tags", "--", remote, ":" + reference], ct: ct);
            if (result.Code == 0)
                succeeded.Add(remote);
            else
                failed.Add(new(remote, FirstTagError(result)));
        }
        return new([.. succeeded], [.. failed]);
    }

    public Task<MergePlan> PrepareMergeTag(string current, string head, string tag, CancellationToken ct = default) => MergePlanFor(current, head, tag, "refs/tags/" + tag, ct);

    public Task ArchiveTag(string tag, string destination, CancellationToken ct = default) => ArchiveRevision("refs/tags/" + tag, destination, ct);

    static string FirstTagError(CommandResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(line) ? Strings.ExitCode(result.Code) : line.Trim();
    }
}
