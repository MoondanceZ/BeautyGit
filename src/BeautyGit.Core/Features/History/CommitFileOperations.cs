namespace BeautyGit.Core;

public sealed partial class Repository
{
    async Task<string> EmptyTreeId(CancellationToken ct) => (await Run(["hash-object", "-t", "tree", "--stdin"], "", ct)).Require().Trim();

    public async Task ExportCommitFilePatch(Revision revision, FileDelta file, string destination, CancellationToken ct = default)
    {
        var id = CommitId(revision.Id);
        WorkPath(file.Path);
        if (file.Previous != null)
            WorkPath(file.Previous);
        var path = Path.GetFullPath(destination);
        if (File.Exists(path))
            throw new InvalidOperationException(Strings.FileAlreadyExistsChooseAnotherName);
        var parent = revision.Parents.Length > 0 ? CommitId(revision.Parents[0]) : await EmptyTreeId(ct);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            List<string> args = ["diff", "--no-ext-diff", "--no-textconv", "--binary", "-M", "--output=" + tmp, parent, id, "--"];
            if (file.Previous != null)
                args.Add(file.Previous);
            args.Add(file.Path);
            (await Run([.. args], ct: ct)).Require();
            File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }

    public async Task ExternalCommitFileDiff(Revision revision, FileDelta file, string tool, CancellationToken ct = default)
    {
        var id = CommitId(revision.Id);
        WorkPath(file.Path);
        if (file.Previous != null)
            WorkPath(file.Previous);
        var tools = await ReadFileTools();
        if (string.IsNullOrWhiteSpace(tool) || tool != tools.Diff)
            throw new InvalidOperationException(Strings.CheckGitSDiffToolSetting);
        var parent = revision.Parents.Length > 0 ? CommitId(revision.Parents[0]) : await EmptyTreeId(ct);
        List<string> args = ["difftool", "--no-prompt", "--tool=" + tool, parent, id, "--"];
        if (file.Previous != null)
            args.Add(file.Previous);
        args.Add(file.Path);
        (await Run([.. args], ct: ct)).Require();
    }

    public async Task RestoreFileFromCommit(Revision revision, FileDelta file, bool parentVersion, CancellationToken ct = default)
    {
        var id = CommitId(revision.Id);
        var currentPath = WorkPath(file.Path);
        var previousPath = file.Previous != null ? WorkPath(file.Previous) : null;
        if (await HasConflicts())
            throw new InvalidOperationException(Strings.ResolveWorkingTreeConflictsFirst);

        if (!parentVersion)
        {
            if (file.Status == 'D')
            {
                if (File.Exists(currentPath))
                    File.Delete(currentPath);
                return;
            }
            (await Run(["restore", "--worktree", "--source=" + id, "--", file.Path], ct: ct)).Require();
            return;
        }

        if (revision.Parents.Length == 0 || file.Status == 'A')
        {
            if (File.Exists(currentPath))
                File.Delete(currentPath);
            return;
        }

        var parent = CommitId(revision.Parents[0]);
        if (file.Status == 'R' && file.Previous != null && previousPath != null)
        {
            (await Run(["restore", "--worktree", "--source=" + parent, "--", file.Previous], ct: ct)).Require();
            if (!Projects.Paths.Equals(currentPath, previousPath) && File.Exists(currentPath))
                File.Delete(currentPath);
            return;
        }

        (await Run(["restore", "--worktree", "--source=" + parent, "--", file.Path], ct: ct)).Require();
    }

    public Task RestoreTreeFileFromCommit(Revision revision, string relativePath, CancellationToken ct = default) =>
        RestoreFileFromCommit(revision, new FileDelta(relativePath, null, 'M', 0, 0, false), false, ct);

    public async Task ExportCommitFileAs(Revision revision, string relativePath, string destination, CancellationToken ct = default)
    {
        var id = CommitId(revision.Id);
        WorkPath(relativePath);
        var path = Path.GetFullPath(destination);
        if (File.Exists(path))
            throw new InvalidOperationException(Strings.FileAlreadyExistsChooseAnotherName);
        var spec = id + ":" + relativePath;
        var raw = await Runner.RunBytes(
            Root,
            GitInstallation.Executable,
            ["--no-pager", "--literal-pathspecs", "-c", "core.quotepath=false", "cat-file", "blob", spec],
            ct: ct,
            maxBytes: 128 * 1024 * 1024
        );
        if (raw.Code != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(raw.Error) ? Strings.CouldNotExportFile : raw.Error.Trim());
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tmp, raw.Output, ct);
            File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }
}
