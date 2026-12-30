using System.Globalization;
using System.Runtime.CompilerServices;

namespace BeautyGit;

public sealed partial class MainPage
{
    // A snapshot's lists are immutable. Don't regroup every file on each scroll or resize.
    static readonly ConditionalWeakTable<Array, Dictionary<string, string>> FileNames = new();

    static Dictionary<string, string> WorkLabels(Change[] files) => FileNames.GetValue(files, static key => FileLabels.Disambiguate(((Change[])key).Select(f => f.Path)));

    static Dictionary<string, string> HistoryLabels(FileDelta[] files) => FileNames.GetValue(files, static key => FileLabels.Disambiguate(((FileDelta[])key).Select(f => f.Path)));

    readonly Dictionary<(string Value, int Size, int Weight), int> labelWidths = [];
    string? labelFont;

    int LabelWidth(string value, int size, int weight)
    {
        if (labelFont != prefs.Fonts.UiFamily || labelWidths.Count >= 4096)
        {
            labelWidths.Clear();
            labelFont = prefs.Fonts.UiFamily;
        }
        var key = (value, size, weight);
        if (labelWidths.TryGetValue(key, out int width))
            return width;
        return labelWidths[key] = TextWidth(value, size, weight);
    }

    // Branches often share their entire prefix. Prefer whole trailing words
    // before falling back to a suffix that fits, even for a single long word.
    string BranchLabel(string name, int width, int size, int weight = 400, bool twoLines = false)
    {
        if (name.Length == 0 || LabelWidth(name, size, weight) <= width)
            return name;
        var starts = StringInfo.ParseCombiningCharacters(name);
        int FittingLength(bool fromEnd)
        {
            int lo = 0,
                hi = starts.Length;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                string part = fromEnd ? "…" + name[starts[^mid]..] : name[..starts[mid]];
                if (LabelWidth(part, size, weight) <= width)
                    lo = mid;
                else
                    hi = mid;
            }
            return lo;
        }
        string prefix = "";
        if (twoLines)
        {
            int first = FittingLength(false);
            if (first == 0)
                return "…";
            int split = starts[first];
            int boundary = name.LastIndexOfAny(['/', '-', '_'], split - 1) + 1;
            if (boundary > 0)
                split = boundary;
            prefix = name[..split] + "\n";
            if (LabelWidth(name[split..], size, weight) <= width)
                return prefix + name[split..];
        }
        else
        {
            int slash = name.LastIndexOf('/');
            if (slash >= 0 && LabelWidth(name[(slash + 1)..], size, weight) <= width)
                return LabelWidth("…" + name[slash..], size, weight) <= width ? "…" + name[slash..] : name[(slash + 1)..];
            // Preserve the part that distinguishes "order-management" from "store-management".
            var leaf = name[(slash + 1)..];
            if (leaf.Count(c => c is '-' or '_') < 2)
                return FitLabel(leaf, width, size, weight);
        }
        int count = FittingLength(true);
        if (count == 0)
            return prefix + "…";
        int start = starts[^count];
        for (int i = start; i < name.Length; i++)
            if ((name[i - 1] is '/' or '-' or '_') && name.Length - i >= count / 2)
                return prefix + "…" + name[i..];
        return prefix + "…" + name[start..];
    }

    // Keep the extension or the last path component visible. Cut only at text element boundaries.
    string FitLabel(string value, int width, int size, int weight = 400, bool path = false)
    {
        if (value.Length == 0 || LabelWidth(value, size, weight) <= width)
            return value;
        int slash = path ? value.LastIndexOfAny(['/', '\\']) : -1;
        if (slash >= 0)
        {
            string tail = "…" + value[slash..];
            if (LabelWidth(tail, size, weight) <= width)
            {
                int root = value.IndexOfAny(['/', '\\']);
                for (int at = slash; at > root; )
                {
                    at = value.LastIndexOfAny(['/', '\\'], at - 1);
                    if (at <= root || LabelWidth("…" + value[at..], size, weight) > width)
                        break;
                    tail = "…" + value[at..];
                }
                string both = value[..(root + 1)] + tail;
                return root != slash && LabelWidth(both, size, weight) <= width ? both : tail;
            }
            value = value[(slash + 1)..];
        }
        if (value.Length == 0)
            return "…";
        var starts = StringInfo.ParseCombiningCharacters(value);
        int lo = 0,
            hi = starts.Length;
        string Fit(int length)
        {
            int end = path ? (length + 1) / 2 : Math.Min(8, (length + 1) / 2);
            return value[..starts[length - end]] + "…" + (end == 0 ? "" : value[starts[^end]..]);
        }
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (LabelWidth(Fit(mid), size, weight) <= width)
                lo = mid;
            else
                hi = mid;
        }
        return Fit(lo);
    }

    // Keep path popups away from the file immediately above the pointer.
    static Node FileHint(string path, Node child, int offset = 12) =>
        new AwAUI.Controls.ToolTip
        {
            Content = path,
            Side = AwAUI.Controls.Primitives.Side.Right,
            SideOffset = offset,
            ShowDelay = 700,
            Children = [HintTarget(child)],
        };

    Node FileLabel(string path, Dictionary<string, string> labels, int width)
    {
        var label = labels.TryGetValue(path, out var unique) ? unique : Path.GetFileName(path);
        int size = prefs.Fonts.UiSize - 1;
        if (label.Length * size > width)
            label = FitLabel(label, width, size);
        return T(label, "small grow");
    }
}
