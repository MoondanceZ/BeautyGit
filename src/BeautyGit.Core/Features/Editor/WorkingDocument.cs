using System.Text;

namespace BeautyGit.Core;

public enum FileSaveMode
{
    Delayed,
    OnBlur,
    Manual,
}

public sealed class FileChangedException() : IOException(Strings.FileChangedOrDeletedOnDiskYour);

public sealed partial class Repository
{
    // Keep Git's tracked/untracked and ignore semantics. The caller can discard paths
    // under collapsed directories without allocating a string for each file.
    public async Task ReadWorkingFiles(string folder, bool includeIgnored, Action<ReadOnlySpan<char>> visit, CancellationToken ct = default)
    {
        string[] options = includeIgnored ? [] : ["--exclude-standard"];
        if (folder.Length > 0)
            WorkPath(folder);
        string[] paths = folder.Length == 0 ? [] : ["--", folder + "/"];
        (await Run(["ls-files", "--cached", "--others", "--deduplicate", "-z", .. options, .. paths], ct: ct, log: false, stdoutLine: visit, nulDelimited: true)).Require();
    }

    public async Task<string[]> WorkingFiles(bool includeIgnored, CancellationToken ct = default)
    {
        List<string> files = [];
        await ReadWorkingFiles("", includeIgnored, path => files.Add(path.ToString()), ct);
        return files.ToArray();
    }

    public WorkingDocument OpenDocument(string path) => new(path, () => CheckedFile(path));
}

// The editable buffer always uses LF. Only the original, complete file may be saved.
public sealed class WorkingDocument
{
    internal const int MaxBytes = 4 * 1024 * 1024;
    readonly Func<string> checkedPath;
    readonly Encoding encoding;
    readonly int bom;
    readonly string newline;
    byte[] original;

    public string Path { get; }
    public string Text { get; private set; }
    public string EncodingLabel => encoding.WebName.ToUpperInvariant() + (bom > 0 ? " BOM" : "");
    public string LineEnding =>
        newline == "\r\n" ? "CRLF"
        : newline == "\r" ? "CR"
        : "LF";

    internal WorkingDocument(string path, Func<string> resolve)
    {
        Path = path;
        checkedPath = resolve;
        using var file = File.OpenRead(resolve());
        if (file.Length > MaxBytes)
            throw new InvalidOperationException(Strings.FileExceeds4MiBUseAnExternal);
        original = new byte[file.Length];
        file.ReadExactly(original);
        (encoding, bom) = Detect(original);
        string source;
        try
        {
            source = encoding.GetString(original, bom, original.Length - bom);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidOperationException(Strings.UnknownEncodingUseAnExternalEditor);
        }
        if (source.Contains('\0'))
            throw new InvalidOperationException(Strings.CannotEditBinaryFilesAsText);
        newline =
            source.Contains("\r\n") ? "\r\n"
            : source.Contains('\r') ? "\r"
            : "\n";
        var cr = source.AsSpan().Count('\r');
        var lf = source.AsSpan().Count('\n');
        if (cr > 0 && lf > 0 && (cr != lf || source.AsSpan().Count("\r\n") != cr))
            throw new InvalidOperationException(Strings.MixedLineEndingsUseAnExternalEditor);
        Text = Normalize(source);
    }

    static (Encoding, int) Detect(ReadOnlySpan<byte> bytes)
    {
        Encoding[] formats =
        [
            new UTF32Encoding(false, true, true),
            new UTF32Encoding(true, true, true),
            new UnicodeEncoding(false, true, true),
            new UnicodeEncoding(true, true, true),
            new UTF8Encoding(true, true),
        ];
        foreach (var format in formats)
            if (bytes.StartsWith(format.Preamble))
                return (format, format.Preamble.Length);
        return (new UTF8Encoding(false, true), 0);
    }

    public static string Normalize(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    // Git compares the draft on stdin with the actual file, including BOM and line endings.
    public string BlameInput(string text) => (bom == 0 ? "" : "\uFEFF") + text.Replace("\n", newline);

    // A short search term can match millions of times. Bound the result before
    // allocating it and keep replace-all a single undoable edit.
    public string ReplaceAll(string text, EditorSearch search, string replacement, bool preserveCase = false)
    {
        var result = search.ReplaceAll(text, replacement, preserveCase);
        EncodedSize(result);
        return result;
    }

    int EncodedSize(string value)
    {
        var text = value.AsSpan();
        var size = encoding.GetByteCount(text);
        if (newline == "\r\n")
            size += text.Count('\n') * encoding.GetByteCount("\r");
        if (text.Contains('\0') || size > MaxBytes - bom)
            throw new InvalidOperationException(Strings.SaveOnlyTextUpTo4MiB);
        return size + bom;
    }

    // Encode the editor's LF text straight into the final byte buffer. In particular,
    // saving a Windows file shouldn't need a second, multi-megabyte UTF-16 string.
    byte[] Encode(string value)
    {
        var text = value.AsSpan();
        var bytes = new byte[EncodedSize(value)];
        original.AsSpan(0, bom).CopyTo(bytes);
        var destination = bytes.AsSpan(bom);
        if (newline != "\n")
        {
            Span<byte> separator = stackalloc byte[8]; // CRLF in UTF-32
            separator = separator[..encoding.GetBytes(newline, separator)];
            int end;
            while ((end = text.IndexOf('\n')) >= 0)
            {
                destination = destination[encoding.GetBytes(text[..end], destination)..];
                separator.CopyTo(destination);
                destination = destination[separator.Length..];
                text = text[(end + 1)..];
            }
        }
        encoding.GetBytes(text, destination);
        return bytes;
    }

    public void Save(string value)
    {
        value = Normalize(value);
        if (value == Text)
            return;
        var bytes = Encode(value);
        var path = checkedPath();
        if (!File.Exists(path))
            throw new FileChangedException();
        // Compare bytes while holding the same write lock used for the update. Never
        // truncate on open, recreate a deleted file, or trust just the timestamp.
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        if (file.Length != original.Length)
            throw new FileChangedException();
        Span<byte> block = stackalloc byte[8192];
        for (var offset = 0; offset < original.Length; offset += block.Length)
        {
            var part = block[..Math.Min(block.Length, original.Length - offset)];
            file.ReadExactly(part);
            if (!part.SequenceEqual(original.AsSpan(offset, part.Length)))
                throw new FileChangedException();
        }
        void Write(byte[] buffer)
        {
            file.Position = 0;
            file.Write(buffer);
            file.SetLength(buffer.Length);
            file.Flush();
        }
        try
        {
            Write(bytes);
        }
        catch (IOException)
        {
            Write(original);
            throw;
        }
        original = bytes;
        Text = value;
    }
}
