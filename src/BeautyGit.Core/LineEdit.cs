using System.Globalization;

namespace BeautyGit.Core;

// Half-open UTF-16 offsets in the two displayed lines. Never split a grapheme.
public readonly record struct LineEdit(int OldStart, int OldEnd, int NewStart, int NewEnd)
{
    public static LineEdit[] Between(string before, string after)
    {
        if (before == after || before.Length > 4096 || after.Length > 4096)
            return [];
        // Plain ASCII source has one UTF-16 unit per grapheme (except CRLF).
        // Keep the Unicode segmentation path for combining marks and emoji.
        bool simple = System.Text.Ascii.IsValid(before) && System.Text.Ascii.IsValid(after) && !before.Contains('\r') && !after.Contains('\r');
        int[] left = simple ? [] : StringInfo.ParseCombiningCharacters(before);
        int[] right = simple ? [] : StringInfo.ParseCombiningCharacters(after);
        int A(int i) =>
            simple ? i
            : i == left.Length ? before.Length
            : left[i];
        int B(int j) =>
            simple ? j
            : j == right.Length ? after.Length
            : right[j];
        bool Same(int i, int j) => simple ? before[i] == after[j] : before.AsSpan(A(i), A(i + 1) - A(i)).SequenceEqual(after.AsSpan(B(j), B(j + 1) - B(j)));

        int start = 0,
            m = simple ? before.Length : left.Length,
            n = simple ? after.Length : right.Length;
        if (simple)
            start = before.AsSpan().CommonPrefixLength(after.AsSpan());
        else
            while (start < m && start < n && Same(start, start))
                start++;
        while (m > start && n > start && Same(m - 1, n - 1))
        {
            m--;
            n--;
        }
        // Keep the cost per visible pair bounded even for generated or minified files.
        int width = n - start + 1,
            cells = (m - start + 1) * width;
        if (start == m || start == n || cells > 16384)
            return [new(A(start), A(m), B(start), B(n))];

        // A longest common subsequence separates multiple edits on the same line.
        Span<ushort> lengths = stackalloc ushort[cells];
        lengths.Clear();
        int At(int x, int y) => (x - start) * width + y - start;
        for (int x = m - 1; x >= start; x--)
        for (int y = n - 1; y >= start; y--)
            lengths[At(x, y)] = Same(x, y) ? (ushort)(1 + lengths[At(x + 1, y + 1)]) : Math.Max(lengths[At(x + 1, y)], lengths[At(x, y + 1)]);

        var edits = new List<LineEdit>();
        int i = start,
            j = start;
        while (i < m || j < n)
        {
            if (i < m && j < n && Same(i, j))
            {
                i++;
                j++;
                continue;
            }
            int a = i,
                b = j;
            do
            {
                if (j == n || i < m && lengths[At(i + 1, j)] >= lengths[At(i, j + 1)])
                    i++;
                else
                    j++;
            } while ((i < m || j < n) && (i == m || j == n || !Same(i, j)));
            edits.Add(new(A(a), A(i), B(b), B(j)));
        }
        return [.. edits];
    }
}
