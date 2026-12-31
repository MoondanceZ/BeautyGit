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
        var simple = System.Text.Ascii.IsValid(before) && System.Text.Ascii.IsValid(after) && !before.Contains('\r') && !after.Contains('\r');
        var left = simple ? [] : StringInfo.ParseCombiningCharacters(before);
        var right = simple ? [] : StringInfo.ParseCombiningCharacters(after);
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
        for (var x = m - 1; x >= start; x--)
        for (var y = n - 1; y >= start; y--)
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

    internal enum TokenKind : byte
    {
        Word,
        Whitespace,
        Symbol,
    }

    internal readonly record struct Token(int Start, int End, TokenKind Kind);

    internal readonly record struct LineTokens(ReadOnlyMemory<char> Source, Token[] Tokens, int NonWsLength, int WordLength);

    public static LineEdit[] Highlights(string before, string after)
    {
        if (before == after || before.Length > 4096 || after.Length > 4096)
            return [];

        var left = Tokenize(before.AsMemory(), includeWhitespace: true);
        var right = Tokenize(after.AsMemory(), includeWhitespace: true);
        if (left.NonWsLength == 0 || right.NonWsLength == 0)
            return left.NonWsLength == 0 && right.NonWsLength == 0 ? Between(before, after) : [];

        var lt = left.Tokens;
        var rt = right.Tokens;
        int start = 0,
            m = lt.Length,
            n = rt.Length;
        bool Same(int i, int j) =>
            lt[i].Kind == rt[j].Kind && before.AsSpan(lt[i].Start, lt[i].End - lt[i].Start).SequenceEqual(after.AsSpan(rt[j].Start, rt[j].End - rt[j].Start));

        while (start < m && start < n && Same(start, start))
            start++;
        while (m > start && n > start && Same(m - 1, n - 1))
        {
            m--;
            n--;
        }
        if (start == m && start == n)
            return [];

        var edits = new List<LineEdit>();
        int width = n - start + 1,
            cells = (m - start + 1) * width;
        if (start == m || start == n || cells > 16384)
        {
            AddEdit(
                edits,
                before,
                after,
                TokenStart(lt, start, before.Length),
                TokenStart(lt, m, before.Length),
                TokenStart(rt, start, after.Length),
                TokenStart(rt, n, after.Length)
            );
        }
        else
        {
            Span<ushort> lengths = stackalloc ushort[cells];
            lengths.Clear();
            int At(int x, int y) => (x - start) * width + y - start;
            for (var x = m - 1; x >= start; x--)
            for (var y = n - 1; y >= start; y--)
                lengths[At(x, y)] = Same(x, y) ? (ushort)(1 + lengths[At(x + 1, y + 1)]) : Math.Max(lengths[At(x + 1, y)], lengths[At(x, y + 1)]);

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
                AddEdit(edits, before, after, TokenStart(lt, a, before.Length), TokenStart(lt, i, before.Length), TokenStart(rt, b, after.Length), TokenStart(rt, j, after.Length));
            }
        }

        if (edits.Count == 0)
            return [];

        // Merge adjacent edits separated only by tiny connector/whitespace fragments (e.g. '-', '.', ', ').
        var merged = new List<LineEdit>(edits.Count) { edits[0] };
        for (var k = 1; k < edits.Count; k++)
        {
            var prev = merged[^1];
            var cur = edits[k];
            var gap = before.AsSpan(prev.OldEnd, cur.OldStart - prev.OldEnd);
            if (IsNoiseGap(gap))
                merged[^1] = new(prev.OldStart, cur.OldEnd, prev.NewStart, cur.NewEnd);
            else
                merged.Add(cur);
        }

        // Measure matched content across unchanged spans only (excluding indentation/whitespace inflation).
        int commonNonWs = 0,
            commonWord = 0;
        var pos = 0;
        foreach (var edit in merged)
        {
            CountSpan(before.AsSpan(pos, edit.OldStart - pos), ref commonNonWs, ref commonWord);
            pos = edit.OldEnd;
        }
        CountSpan(before.AsSpan(pos), ref commonNonWs, ref commonWord);

        // Pure whitespace-only change (e.g. indentation shift) stays visible.
        if (left.NonWsLength == right.NonWsLength && commonNonWs == left.NonWsLength)
            return [.. merged];

        // A single pure insertion or deletion that preserves the other side intact is always clean.
        var pureSingle = merged.Count == 1 && (merged[0].OldStart == merged[0].OldEnd || merged[0].NewStart == merged[0].NewEnd);
        if (pureSingle && (commonWord >= 2 || (left.WordLength == 0 && right.WordLength == 0 && commonNonWs >= 1)))
            return [.. merged];

        if (left.WordLength > 0 && right.WordLength > 0 && commonWord == 0)
            return [];

        var nonWsDice = 2.0 * commonNonWs / (left.NonWsLength + right.NonWsLength);
        var wordDice = left.WordLength + right.WordLength == 0 ? nonWsDice : 2.0 * commonWord / (left.WordLength + right.WordLength);
        if (nonWsDice < 0.45 || wordDice < 0.35)
            return [];
        if (merged.Count >= 5 && nonWsDice < 0.65)
            return [];

        return [.. merged];
    }

    internal static LineTokens TokenizeForAlignment(ReadOnlyMemory<char> source) => Tokenize(source, includeWhitespace: false);

    internal static double AlignmentSimilarity(in LineTokens left, in LineTokens right)
    {
        if (left.NonWsLength == 0 || right.NonWsLength == 0)
            return 0;
        // Skip bare single/double punctuation lines like '{' or '}' so they do not warp unrelated blocks.
        if (left.WordLength == 0 && right.WordLength == 0 && Math.Min(left.NonWsLength, right.NonWsLength) < 3)
            return 0;

        var totalNonWs = left.NonWsLength + right.NonWsLength;
        if (2.0 * Math.Min(left.NonWsLength, right.NonWsLength) < 0.45 * totalNonWs)
            return 0;

        var lt = left.Tokens;
        var rt = right.Tokens;
        var aSpan = left.Source.Span;
        var bSpan = right.Source.Span;
        if (lt.Length == rt.Length && left.NonWsLength == right.NonWsLength)
        {
            var identical = true;
            for (var i = 0; i < lt.Length; i++)
            {
                if (!aSpan[lt[i].Start..lt[i].End].SequenceEqual(bSpan[rt[i].Start..rt[i].End]))
                {
                    identical = false;
                    break;
                }
            }
            if (identical)
                return 1.0;
        }

        if (lt.Length > 96 || rt.Length > 96)
            return 0;

        Span<bool> used = stackalloc bool[rt.Length];
        used.Clear();
        int commonNonWs = 0,
            commonWord = 0;
        for (var i = 0; i < lt.Length; i++)
        {
            var t = lt[i];
            var slice = aSpan[t.Start..t.End];
            for (var j = 0; j < rt.Length; j++)
            {
                if (used[j] || rt[j].Kind != t.Kind || rt[j].End - rt[j].Start != slice.Length)
                    continue;
                if (!slice.SequenceEqual(bSpan[rt[j].Start..rt[j].End]))
                    continue;
                used[j] = true;
                commonNonWs += slice.Length;
                if (t.Kind == TokenKind.Word)
                    commonWord += slice.Length;
                break;
            }
        }

        if (left.WordLength > 0 && right.WordLength > 0 && commonWord == 0)
            return 0;

        var nonWsDice = 2.0 * commonNonWs / totalNonWs;
        var wordDice = left.WordLength + right.WordLength == 0 ? nonWsDice : 2.0 * commonWord / (left.WordLength + right.WordLength);
        if (nonWsDice < 0.45 || wordDice < 0.35)
            return 0;

        return 0.5 * (nonWsDice + wordDice);
    }

    static int TokenStart(Token[] tokens, int index, int length) => index < tokens.Length ? tokens[index].Start : length;

    static void AddEdit(List<LineEdit> edits, string before, string after, int oldStart, int oldEnd, int newStart, int newEnd)
    {
        // Trim common whitespace inside a pure-whitespace edit so indentation shifts highlight only the delta.
        if (oldStart < oldEnd && newStart < newEnd)
        {
            var oldSpan = before.AsSpan(oldStart, oldEnd - oldStart);
            var newSpan = after.AsSpan(newStart, newEnd - newStart);
            if (IsAllWhitespace(oldSpan) && IsAllWhitespace(newSpan))
            {
                var prefix = oldSpan.CommonPrefixLength(newSpan);
                oldStart += prefix;
                newStart += prefix;
                while (oldEnd > oldStart && newEnd > newStart && before[oldEnd - 1] == after[newEnd - 1])
                {
                    oldEnd--;
                    newEnd--;
                }
            }
        }
        if (oldStart != oldEnd || newStart != newEnd)
            edits.Add(new(oldStart, oldEnd, newStart, newEnd));
    }

    static bool IsAllWhitespace(ReadOnlySpan<char> span)
    {
        foreach (var c in span)
            if (!char.IsWhiteSpace(c))
                return false;
        return true;
    }

    static bool IsNoiseGap(ReadOnlySpan<char> gap)
    {
        if (gap.Length == 0 || gap.Length > 2)
            return false;
        foreach (var c in gap)
            if (!char.IsWhiteSpace(c) && c is not ('-' or '.' or ',' or '/' or '\\'))
                return false;
        return true;
    }

    static void CountSpan(ReadOnlySpan<char> span, ref int nonWs, ref int word)
    {
        foreach (var c in span)
        {
            if (char.IsWhiteSpace(c))
                continue;
            nonWs++;
            if (char.IsLetterOrDigit(c) || c == '_')
                word++;
        }
    }

    static LineTokens Tokenize(ReadOnlyMemory<char> source, bool includeWhitespace)
    {
        var span = source.Span;
        if (span.Length == 0)
            return new(source, [], 0, 0);

        var length = span.Length;
        var simple = System.Text.Ascii.IsValid(span) && !span.Contains('\r');
        var starts = simple ? [] : StringInfo.ParseCombiningCharacters(source.ToString());
        var count = simple ? length : starts.Length;
        int At(int index) =>
            simple ? index
            : index == starts.Length ? length
            : starts[index];

        var tokens = new List<Token>(Math.Min(count, 64));
        int nonWs = 0,
            word = 0,
            i = 0;
        var prevHash = false;

        while (i < count)
        {
            var s = At(i);
            var e = At(i + 1);
            var c = span[s];
            var singleChar = e - s == 1;

            if (singleChar && char.IsWhiteSpace(c))
            {
                var start = s;
                i++;
                while (i < count && At(i + 1) - At(i) == 1 && char.IsWhiteSpace(span[At(i)]))
                    i++;
                if (includeWhitespace)
                    tokens.Add(new(start, At(i), TokenKind.Whitespace));
                prevHash = false;
                continue;
            }

            // Keep '#' tokens (hex colors like #9ca3af and preprocessor words like #define) intact as one word.
            if (prevHash && IsIdentifierPart(span[s..e]))
            {
                var start = s;
                i++;
                while (i < count && IsIdentifierPart(span[At(i)..At(i + 1)]))
                    i++;
                var end = At(i);
                tokens.Add(new(start, end, TokenKind.Word));
                nonWs += end - start;
                word += end - start;
                prevHash = false;
                continue;
            }

            // Keep 0x... hex literals as a single token, and split plain numbers from unit suffixes (e.g. 16 + rpx).
            if (singleChar && char.IsAsciiDigit(c))
            {
                var start = s;
                if (c == '0' && i + 2 < count && At(i + 2) - At(i + 1) == 1 && span[At(i + 1)] is 'x' or 'X' && At(i + 3) - At(i + 2) == 1 && IsHexDigit(span[At(i + 2)]))
                {
                    i += 2;
                    while (i < count && At(i + 1) - At(i) == 1 && IsHexDigit(span[At(i)]))
                        i++;
                }
                else
                {
                    i++;
                    while (i < count && At(i + 1) - At(i) == 1 && char.IsAsciiDigit(span[At(i)]))
                        i++;
                }
                var end = At(i);
                tokens.Add(new(start, end, TokenKind.Word));
                nonWs += end - start;
                word += end - start;
                prevHash = false;
                continue;
            }

            // Group Latin/identifier words together, while keeping CJK ideographs as single graphemes.
            if (IsIdentifierStart(span[s..e]))
            {
                var start = s;
                i++;
                while (i < count && IsIdentifierPart(span[At(i)..At(i + 1)]))
                    i++;
                var end = At(i);
                tokens.Add(new(start, end, TokenKind.Word));
                nonWs += end - start;
                word += end - start;
                prevHash = false;
                continue;
            }

            var isWord = char.IsLetterOrDigit(c) || c == '_';
            tokens.Add(new(s, e, isWord ? TokenKind.Word : TokenKind.Symbol));
            nonWs += e - s;
            if (isWord)
                word += e - s;
            prevHash = singleChar && c == '#';
            i++;
        }

        return new(source, [.. tokens], nonWs, word);
    }

    static bool IsHexDigit(char c) => char.IsAsciiHexDigit(c);

    static bool IsCjk(char c) => c is (>= '\u3040' and <= '\u30ff') or (>= '\u3400' and <= '\u9fff') or (>= '\uac00' and <= '\ud7af') or (>= '\uf900' and <= '\ufaff');

    static bool IsIdentifierStart(ReadOnlySpan<char> grapheme) => grapheme.Length == 1 && !IsCjk(grapheme[0]) && (char.IsLetter(grapheme[0]) || grapheme[0] == '_');

    static bool IsIdentifierPart(ReadOnlySpan<char> grapheme) => grapheme.Length == 1 && !IsCjk(grapheme[0]) && (char.IsLetterOrDigit(grapheme[0]) || grapheme[0] == '_');
}
