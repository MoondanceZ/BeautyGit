namespace BeautyGit.Core;

// A display-only projection. Git hunk numbers, patch bytes and selectable line IDs
// always come from the original patch. Adjacent hunks share each unchanged gap.
public sealed class HunkContext
{
    public const int Step = 10;

    sealed class Block(int oldStart, int newStart, int oldEnd, int end)
    {
        public readonly int Old = oldStart,
            Start = newStart,
            OldEnd = oldEnd,
            End = end;
        public int Above,
            Below;
    }

    readonly string[] lines;
    readonly Block[] blocks;
    readonly Dictionary<string, int> byHeader = new(StringComparer.Ordinal);

    public static async Task<HunkContext> Read(Repository repo, FileVersion version, PatchView original, CancellationToken token = default)
    {
        if (version.Before is not { } before)
            throw new InvalidOperationException(Strings.NoMoreHunkContext);
        async Task<string> Load(FileVersion side)
        {
            var preview = await repo.ReadFile(side, token);
            if (preview.Message != null)
                throw new InvalidOperationException(preview.Message);
            return preview.Text;
        }
        var snapshots = await Task.WhenAll(Load(new(before.Path, before.Tree)), Load(version));
        return new(original, snapshots[0], snapshots[1], token);
    }

    public HunkContext(PatchView original, string oldText, string newText, CancellationToken token = default)
    {
        static string[] Split(string text) => text.Length == 0 ? [] : (text.EndsWith('\n') ? text[..^1] : text).Split('\n');
        var old = Split(oldText);
        lines = Split(newText);
        blocks = new Block[original.Hunks.Length];
        int left = 0,
            right = 0;

        // Recheck both snapshots before borrowing any lines. In particular a new
        // edit in an otherwise unchanged gap must not appear on the index side.
        static void Require(bool ok)
        {
            if (!ok)
                throw new InvalidOperationException(Strings.FileChangedRefreshAndSelectTheHunk);
        }
        static bool Matches(string[] side, int at, ReadOnlySpan<char> value)
        {
            if (at < 0 || at >= side.Length)
                return false;
            if (at == 0)
                value = value.TrimStart('\uFEFF');
            return side[at].AsSpan().TrimEnd('\r').SequenceEqual(value);
        }
        void Gap(int oldEnd, int newEnd)
        {
            Require(oldEnd >= left && oldEnd <= old.Length && newEnd <= lines.Length && oldEnd - left == newEnd - right);
            while (left < oldEnd)
            {
                if ((left & 1023) == 0)
                    token.ThrowIfCancellationRequested();
                Require(Matches(old, left++, lines[right++].AsSpan().TrimEnd('\r')));
            }
        }

        for (var i = 0; i < original.Hunks.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var hunk = original.Hunks[i];
            Require(PatchView.TryHeader(hunk.Label, out var a, out var b, out var oldGap, out var newGap));
            // Zero-length ranges identify the gap AFTER the indicated line.
            var oldStart = oldGap ? a : a - 1;
            var start = newGap ? b : b - 1;
            Gap(oldStart, start);
            foreach (var line in hunk.Lines)
            {
                if (line.Before.HasValue)
                    Require(Matches(old, left++, line.Characters));
                if (line.After.HasValue)
                    Require(Matches(lines, right++, line.Characters));
            }
            blocks[i] = new(oldStart, start, left, right);
            // Whitespace filtering can remove whole hunks. Their original headers
            // still define the limits on both sides of the visible blocks.
            byHeader.Add(hunk.Label, i);
        }
        Gap(old.Length, lines.Length);
    }

    public readonly record struct Range(int Above, int Below, int AvailableAbove, int AvailableBelow)
    {
        public bool Expanded => Above > 0 || Below > 0;
        public bool CanExpand => AvailableAbove > 0 || AvailableBelow > 0;
    }

    public Range Bounds(DiffHunk hunk)
    {
        var i = byHeader[hunk.Label];
        var block = blocks[i];
        var first = i == 0 ? 0 : blocks[i - 1].End + blocks[i - 1].Below;
        var last = i + 1 == blocks.Length ? lines.Length : blocks[i + 1].Start - blocks[i + 1].Above;
        return new(block.Above, block.Below, block.Start - block.Above - first, last - block.End - block.Below);
    }

    public void Expand(DiffHunk hunk, bool above = true, bool below = true)
    {
        var room = Bounds(hunk);
        var block = blocks[byHeader[hunk.Label]];
        if (above)
            block.Above += Math.Min(Step, room.AvailableAbove);
        if (below)
            block.Below += Math.Min(Step, room.AvailableBelow);
    }

    public void Collapse(DiffHunk hunk)
    {
        var block = blocks[byHeader[hunk.Label]];
        block.Above = block.Below = 0;
    }

    public IEnumerable<DiffLine> Lines(DiffHunk hunk, bool above)
    {
        var block = blocks[byHeader[hunk.Label]];
        var first = above ? block.Start - block.Above : block.End;
        var count = above ? block.Above : block.Below;
        var offset = above ? block.Old - block.Start : block.OldEnd - block.End;
        for (var i = first; i < first + count; i++)
            yield return new(' ', lines[i].TrimEnd('\r'), i + 1 + offset, i + 1);
    }
}
