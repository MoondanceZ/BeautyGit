namespace BeautyGit.Core;

public readonly record struct EditorHit(int Index, int Length, int Number);

// Store only one offset per block. Even 4 MiB of single-character hits need
// just 64 KiB of offsets, and moving backwards never rescans the entire file.
public sealed class EditorMatchIndex
{
    const int Step = 256;
    readonly List<int> starts = [];
    readonly EditorSearch pattern;
    readonly string text;
    public int Count { get; }

    public EditorMatchIndex(EditorSearch pattern, string text, CancellationToken ct = default)
    {
        this.pattern = pattern;
        this.text = text;
        foreach (var hit in pattern.Matches(text))
        {
            if (Count % Step == 0)
            {
                ct.ThrowIfCancellationRequested();
                starts.Add(hit.Index);
            }
            Count++;
        }
    }

    public EditorHit At(int number)
    {
        if (number < 1 || number > Count)
            throw new ArgumentOutOfRangeException(nameof(number));
        var block = (number - 1) / Step;
        var n = block * Step;
        foreach (var hit in pattern.Matches(text, starts[block]))
            if (++n == number)
                return new(hit.Index, hit.Length, n);
        throw new InvalidOperationException(Strings.MatchesChangedSearchAgain);
    }

    int Block(int offset)
    {
        var index = starts.BinarySearch(offset);
        return index < 0 ? Math.Max(0, ~index - 1) : index;
    }

    public int FirstAtOrAfter(int offset)
    {
        if (Count == 0)
            return 0;
        var block = Block(offset);
        var n = block * Step;
        foreach (var hit in pattern.Matches(text, starts[block]))
        {
            if (hit.Index >= offset)
                return n + 1;
            n++;
        }
        return 1;
    }

    public List<EditorHit> Between(int start, int end, int limit)
    {
        List<EditorHit> hits = [];
        if (Count == 0 || limit <= 0)
            return hits;
        var block = Block(start);
        var n = block * Step;
        foreach (var hit in pattern.Matches(text, starts[block]))
        {
            if (hit.Index > end)
                break;
            n++;
            if (hit.Index + hit.Length <= start || hit.Length == 0)
                continue;
            hits.Add(new(hit.Index, hit.Length, n));
            if (hits.Count == limit)
                break;
        }
        return hits;
    }
}
