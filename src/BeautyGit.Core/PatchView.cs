namespace BeautyGit.Core;

public sealed record DiffLine(char Kind, string Text, int? Before, int? After)
{
    PatchText text = new(Text.AsMemory());

    internal DiffLine(char kind, ReadOnlyMemory<char> content, int? before, int? after)
        : this(kind, "", before, after) => text = new(content);

    internal ReadOnlyMemory<char> Content => text.Content;

    [System.Text.Json.Serialization.JsonIgnore]
    public ReadOnlySpan<char> Characters => text.Content.Span;
    public string Text
    {
        get => text.ToString();
        init => text = new(value.AsMemory());
    }
    public int ChangeIndex { get; init; } = -1;
    public int Number { get; init; } = -1;
}

public readonly record struct LinePair(DiffLine? Left, DiffLine? Right);

public readonly record struct DiffChange(int Hunk, int LineIndex, int Before, int After, int Deleted, int Added);

public sealed record DiffHunk(string Label, string Raw, DiffLine[] Lines)
{
    PatchText raw = new(Raw.AsMemory());

    internal DiffHunk(string label, ReadOnlyMemory<char> content, DiffLine[] lines)
        : this(label, "", lines) => raw = new(content);

    internal ReadOnlyMemory<char> Content => raw.Content;
    public string Raw
    {
        get => raw.ToString();
        init => raw = new(value.AsMemory());
    }

    // Pair contiguous deletion/insertion runs without shifting subsequent context lines.
    public IEnumerable<LinePair> SideBySide()
    {
        int i = 0;
        while (i < Lines.Length)
        {
            var line = Lines[i];
            if (line.Kind is not ('+' or '-'))
            {
                yield return new(line, line);
                i++;
                continue;
            }
            int left = i;
            while (i < Lines.Length && Lines[i].Kind == '-')
                i++;
            int deletions = i - left;
            // Git may insert a missing-newline marker between the old and new lines.
            DiffLine? oldNote = deletions > 0 && i < Lines.Length && Lines[i].Kind == '\\' ? Lines[i++] : null;
            int right = i;
            while (i < Lines.Length && Lines[i].Kind == '+')
                i++;
            int additions = i - right;
            DiffLine? newNote = additions > 0 && i < Lines.Length && Lines[i].Kind == '\\' ? Lines[i++] : null;
            for (int j = 0; j < Math.Max(deletions, additions); j++)
                yield return new(j < deletions ? Lines[left + j] : null, j < additions ? Lines[right + j] : null);
            if (oldNote != null || newNote != null)
                yield return new(oldNote, newNote);
        }
    }
}

public sealed partial record PatchView(string Header, DiffHunk[] Hunks, int Added, int Deleted)
{
    public DiffChange[] Changes { get; private init; } = [];

    // Git omits the count for a one-line range. A count of zero denotes
    // the gap after the specified line, including the gap before line one.
    internal static bool TryHeader(ReadOnlySpan<char> row, out int old, out int next, out bool oldGap, out bool newGap)
    {
        old = next = 0;
        oldGap = newGap = false;
        if (!row.StartsWith("@@ -"))
            return false;
        int sign = row.IndexOf(" +");
        if (sign < 4)
            return false;
        var right = row[(sign + 2)..];
        int end = right.IndexOf(" @@");
        return end >= 0 && Range(row[4..sign], out old, out oldGap) && Range(right[..end], out next, out newGap);

        static bool Range(ReadOnlySpan<char> value, out int start, out bool gap)
        {
            int comma = value.IndexOf(',');
            gap = false;
            start = 0;
            if (comma >= 0)
            {
                var count = value[(comma + 1)..];
                if (count.IsEmpty || count.ContainsAnyExceptInRange('0', '9'))
                    return false;
                gap = count.SequenceEqual("0");
                value = value[..comma];
            }
            return int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out start);
        }
    }

    public static PatchView Parse(string patch, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        // Keep offsets into the original text so staging gets the exact bytes
        // for each hunk, including CRLFs and a missing final newline.
        string label = "";
        var hunks = new List<DiffHunk>();
        var content = new List<DiffLine>();
        var changes = new List<DiffChange>();
        int old = 0,
            next = 0,
            added = 0,
            deleted = 0,
            at = -1,
            first = -1;
        // Context separates changes even within one hunk. A missing-newline note
        // between removed and added lines is still part of the same replacement.
        int start = -1,
            before = 0,
            after = 0;
        void FinishChange()
        {
            if (start < 0)
                return;
            changes.Add(new(hunks.Count, start, before, after, old - before, next - after));
            start = -1;
        }
        void Finish(int end)
        {
            if (at < 0)
                return;
            FinishChange();
            hunks.Add(new(label, patch.AsMemory(at, end - at), content.ToArray()));
            content.Clear();
        }
        int i = 0;
        foreach (var range in patch.AsSpan().Split('\n'))
        {
            if ((i++ & 1023) == 0)
                ct.ThrowIfCancellationRequested();
            var row = patch.AsSpan()[range];
            if (TryHeader(row, out int left, out int right, out _, out bool gap))
            {
                int offset = range.Start.Value;
                Finish(offset);
                at = offset;
                if (first < 0)
                    first = at;
                label = row.TrimEnd('\r').ToString();
                old = left;
                next = right + (gap ? 1 : 0);
                continue;
            }
            if (at < 0 || row.Length == 0)
                continue;
            if (row[0] == '\\')
            {
                content.Add(new('\\', patch.AsMemory(range), null, null));
                continue;
            }
            var text = patch.AsMemory(range.Start.Value + 1, row[1..].TrimEnd('\r').Length);
            if (start < 0 && row[0] is '-' or '+')
            {
                start = content.Count;
                before = old;
                after = next;
            }
            switch (row[0])
            {
                case ' ':
                    FinishChange();
                    content.Add(new(' ', text, old++, next++));
                    break;
                case '-':
                    content.Add(new('-', text, old++, null) { ChangeIndex = changes.Count, Number = deleted + added });
                    deleted++;
                    break;
                case '+':
                    content.Add(new('+', text, null, next++) { ChangeIndex = changes.Count, Number = deleted + added });
                    added++;
                    break;
            }
        }
        Finish(patch.Length);
        return new(first < 0 ? patch : patch[..first], hunks.ToArray(), added, deleted) { Changes = changes.ToArray() };
    }

    public bool SupportsPartial =>
        Hunks.Length > 0
        && Header.StartsWith("diff --git ", StringComparison.Ordinal)
        && Header.Contains("\n--- a/")
        && Header.Contains("\n+++ b/")
        && !Header.Contains("\nold mode ")
        && !Header.Contains("\nrename ")
        && !Header.Contains("\ncopy ")
        && !Header.Contains(" 160000")
        && !Header.Contains('\ufffd')
        && !Hunks.Any(h => h.Content.Span.Contains('\ufffd') || h.Content.Span.Contains("\ndiff --git ", StringComparison.Ordinal));
}
