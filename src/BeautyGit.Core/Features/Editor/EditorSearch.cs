using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace BeautyGit.Core;

// One matcher for navigation, replace-next and replace-all. Never cache every
// occurrence: a one-character query can have millions of hits in an editable file.
public sealed class EditorSearch
{
    readonly Regex pattern;
    readonly bool regex;

    public EditorSearch(string query, bool matchCase = false, bool wholeWord = false, bool regex = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(query);
        this.regex = regex;
        var expression = regex ? query : Regex.Escape(query);
        if (wholeWord)
            expression = @"(?<!\w)(?:" + expression + @")(?!\w)";
        var options = RegexOptions.CultureInvariant | RegexOptions.Multiline;
        pattern = new Regex(expression, matchCase ? options : options | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(150));
    }

    public bool Any(string text) => pattern.IsMatch(text);

    internal Regex.ValueMatchEnumerator Matches(string text, int start = 0) => pattern.EnumerateMatches(text, start);

    public (int Index, int Length) Find(string text, int start, bool backwards = false)
    {
        if (!backwards)
        {
            if (start <= text.Length)
                foreach (var hit in pattern.EnumerateMatches(text, Math.Max(0, start)))
                    return (hit.Index, hit.Length);
            if (start > 0)
                foreach (var hit in pattern.EnumerateMatches(text))
                    return (hit.Index, hit.Length);
            return (-1, 0);
        }
        var previous = (Index: -1, Length: 0);
        var last = previous;
        foreach (var hit in pattern.EnumerateMatches(text))
        {
            if (hit.Index >= start && previous.Index >= 0)
                break;
            last = (hit.Index, hit.Length);
            if (hit.Index < start)
                previous = last;
        }
        return previous.Index < 0 ? last : previous;
    }

    public string Replacement(string text, int at, string replacement, bool preserveCase = false)
    {
        var expand = regex && replacement.Contains('$');
        if (!expand && !preserveCase)
            return replacement;
        var match = pattern.Match(text, at);
        if (!match.Success || match.Index != at)
            throw new InvalidOperationException(Strings.MatchChangedSearchAgain);
        var result = expand ? Expand(match, replacement) : replacement;
        return preserveCase ? PreserveCase(match.ValueSpan, result) : result;
    }

    static string PreserveCase(ReadOnlySpan<char> source, string value)
    {
        if (source.IsEmpty || value.Length == 0)
            return value;
        var upper = false;
        var lower = false;
        foreach (var c in source)
        {
            upper |= char.IsUpper(c);
            lower |= char.IsLower(c);
            if (upper && lower)
                break;
        }
        if (!lower)
            return upper ? value.ToUpperInvariant() : value;
        if (!upper)
            return value.ToLowerInvariant();
        var initial =
            char.IsUpper(source[0]) ? char.ToUpperInvariant(value[0])
            : char.IsLower(source[0]) ? char.ToLowerInvariant(value[0])
            : value[0];
        return initial == value[0] ? value : initial + value[1..];
    }

    string Expand(Match match, string replacement)
    {
        // Expand numbered capture groups without allocating an unbounded Match.Result.
        var result = new StringBuilder();
        for (var i = 0; i < replacement.Length; i++)
        {
            if (replacement[i] == '$' && i + 1 < replacement.Length)
            {
                var next = replacement[i + 1];
                if (next == '$')
                    i++;
                else if (char.IsAsciiDigit(next))
                {
                    var end = i + 2;
                    while (end < replacement.Length && char.IsAsciiDigit(replacement[end]))
                        end++;
                    if (int.TryParse(replacement.AsSpan(i + 1, end - i - 1), out var number) && pattern.GroupNameFromNumber(number).Length != 0)
                    {
                        Append(result, match.Groups[number].ValueSpan);
                        i = end - 1;
                        continue;
                    }
                }
            }
            result.Append(replacement[i]);
        }
        return result.ToString();
    }

    static void Append(StringBuilder output, ReadOnlySpan<char> part)
    {
        if (part.Length > WorkingDocument.MaxBytes - output.Length)
            throw new InvalidOperationException(Strings.ReplacementExceeds4MiB);
        output.Append(part);
    }

    internal string ReplaceAll(string text, string replacement, bool preserveCase)
    {
        var output = new StringBuilder();
        var start = 0;
        var timer = Stopwatch.StartNew();
        var expand = regex && replacement.Contains('$');
        foreach (var hit in pattern.EnumerateMatches(text))
        {
            if (timer.ElapsedMilliseconds > 750)
                throw new InvalidOperationException(Strings.ReplacementTimedOutNarrowTheSearch);
            Append(output, text.AsSpan(start, hit.Index - start));
            var value = expand ? Replacement(text, hit.Index, replacement) : replacement;
            Append(output, preserveCase ? PreserveCase(text.AsSpan(hit.Index, hit.Length), value) : value);
            start = hit.Index + hit.Length;
        }
        Append(output, text.AsSpan(start));
        return output.ToString();
    }
}
