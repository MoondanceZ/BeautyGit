namespace BeautyGit.Core;

// Both views reference the same Git output. Only materialize text for visible rows.
public sealed class FullPatch
{
    public readonly record struct Line(int Offset, int Length, int Before, int After, char Kind)
    {
        public bool Code => Kind is ' ' or '+' or '-';
    }

    public sealed record Section(string Path, int Start, int Body, int End, int Added, int Deleted);

    public string Raw { get; }
    public Line[] Lines { get; }
    public Section[] Files { get; }
    public int Added { get; }
    public int Deleted { get; }

    FullPatch(string raw, Line[] lines, Section[] files)
    {
        Raw = raw;
        Lines = lines;
        Files = files;
        Added = files.Sum(f => f.Added);
        Deleted = files.Sum(f => f.Deleted);
    }

    public ReadOnlySpan<char> Text(int index, bool raw)
    {
        var line = Lines[index];
        var skip = !raw && line.Code ? 1 : 0;
        return Raw.AsSpan(line.Offset + skip, line.Length - skip);
    }

    public static FullPatch Parse(string raw, IReadOnlyList<FileDelta> files, CancellationToken ct = default)
    {
        // Prefer the unquoted paths from --raw -z. Git can quote unusual paths or use
        // custom prefixes, in which case the matching --numstat order is the fallback.
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in files)
            headers.TryAdd($"diff --git a/{f.Previous ?? f.Path} b/{f.Path}", f.Path);
        var lookup = headers.GetAlternateLookup<ReadOnlySpan<char>>();
        var lines = new List<Line>();
        var sections = new List<Section>();
        var path = "";
        var inHunk = false;
        int start = 0,
            body = -1,
            added = 0,
            deleted = 0,
            before = 0,
            after = 0;
        void Finish()
        {
            if (start == lines.Count)
                return;
            // Keep all metadata for binary, mode-only and rename-only changes.
            sections.Add(
                new(
                    path,
                    start,
                    body >= 0 ? body
                        : path.Length == 0 ? start
                        : Math.Min(start + 1, lines.Count - 1),
                    lines.Count,
                    added,
                    deleted
                )
            );
            start = lines.Count;
            body = -1;
            inHunk = false;
            added = deleted = 0;
        }
        foreach (var range in raw.AsSpan().Split('\n'))
        {
            if ((lines.Count & 1023) == 0)
                ct.ThrowIfCancellationRequested();
            var offset = range.Start.Value;
            if (offset == raw.Length)
                break;
            var row = raw.AsSpan()[range].TrimEnd('\r');
            var kind = '\0';
            int left = 0,
                right = 0;
            if (row.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Finish();
                if (lookup.TryGetValue(row, out var name))
                    path = name;
                else if (sections.Count < files.Count)
                    path = files[sections.Count].Path;
                else
                {
                    var separator = row.LastIndexOf(" b/", StringComparison.Ordinal);
                    path = row[(separator >= 0 ? separator + 3 : "diff --git ".Length)..].ToString();
                }
            }
            else if (PatchView.TryHeader(row, out var old, out var next, out _, out _))
            {
                if (body < 0)
                    body = lines.Count;
                inHunk = true;
                before = old;
                after = next;
                kind = '@';
            }
            else if (inHunk && !row.IsEmpty && row[0] is ' ' or '+' or '-')
            {
                kind = row[0];
                if (kind != '+')
                    left = before++;
                else
                    added++;
                if (kind != '-')
                    right = after++;
                else
                    deleted++;
            }
            lines.Add(new(offset, row.Length, left, right, kind));
        }
        Finish();
        return new(raw, [.. lines], [.. sections]);
    }
}
