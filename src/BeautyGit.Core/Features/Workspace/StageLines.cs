using System.Text;

namespace BeautyGit.Core;

public sealed partial class Repository
{
    public async Task StageLines(Change file, bool reverse, string displayed, IReadOnlyCollection<int> lines, CancellationToken ct = default)
    {
        if (file.Conflict || (reverse ? file.Index : file.Tree) != 'M' || lines.Count == 0)
            throw new InvalidOperationException(Strings.SelectChangedLinesInAPlainText);
        var fresh = await Diff(file, reverse, ct, exact: true);
        if (displayed != fresh)
            throw new InvalidOperationException(Strings.FullDiffDiffersFromPreviewRefreshOr);
        var view = PatchView.Parse(fresh);
        if (!view.SupportsPartial)
            throw new InvalidOperationException(Strings.ThisFileDoesNotSupportStagingBy);
        var partial = SelectedLines(view, reverse, lines);
        List<string> args = ["apply", "--cached", "--whitespace=nowarn"];
        if (reverse)
            args.Add("--reverse");
        (await Run([.. args, "-"], partial, ct)).Require();
    }

    // In both directions the index is the input. Unselected input lines stay
    // as context. Unselected output lines disappear. Preserve the original CRs.
    internal static string SelectedLines(PatchView patch, bool reverse, IReadOnlyCollection<int> lines)
    {
        var remaining = lines.ToHashSet();
        var output = new StringBuilder(patch.Header);
        var offset = 0;
        foreach (var hunk in patch.Hunks)
        {
            if (!PatchView.TryHeader(hunk.Label, out var old, out var next, out var oldGap, out var newGap))
                throw new InvalidOperationException(Strings.InvalidHunkHeaderRefreshAndTryAgain);
            var first = reverse ? next + (newGap ? 1 : 0) : old + (oldGap ? 1 : 0);
            int before = 0,
                after = 0;
            var body = new StringBuilder();
            var raw = hunk.Content.Span;
            var rows = raw.Split('\n');
            rows.MoveNext(); // skip the header, keep original CRs on content lines
            bool included = false,
                keep = false;
            for (var i = 0; i < hunk.Lines.Length; i++)
            {
                var line = hunk.Lines[i];
                if (!rows.MoveNext())
                    throw new InvalidOperationException(Strings.IncompleteHunkRefreshAndTryAgain);
                var value = raw[rows.Current];
                var kind = line.Kind;
                if (kind == '\\')
                {
                    if (keep)
                        body.Append(value).Append('\n');
                    continue;
                }
                keep = true;
                if (kind is '+' or '-')
                {
                    if (remaining.Remove(line.Number))
                        included = true;
                    else if (kind == (reverse ? '-' : '+'))
                    {
                        keep = false;
                        continue;
                    }
                    else
                        kind = ' ';
                }
                if (kind != '+')
                    before++;
                if (kind != '-')
                    after++;
                body.Append(kind).Append(value[1..]).Append('\n');
            }
            if (!included)
                continue;
            var oldStart = first + (reverse ? offset : 0) - (before == 0 ? 1 : 0);
            var newStart = first + (reverse ? 0 : offset) - (after == 0 ? 1 : 0);
            output.Append($"@@ -{oldStart},{before} +{newStart},{after} @@\n").Append(body);
            offset += reverse ? before - after : after - before;
        }
        if (remaining.Count > 0 || output.Length == patch.Header.Length)
            throw new InvalidOperationException(Strings.SelectedLinesChangedSelectAgain);
        return output.ToString();
    }
}
