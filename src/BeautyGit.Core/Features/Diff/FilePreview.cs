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
        var deleted = file.Status == 'D';
        var added = file.Status == 'A' || revision.Parents.Length == 0;
        var tree = deleted ? revision.Parents[0] : revision.Id;
        FileRef? before = !added && !deleted && revision.Parents.Length > 0 ? new(file.Previous ?? file.Path, revision.Parents[0]) : null;
        return new(file.Path, tree, deleted, file.Binary, before, added);
    }

    public static FileVersion At(BranchComparison pair, FileDelta file)
    {
        var deleted = file.Status == 'D';
        var added = file.Status == 'A';
        var side = deleted ? pair.Left : pair.Right;
        FileRef? before = !added && !deleted ? new(file.Previous ?? file.Path, pair.Left.WorkingTree ? null : pair.Left.Id) : null;
        return new(file.Path, side.WorkingTree ? null : side.Id, deleted, file.Binary, before, added);
    }

    public static FileVersion At(StashPreview stash, FileDelta file)
    {
        var deleted = file.Status == 'D';
        var added = file.Status == 'A';
        var entry = stash.Entry;
        var tree =
            deleted ? entry.Parents[0]
            : stash.Index ? entry.Parents[1]
            : added && stash.Untracked.Contains(file.Path) ? entry.Parents[2]
            : entry.Id;
        FileRef? before = !added && !deleted ? new(file.Previous ?? file.Path, entry.Parents[0]) : null;
        return new(file.Path, tree, deleted, file.Binary, before, added);
    }

    public static FileVersion At(Change file, bool staged, string? head)
    {
        var status =
            staged ? file.Index
            : file.Index == '?' ? '?'
            : file.Tree;
        var deleted = status == 'D';
        var added = status is 'A' or '?' or 'C';
        var tree = staged ? (deleted ? head ?? "HEAD" : Index) : (deleted ? Index : null);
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
        var tooLarge = Strings.PreviewSkippedFileExceeds1MiB;
        if (version.Binary)
            return new("", Strings.BinaryFile);
        string text;
        if (version.Tree != null)
        {
            var spec = version.Tree + ":" + version.Path;
            if (spec.Contains('\0'))
                throw new ArgumentException(Strings.FilePathsCannotContainNullCharacters);
            // Size filtering and content now refer to the very same object,
            // even when another application updates the index during a read.
            var git = GitInstallation.Executable;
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
                            return new("", Strings.BinaryFile);
                        if (!body.IsEmpty && body[0] == '\uFEFF')
                            body = body[1..];
                        return body.IsEmpty ? new("", Strings.EmptyFile) : new(body.ToString());
                    }
                    if (raw.EndsWith(" excluded\0"))
                        return new("", tooLarge);
                    // For missing objects and non-blobs preserve Git's error message.
                }
            }
            var size = (await Run(["cat-file", "-s", spec], ct: ct)).Require();
            if (!long.TryParse(size, out var bytes) || bytes > limit)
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
            var size = file.Length;
            if (size > limit)
                return new("", tooLarge);
            var buffer = ArrayPool<byte>.Shared.Rent((int)size);
            try
            {
                var bytes = buffer.AsMemory(0, (int)size);
                await file.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
                if (bytes.Span.Contains((byte)0))
                    return new("", Strings.BinaryFile);
                var preamble = Encoding.UTF8.Preamble;
                text = Encoding.UTF8.GetString(bytes.Span.StartsWith(preamble) ? bytes.Span[preamble.Length..] : bytes.Span);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            }
        }
        return text.Contains('\0') ? new("", Strings.BinaryFile)
            : text.Length == 0 ? new("", Strings.EmptyFile)
            : new(text);
    }
}
