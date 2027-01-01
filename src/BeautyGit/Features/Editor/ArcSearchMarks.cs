using System.Runtime.CompilerServices;
using AwA.Arc;
using AwA.Arc.Editor;
using TextRange = AwA.Arc.Editor.TextRange;

namespace BeautyGit;

// Arc 0.3.11 exposes no public range-decoration API. Keep the .NET 10
// accessors here so upgrades can be checked by the editor render tests.
internal sealed class ArcSearchMarks
{
    const string Model = "AwA.Arc.Editor.Model.TextModel, AwA.Arc.Editor";
    const string Accessor = "AwA.Arc.Editor.Model.TextModel+ModelDecorationsChangeAccessor, AwA.Arc.Editor";
    const string Options = "AwA.Arc.Editor.Model.ModelDecorationOptions, AwA.Arc.Editor";
    const string View = "AwA.Arc.Editor.ViewModel.ViewModel, AwA.Arc.Editor";
    internal const string Surface = "AwA.Arc.CodeEditorSurface, AwA.Arc.Editor.Controls";
    const string Palette = "AwA.Arc.CodeEditorPalette, AwA.Arc.Editor.Controls";

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Surface")]
    [return: UnsafeAccessorType(Surface)]
    internal static extern object GetSurface(CodeEditor editor);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Palette")]
    [return: UnsafeAccessorType(Palette)]
    static extern object GetPalette([UnsafeAccessorType(Surface)] object surface);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<FindMatchHighlight>k__BackingField")]
    static extern ref AwAUI.Color Highlight([UnsafeAccessorType(Palette)] object palette);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<FindMatch>k__BackingField")]
    static extern ref AwAUI.Color Current([UnsafeAccessorType(Palette)] object palette);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<FindMatchBorder>k__BackingField")]
    static extern ref AwAUI.Color Border([UnsafeAccessorType(Palette)] object palette);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Model")]
    [return: UnsafeAccessorType(Model)]
    static extern object GetModel(CodeEditor editor);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    [return: UnsafeAccessorType(Accessor)]
    static extern object Changes([UnsafeAccessorType(Model)] object model, int ownerId);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    [return: UnsafeAccessorType(Options)]
    static extern object Style(string name);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_ClassName")]
    static extern void SetClass([UnsafeAccessorType(Options)] object options, string name);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "AddDecoration")]
    static extern string Add([UnsafeAccessorType(Accessor)] object changes, TextRange range, [UnsafeAccessorType(Options)] object options);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RemoveDecoration")]
    static extern void Remove([UnsafeAccessorType(Accessor)] object changes, string id);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_ViewModel")]
    [return: UnsafeAccessorType(View)]
    static extern object? GetView(CodeEditor editor);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetVisibleRangesPlusViewportAboveBelow")]
    static extern List<TextRange> Visible([UnsafeAccessorType(View)] object view);

    readonly Dictionary<EditorHit, string> ids = [];
    readonly object active = CreateStyle("arc-find-match-current");
    readonly object other = CreateStyle("arc-find-match");
    CodeEditor? editor;
    EditorHit? selected;
    int from = -1,
        to = -1;
    public int Count => ids.Count;

#if DEBUG
    public bool Contains(int number) => ids.Keys.Any(hit => hit.Number == number);
#endif

    static object CreateStyle(string name)
    {
        var style = Style("find-match");
        SetClass(style, name);
        return style;
    }

    public void Clear()
    {
        if (editor is { IsMounted: true } view && ids.Count > 0)
        {
            var changes = Changes(GetModel(view), 0);
            foreach (var id in ids.Values)
                Remove(changes, id);
        }
        ids.Clear();
        selected = null;
        editor = null;
        from = to = -1;
    }

    public void Paint(CodeEditor view, EditorDocument buffer, EditorMatchIndex matches, EditorHit current)
    {
        if (!view.IsMounted || GetView(view) is not { } vm)
            return;
        var start = 0;
        var end = buffer.Length;
        if (matches.Count > 256)
        {
            var visible = Visible(vm);
            if (visible.Count > 0)
            {
                start = buffer.GetOffsetAt(visible[0].Start);
                end = buffer.GetOffsetAt(visible[^1].End);
            }
        }
        if (from == start && to == end && selected == current)
            return;
        var wanted = matches.Between(start, end, 1536).ToHashSet();
        if (current.Length > 0)
            wanted.Add(current);
        Apply(view, buffer, wanted, current);
        from = start;
        to = end;
    }

    public void PaintWorkspace(CodeEditor view, EditorDocument buffer, WorkspaceFile file, WorkspaceHit hit)
    {
        // The repository scan has already bounded and verified these offsets.
        var wanted = file.Hits.Where(h => h.Length > 0).Select(h => new EditorHit(h.Offset, h.Length, 0)).ToHashSet();
        Apply(view, buffer, wanted, new(hit.Offset, hit.Length, 0));
    }

    void Apply(CodeEditor view, EditorDocument buffer, HashSet<EditorHit> wanted, EditorHit current)
    {
        if (editor != view)
        {
            Clear();
            // This creates Arc's lazy find contribution (including its two native
            // decoration styles) without opening a second search panel.
            view.CloseFind();
            // Arc creates an independent palette for each editor surface.
            var palette = GetPalette(GetSurface(view));
            var dark = ArcThemeManager.Appearance == ArcAppearance.Dark;
            Highlight(palette) = dark ? AwAUI.Color.FromRgba(26, 75, 74, 255) : AwAUI.Color.FromRgba(162, 241, 205, 255);
            Current(palette) = dark ? AwAUI.Color.FromRgba(27, 95, 86, 255) : AwAUI.Color.FromRgba(122, 232, 187, 255);
            Border(palette) = AwAUI.Color.FromRgba(225, 62, 72, 255);
            editor = view;
        }
        var changes = Changes(GetModel(view), 0);
        foreach (var old in ids.Keys)
        {
            if (wanted.Contains(old) && (old == selected) == (old == current))
                continue;
            Remove(changes, ids[old]);
            ids.Remove(old);
        }
        foreach (var hit in wanted)
        {
            if (ids.ContainsKey(hit))
                continue;
            var range = new TextRange(buffer.GetPositionAt(hit.Index), buffer.GetPositionAt(hit.Index + hit.Length));
            ids[hit] = Add(changes, range, hit == current ? active : other);
        }
        selected = current;
    }
}
