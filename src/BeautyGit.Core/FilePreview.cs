using System.Buffers;
using System.Text;

namespace BeautyGit.Core;

public sealed record FileRef(string Path, string? Tree);

// Tree is a fixed revision, Git's stage-zero index prefix, or null for the working file.
public sealed record FileVersion(string Path, string? Tree, bool Deleted = false, bool Binary = false, FileRef? Before = null, bool Added = false)
{
    public const string Index = ":0";

    public static FileVersion At(Revision revision, FileDelta file)
    {
        bool deleted = file.Status == 'D';
        bool added = file.Status == 'A' || revision.Parents.Length == 0;
        string tree = deleted ? revision.Parents[0] : revision.Id;
        FileRef? before = !added && !deleted && revision.Parents.Length > 0 ? new(file.Previous ?? file.Path, revision.Parents[0]) : null;
        return new(file.Path, tree, deleted, file.Binary, before, added);
    }

    public static FileVersion At(BranchComparison pair, FileDelta file)
    {
        bool deleted = file.Status == 'D';
        bool added = file.Status == 'A';
        var side = deleted ? pair.Left : pair.Right;
        FileRef? before = !added && !deleted ? new(file.Previous ?? file.Path, pair.Left.WorkingTree ? null : pair.Left.Id) : null;
        return new(file.Path, side.WorkingTree ? null : side.Id, deleted, file.Binary, before, added);
    }

    public static FileVersion At(StashPreview stash, FileDelta file)
    {
        bool deleted = file.Status == 'D';
        bool added = file.Status == 'A';
        var entry = stash.Entry;
        string tree =
            deleted ? entry.Parents[0]
            : stash.Index ? entry.Parents[1]
            : added && stash.Untracked.Contains(file.Path) ? entry.Parents[2]
            : entry.Id;
        FileRef? before = !added && !deleted ? new(file.Previous ?? file.Path, entry.Parents[0]) : null;
        return new(file.Path, tree, deleted, file.Binary, before, added);
    }

    public static FileVersion At(Change file, bool staged, string? head)
    {
        char status =
            staged ? file.Index
            : file.Index == '?' ? '?'
            : file.Tree;
        bool deleted = status == 'D';
        bool added = status is 'A' or '?' or 'C';
        string? tree = staged ? (deleted ? head ?? "HEAD" : Index) : (deleted ? Index : null);
        FileRef? before = !added && !deleted && (!staged || head != null) ? new(staged ? file.From ?? file.Path : file.Path, staged ? head : Index) : null;
        return new(file.Path, tree, deleted, false, before, added);
    }
}

public sealed record FilePreview(string Text, string? Message = null);

public sealed partial class Repository
{
    static volatile string? legacyCatFile;

    public async Task<FilePreview> ReadFile(FileVersion version, CancellationToken ct = default)
    {
        const int limit = 1_048_576;
        const string tooLarge = "文件超过 1 MiB，已跳过内容预览。";
        if (version.Binary)
            return new("", "二进制文件");
        string text;
        if (version.Tree != null)
        {
            string spec = version.Tree + ":" + version.Path;
            if (spec.Contains('\0'))
                throw new ArgumentException("文件路径不能包含空字符。");
            // Size filtering and content now refer to the very same object,
            // even when another application updates the index during a read.
            string git = GitInstallation.Executable;
            if (legacyCatFile != git)
            {
                var batch = await Run(["cat-file", "--batch=%(objecttype)", "-Z", "--filter=blob:limit=" + (limit + 1)], spec + "\0", ct);
                if (batch.Code == 129)
                    legacyCatFile = git; // older Git lacking -Z or --filter
                else
                {
                    var raw = batch.Require().AsSpan();
                    if (raw.StartsWith("blob\0") && raw.Length >= 6 && raw[^1] == '\0')
                    {
                        var body = raw[5..^1];
                        if (body.Contains('\0'))
                            return new("", "二进制文件");
                        if (!body.IsEmpty && body[0] == '\uFEFF')
                            body = body[1..];
                        return body.IsEmpty ? new("", "空文件") : new(body.ToString());
                    }
                    if (raw.EndsWith(" excluded\0"))
                        return new("", tooLarge);
                    // For missing objects and non-blobs preserve Git's error message.
                }
            }
            var size = (await Run(["cat-file", "-s", spec], ct: ct)).Require();
            if (!long.TryParse(size, out long bytes) || bytes > limit)
                return new("", tooLarge);
            text = (await Run(["cat-file", "blob", spec], ct: ct)).Require();
        }
        else
        {
            await using var file = new FileStream(
                CheckedFile(version.Path),
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                4096,
                FileOptions.Asynchronous
            );
            long size = file.Length;
            if (size > limit)
                return new("", tooLarge);
            var buffer = ArrayPool<byte>.Shared.Rent((int)size);
            try
            {
                var bytes = buffer.AsMemory(0, (int)size);
                await file.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
                if (bytes.Span.Contains((byte)0))
                    return new("", "二进制文件");
                var preamble = Encoding.UTF8.Preamble;
                text = Encoding.UTF8.GetString(bytes.Span.StartsWith(preamble) ? bytes.Span[preamble.Length..] : bytes.Span);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            }
        }
        return text.Contains('\0') ? new("", "二进制文件")
            : text.Length == 0 ? new("", "空文件")
            : new(text);
    }
}
