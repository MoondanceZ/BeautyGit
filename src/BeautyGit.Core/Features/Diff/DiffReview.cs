namespace BeautyGit.Core;

public sealed partial record PatchView
{
    // Fill the gaps between edits from the snapshot. The snapshot is the new
    // version except for a deleted file, where only the old version exists.
    public IEnumerable<DiffLine> FullLines(string[] snapshot, bool deleted)
    {
        var cursor = 1;
        var offset = 0;
        for (var index = 0; index < Changes.Length; index++)
        {
            var change = Changes[index];
            var lines = Hunks[change.Hunk].Lines;
            var start = deleted ? change.Before : change.After;
            for (; cursor < start && cursor <= snapshot.Length; cursor++)
                yield return Context(cursor);
            // Preserve the original change and line IDs for navigation and word highlights.
            for (var i = change.LineIndex; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Kind == '\\')
                    continue;
                if (line.ChangeIndex != index)
                    break;
                yield return line;
            }
            cursor = start + (deleted ? change.Deleted : change.Added);
            offset += change.Deleted - change.Added;
        }
        for (; cursor <= snapshot.Length; cursor++)
            yield return Context(cursor);

        DiffLine Context(int line) => new(' ', snapshot[line - 1], deleted ? line : line + offset, deleted ? line - offset : line);
    }

    // This is only a projection for display. Its line numbers refer to the two
    // original files. Never use the filtered rows to construct an index patch.
    public PatchView WithoutWhitespace()
    {
        static bool Equal(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
        {
            int i = 0,
                j = 0;
            while (true)
            {
                while (i < a.Length && char.IsWhiteSpace(a[i]))
                    i++;
                while (j < b.Length && char.IsWhiteSpace(b[j]))
                    j++;
                if (i == a.Length || j == b.Length)
                    return i == a.Length && j == b.Length;
                if (a[i++] != b[j++])
                    return false;
            }
        }
        List<DiffHunk> hunks = [];
        List<DiffChange> changes = [];
        int added = 0,
            deleted = 0;
        foreach (var hunk in Hunks)
        {
            List<DiffLine> lines = [],
                minus = [],
                plus = [];
            var initial = changes.Count;
            void Flush()
            {
                if (minus.Count + plus.Count == 0)
                    return;
                var original = Changes[(minus.FirstOrDefault() ?? plus[0]).ChangeIndex];
                changes.Add(
                    new(hunks.Count, lines.Count, minus.FirstOrDefault()?.Before ?? original.Before, plus.FirstOrDefault()?.After ?? original.After, minus.Count, plus.Count)
                );
                foreach (var row in minus.Concat(plus))
                    lines.Add(row with { ChangeIndex = changes.Count - 1 });
                added += plus.Count;
                deleted += minus.Count;
                minus.Clear();
                plus.Clear();
            }
            foreach (var (left, right) in hunk.SideBySide())
            {
                if (left?.Kind != '-' && right?.Kind != '+')
                {
                    Flush();
                    lines.Add((left ?? right)!);
                }
                else if (Equal((left?.Content ?? default).Span, (right?.Content ?? default).Span))
                {
                    Flush();
                    if (left != null && right != null)
                        lines.Add(new(' ', right.Content, left.Before, right.After));
                }
                else
                {
                    if (left != null)
                        minus.Add(left);
                    if (right != null)
                        plus.Add(right);
                }
            }
            Flush();
            if (changes.Count > initial)
                hunks.Add(new(hunk.Label, "", [.. lines]));
        }
        return new("", [.. hunks], added, deleted) { Changes = [.. changes] };
    }
}
