using System.Security.Cryptography;
using System.Text;

namespace BeautyGit.Core;

public enum WorkAction
{
    Discard,
    MarkResolved,
    Ours,
    Theirs,
}

public sealed class WorkReviewChangedException(string message) : InvalidOperationException(message);

public sealed record WorkReview(WorkAction Action, Change[] Files, string Index, string[] Fingerprints, string[] Removed);

public sealed partial class Repository
{
    public string WorkPath(string path)
    {
        if (
            string.IsNullOrWhiteSpace(path)
            || Path.IsPathRooted(path)
            || path.Contains('\0')
            || path.Split('/').Any(x => x is "" or "." or ".." || x.Equals(".git", StringComparison.OrdinalIgnoreCase))
            || OperatingSystem.IsWindows() && (path.Contains('\\') || path.Contains(':'))
        )
            throw new ArgumentException("无效的仓库文件路径。");
        var local = Path.GetFullPath(Path.Combine(Root, path));
        if (Path.GetRelativePath(Root, local).Replace('\\', '/') != path.Replace('\\', '/'))
            throw new ArgumentException("文件必须位于当前仓库内。");
        return local;
    }

    string CheckedPath(string path)
    {
        var full = WorkPath(path);
        for (var p = full; p != null && !Projects.Paths.Equals(p, Root); p = Path.GetDirectoryName(p))
            if (new FileInfo(p).LinkTarget != null)
                throw new InvalidOperationException("请先手动检查符号链接或目录联接。");
        return full;
    }

    string CheckedFile(string path)
    {
        var full = CheckedPath(path);
        if (Directory.Exists(full))
            throw new InvalidOperationException("目录和子模块请在各自的仓库中处理。");
        return full;
    }

    // Git diff has no --pathspec-from-file. Bound each argument list on Windows
    // and keep both sides of a staged rename in the same batch.
    static IEnumerable<string[]> WorkBatches(IEnumerable<Change> files, bool staged)
    {
        List<string> batch = [];
        var length = 0;
        foreach (var file in files)
        {
            string[] names = staged && file.Index == 'R' && file.From != null ? [file.From, file.Path] : [file.Path];
            var add = names.Sum(s => s.Length + 4);
            if (length + add > 20000 && batch.Count > 0)
            {
                yield return [.. batch];
                batch.Clear();
                length = 0;
            }
            batch.AddRange(names);
            length += add;
        }
        if (batch.Count > 0)
            yield return [.. batch];
    }

    static string PathsInput(IEnumerable<string> names) => string.Concat(names.Distinct().Select(n => n + "\0"));

    async Task VerifyFiles(Change[] files, CancellationToken ct)
    {
        if (files.Length == 0)
            throw new ArgumentException("请先选择文件。");
        foreach (var file in files)
        {
            WorkPath(file.Path);
            if (file.From != null)
                WorkPath(file.From);
        }
        var status = (await Run(["status", "--porcelain=v1", "-z", "--untracked-files=all"], ct: ct)).Require();
        var current = ParseStatus(status).ToHashSet();
        if (files.Any(c => !current.Contains(c)))
            throw new WorkReviewChangedException("所选文件的状态已变化，请刷新后再试。");
    }

    public async Task StageFiles(Change[] files, bool unstage, CancellationToken ct = default)
    {
        await VerifyFiles(files, ct);
        if (files.Any(c => unstage ? !c.Staged : !c.Unstaged))
            throw new InvalidOperationException("请在同一个分组内选择可操作的文件。");
        string[] operation =
            !unstage ? ["add", "-A"]
            : await Optional("rev-parse", "--verify", "HEAD") != null ? ["restore", "--staged"]
            : ["rm", "--cached", "-q"];
        var names = WorkBatches(files, unstage).SelectMany(x => x);
        (await Run([.. operation, "--pathspec-from-file=-", "--pathspec-file-nul"], PathsInput(names), ct)).Require();
    }

    public async Task<string> SelectedPatch(Change[] files, CancellationToken ct = default) =>
        (await PrepareCommitPatch(files, CommitPatchPlanner.DefaultDiffBudget, ct)).CompactDiff;

