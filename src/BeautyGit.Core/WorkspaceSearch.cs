using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace BeautyGit.Core;

public sealed record WorkspaceHit(int Offset, int Length, int Line, string Preview, int PreviewStart);

public sealed record WorkspaceFile(string Path, string Revision, List<WorkspaceHit> Hits)
{
    internal static string Stamp(string text) => Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan())));

    public bool Matches(string text) => Revision == Stamp(text);
}

public sealed record WorkspaceResults(List<WorkspaceFile> Files, int Count, int Skipped, bool Truncated);

public sealed class WorkspacePathFilter(string include, string exclude)
{
    readonly string[] includes = Split(include);
    readonly string[] excludes = Split(exclude);

    static string[] Split(string value) => value.Replace('\\', '/').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool Empty => includes.Length == 0 && excludes.Length == 0;

    public bool Matches(ReadOnlySpan<char> path) => (includes.Length == 0 || Any(path, includes)) && !Any(path, excludes);

    static bool Any(ReadOnlySpan<char> path, string[] filters)
    {
        foreach (var filter in filters)
        {
            if (filter.AsSpan().IndexOfAny('*', '?') < 0)
            {
                if (path.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    return true;
                continue;
            }
            var pattern = filter.StartsWith("**/", StringComparison.Ordinal) ? filter.AsSpan(3) : filter.AsSpan();
            var part = path;
            while (true)
            {
                if (FileSystemName.MatchesSimpleExpression(pattern, part, ignoreCase: true))
                    return true;
                var slash = part.IndexOf('/');
                if (slash < 0)
                    break;
                part = part[(slash + 1)..];
            }
        }
        return false;
    }
}

public sealed partial class Repository
{
    // Keep only bounded previews and a revision per matching file. Read one document at a time.
    public async Task<WorkspaceResults> SearchWorkspace(
        EditorSearch pattern,
        bool ignored,
        string? draftPath,
        string? draftText,
        CancellationToken ct,
        WorkspacePathFilter? filter = null
    )
    {
        const int maxHits = 2000;
        List<WorkspaceFile> results = [];
        var count = 0;
        var skipped = 0;
        foreach (var path in await WorkingFiles(ignored, ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            if (filter != null && !filter.Matches(path))
                continue;
            string text;
            try
            {
                text = path == draftPath && draftText != null ? draftText : OpenDocument(path).Text;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or InvalidOperationException)
            {
                skipped++;
                continue;
            }
            WorkspaceFile? file = null;
            var line = 1;
            var offset = 0;
            foreach (var hit in pattern.Matches(text))
            {
                ct.ThrowIfCancellationRequested();
                if (count == maxHits)
                    return new(results, count, skipped, true);
                if (file == null)
                {
                    file = new(path, WorkspaceFile.Stamp(text), []);
                    results.Add(file);
                }
                line += text.AsSpan(offset, hit.Index - offset).Count('\n');
                offset = hit.Index;
                var before = text.AsSpan(Math.Max(0, offset - 8), Math.Min(offset, 8));
                var begin = offset - before.Length + before.LastIndexOf('\n') + 1;
                while (begin < offset && (char.IsWhiteSpace(text[begin]) || char.IsLowSurrogate(text[begin])))
                    begin++;
                var snippet = text.AsSpan(begin, Math.Min(110, text.Length - begin));
                var end = snippet.IndexOf('\n');
                if (end >= 0)
                    snippet = snippet[..end];
                if (!snippet.IsEmpty && char.IsHighSurrogate(snippet[^1]))
                    snippet = snippet[..^1];
                file.Hits.Add(new(offset, hit.Length, line, snippet.ToString().Replace('\t', ' '), offset - begin));
                count++;
            }
        }
        return new(results, count, skipped, false);
    }

    public bool ReplaceWorkspaceFile(WorkspaceFile file, EditorSearch pattern, string replacement, WorkspaceHit? single = null, bool preserveCase = false)
    {
        var doc = OpenDocument(file.Path);
        var text = doc.Text;
        if (!file.Matches(text))
            throw new FileChangedException();
        string value;
        if (single != null)
        {
            var at = single.Offset;
            if (pattern.Find(text, at) != (at, single.Length))
                throw new FileChangedException();
            value = string.Concat(text.AsSpan(0, at), pattern.Replacement(text, at, replacement, preserveCase), text.AsSpan(at + single.Length));
        }
        else
            value = doc.ReplaceAll(text, pattern, replacement, preserveCase);
        if (value == text)
            return false;
        doc.Save(value);
        return true;
    }
}
