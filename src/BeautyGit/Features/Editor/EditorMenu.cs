using System.Runtime.CompilerServices;
using AwA.Arc;
using AwA.Arc.Editor;

namespace BeautyGit;

public sealed partial class MainPage
{
    // Arc handles left clicks itself, but doesn't expose its pointer-to-document mapping publicly.
    const string MouseTarget = "AwA.Arc.CodeEditorMouseTarget, AwA.Arc.Editor.Controls";

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ToLocal")]
    static extern Point EditorLocal([UnsafeAccessorType(ArcSearchMarks.Surface)] object surface, Point point);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "HitTest")]
    [return: UnsafeAccessorType(MouseTarget)]
    static extern object EditorTarget([UnsafeAccessorType(ArcSearchMarks.Surface)] object surface, Point point);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Position")]
    static extern TextPosition? EditorPosition([UnsafeAccessorType(MouseTarget)] object target);

    static readonly SvgDocument EditorCutIcon = BranchIcon("M9 6a3 3 0 1 1-6 0 3 3 0 1 1 6 0M9 18a3 3 0 1 1-6 0 3 3 0 1 1 6 0M8 8l12 12M8 16 20 4");
    static readonly SvgDocument EditorSelectIcon = BranchIcon("M3 7V3h4M17 3h4v4M21 17v4h-4M7 21H3v-4M7 9h10M7 15h10");

    Node EditorContext(LocalEditor file, CodeEditor input)
    {
        var host = Box("column grow editorContext", input);
        host.OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Right || file.View is not { } view || file.Buffer is not { } buffer)
                return;
            e.StopPropagation();
            e.PreventDefault();
            var surface = ArcSearchMarks.GetSurface(view);
            if (EditorPosition(EditorTarget(surface, EditorLocal(surface, e.Position))) is not { } position)
                return;
            var offset = buffer.GetOffsetAt(position);
            if (
                !view.GetSelections()
                    .Any(s => !s.IsEmpty && offset >= buffer.GetOffsetAt(new(s.StartLineNumber, s.StartColumn)) && offset <= buffer.GetOffsetAt(new(s.EndLineNumber, s.EndColumn)))
            )
                view.SetPosition(position, "mouse");
            OpenActions(e.Position, menu => EditorMenu(menu, file, view, buffer, position.LineNumber));
        };
        return host;
    }

    void EditorMenu(MenuItems menu, LocalEditor file, CodeEditor view, EditorDocument buffer, int line)
    {
        void Add(string key, SvgDocument icon, string label, string? shortcut, Action action, bool enabled = true, bool focusEditor = true) =>
            menu.Add(
                key,
                icon,
                label,
                () =>
                {
                    if (editor != file || file.View != view || !view.IsMounted)
                        return;
                    // Let the search input take focus when the menu closes.
                    menu.RestoreFocus = focusEditor;
                    if (focusEditor)
                        view.FocusEditor();
                    action();
                },
                shortcut,
                enabled
            );
        async void ClipboardAction(string action)
        {
            try
            {
                await view.ExecuteCommand("editor.action.clipboard" + action + "Action");
            }
            catch (Exception ex)
            {
                NotifyError(ex.Message);
            }
        }
        Add("editorUndo", L.Undo2, Strings.Undo, "Ctrl+Z", () => view.Undo(), view.CanUndo);
        Add("editorRedo", L.Redo2, Strings.Redo, "Ctrl+Y", () => view.Redo(), view.CanRedo);
        menu.Divider();
        Add("editorCut", EditorCutIcon, Strings.Cut, "Ctrl+X", () => ClipboardAction("Cut"));
        Add("editorCopy", L.Copy, Strings.TagActionsCopy, "Ctrl+C", () => ClipboardAction("Copy"));
        Add("editorPaste", L.Clipboard, Strings.Paste, "Ctrl+V", () => ClipboardAction("Paste"));
        Add("editorSelectAll", EditorSelectIcon, Strings.SelectAll, "Ctrl+A", () => view.SetSelection(new(new(1, 1), buffer.GetPositionAt(buffer.Length))));
        menu.Divider();
        Add("editorFind", L.Search, Strings.Find, "Ctrl+F", () => ToggleFind(file, true), focusEditor: false);
        Add("editorReplace", ReplaceIcon, Strings.Replace, "Ctrl+H", () => ToggleFind(file, true, true), focusEditor: false);
        Add("editorGoToLine", LocateIcon, Strings.GoToLine, "Ctrl+G", () => OpenLineSearch(file), focusEditor: false);
        menu.Divider();
        var path = EditorHistoryPath(file, data!.Changes.FirstOrDefault(c => c.Path == file.Path));
        Add("editorFileHistory", L.Clock, Strings.ViewFileHistory, null, () => FileHistory(path!), path != null);
        Add("editorLineHistory", BlameIcon, Strings.ViewLineHistory, null, () => EditorLineHistory(file, path!, line), path != null && file.Blame != null);
        menu.Divider();
        Add("editorSave", L.Save, Strings.Save, "Ctrl+S", () => SaveDocument(file), file.Dirty);
    }
}