    public async Task ExportWorkPatch(Change[] files, bool staged, string destination, CancellationToken ct = default)
    {
        await VerifyFiles(files, ct);
        if (files.Any(f => staged ? !f.Staged : !f.Unstaged))
            throw new InvalidOperationException("只能导出同一分组的修改。");
        var path = Path.GetFullPath(destination);
        if (File.Exists(path))
            throw new InvalidOperationException("文件已存在，请选择其他文件名。");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp",
            part = temp + ".part";
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                async Task WritePart(string[] paths, bool added)
                {
                    string[] opts =
                        added ? ["--no-index"]
                        : staged ? ["--cached", "-M"]
                        : [];
                    var result = await Run(
                        ["diff", .. opts, "--no-ext-diff", "--no-textconv", "--binary", "--no-color", "--src-prefix=a/", "--dst-prefix=b/", "--output=" + part, "--", .. paths],
                        ct: ct
                    );
                    if (!added || result.Code != 1)
                        result.Require();
                    await using var source = File.OpenRead(part);
                    await source.CopyToAsync(output, ct);
                }
                foreach (var paths in WorkBatches(files.Where(c => c.Index != '?'), staged))
                    await WritePart(paths, false);
                foreach (var file in files.Where(c => c.Index == '?'))
                {
                    CheckedFile(file.Path);
                    await WritePart(["/dev/null", file.Path], true);
                }
                if (output.Length == 0)
                    throw new InvalidOperationException("所选文件没有可导出的差异。");
            }
            File.Move(temp, path);
        }
        finally
        {
            File.Delete(part);
            File.Delete(temp);
        }
    }

    public async Task<WorkReview> ReviewWork(Change[] files, WorkAction action, CancellationToken ct = default)
    {
        await VerifyFiles(files, ct);
        if (files.Any(c => action == WorkAction.Discard ? !c.Unstaged : !c.Conflict))
            throw new InvalidOperationException("所选文件不能执行此操作。");
        List<string> fingerprints = [],
            removed = [];
        StringBuilder entries = new();
        foreach (var paths in WorkBatches(files, false))
            entries.Append((await Run(["ls-files", "--stage", "-z", "--", .. paths], ct: ct)).Require());
        var index = entries.ToString();
        var stages = index.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(row => row.Split('\t', 2)).Select(x => (Path: x[1], Stage: x[0][^1])).ToHashSet();
        foreach (var c in files)
        {
            var file = CheckedFile(c.Path);
            if (File.Exists(file))
            {
                await using var input = File.OpenRead(file);
                fingerprints.Add(Convert.ToHexString(await SHA256.HashDataAsync(input, ct)));
            }
            else
                fingerprints.Add("-");
            if (
                action == WorkAction.Discard && c.Index == '?'
                || action is WorkAction.Ours or WorkAction.Theirs && !stages.Contains((c.Path, action == WorkAction.Ours ? '2' : '3'))
            )
                removed.Add(c.Path);
        }
        return new(action, [.. files], index, [.. fingerprints], [.. removed]);
    }

    public async Task ApplyWork(WorkReview review, CancellationToken ct = default)
    {
        var fresh = await ReviewWork(review.Files, review.Action, ct);
        if (review.Index != fresh.Index || !review.Fingerprints.SequenceEqual(fresh.Fingerprints) || !review.Removed.SequenceEqual(fresh.Removed))
            throw new WorkReviewChangedException("确认期间文件内容或暂存状态已变化，操作已停止。");
        string[] scope = ["--pathspec-from-file=-", "--pathspec-file-nul"];
        var names = review.Files.Select(x => x.Path).ToArray();
        var kept = PathsInput(names.Except(fresh.Removed));
        if (review.Action == WorkAction.Discard)
        {
            if (fresh.Removed.Length > 0 && !OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("回收站操作需要 Windows。");
            // One literal path can go straight to Git. Keep multi-file restores
            // in a single command even when the path list exceeds the OS limit.
            if (kept.Length > 0)
            {
                var result = names.Length == 1 ? await Run(["restore", "--worktree", "--", names[0]], ct: ct) : await Run(["restore", "--worktree", .. scope], kept, ct);
                result.Require();
            }
            foreach (var name in fresh.Removed)
            {
                ct.ThrowIfCancellationRequested();
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                    CheckedFile(name),
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
                    Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException
                );
            }
            return;
        }
        if (review.Action is WorkAction.Ours or WorkAction.Theirs)
        {
            if (kept.Length > 0)
                (await Run(["restore", "--worktree", review.Action == WorkAction.Ours ? "--ours" : "--theirs", .. scope], kept, ct)).Require();
            if (fresh.Removed.Length > 0)
                (await Run(["rm", "-f", "--quiet", .. scope], PathsInput(fresh.Removed), ct)).Require();
        }
        if (kept.Length > 0)
            (await Run(["add", "-A", .. scope], kept, ct)).Require();
    }
}
