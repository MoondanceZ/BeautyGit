using BeautyGit.Core;

static class HunkContextChecks
{
    public static void Run(Action<bool, string> test)
    {
        var old = string.Join("\r\n", Enumerable.Range(1, 65));
        var next = old.Replace("12\r\n", "twelve\r\nextra\r\n").Replace("35\r\n", "new\r\n");
        var patch = PatchView.Parse("@@ -11,3 +11,4 @@\n 11\n-12\n+twelve\n+extra\n 13\n@@ -34,3 +35,3 @@\n 34\n-35\n+new\n 36\n");
        var first = patch.Hunks[0];
        var second = patch.Hunks[1];
        var context = new HunkContext(patch, old, next);
        context.Expand(first);
        test(context.Bounds(first) == new HunkContext.Range(10, 10, 0, 10) && !context.Bounds(second).Expanded, "expand ten lines per side only in requested hunk");
        var above = context.Lines(first, true).ToArray();
        var below = context.Lines(first, false).ToArray();
        test(
            above[0] is { Before: 1, After: 1, Text: "1" } && below[0] is { Before: 14, After: 15, Text: "14" } && below.All(l => l.Number < 0 && l.ChangeIndex < 0),
            "extra lines have independent old/new numbering and no stage IDs"
        );
        context.Expand(second);
        test(
            !context.Bounds(first).CanExpand && context.Bounds(second).AvailableAbove == 0 && below[^1].After + 1 == context.Lines(second, true).First().After,
            "adjacent blocks share their gap without duplicates"
        );
        context.Expand(second, above: false);
        context.Expand(second, above: false);
        test(
            context.Bounds(second).Below == 29 && context.Lines(second, false).Last() is { Before: 65, After: 66, Text: "65" },
            "directional expansion clamps at final line without newline"
        );
        context.Collapse(first);
        context.Expand(second, below: false);
        test(!context.Bounds(first).Expanded && context.Bounds(second).Above == 20 && context.Bounds(second).Below == 29, "collapse releases space without resetting another hunk");
        const string gapPatch = "@@ -1,0 +2 @@\n+added\n@@ -4 +4,0 @@\n-D\n";
        var gaps = PatchView.Parse(gapPatch);
        var inserted = new HunkContext(gaps, "A\nB\nC\nD\nE\n", "A\nadded\nB\nC\nE\n");
        inserted.Expand(gaps.Hunks[0]);
        inserted.Expand(gaps.Hunks[1]);
        test(
            inserted.Lines(gaps.Hunks[0], true).Single().Text == "A"
                && inserted.Lines(gaps.Hunks[0], false).Last() is { Text: "C", Before: 3, After: 4 }
                && inserted.Lines(gaps.Hunks[1], false).Single() is { Text: "E", Before: 5, After: 5 },
            "zero-length hunk ranges count gaps after the specified line"
        );
        var spaced = PatchView.Parse("@@ -1 +1 @@\n-X\n+ X\n@@ -3 +3 @@\n-C\n+c\n");
        var filtered = spaced.WithoutWhitespace().Hunks.Single();
        var filteredContext = new HunkContext(spaced, "X\nB\nC\n", " X\nB\nc\n");
        filteredContext.Expand(filtered);
        test(filteredContext.Lines(filtered, true).Single().Text == "B", "ignoring whitespace never leaks a hidden edit into context");
        try
        {
            _ = new HunkContext(patch, old, next.Replace("21\r\n", "later\r\n"));
            test(false, "stale gap must fail");
        }
        catch (InvalidOperationException e)
        {
            test(e.Message == Strings.FileChangedRefreshAndSelectTheHunk, "stale snapshot cannot introduce an unreviewed edit");
        }
    }
}
