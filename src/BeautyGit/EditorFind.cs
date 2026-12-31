using System.Text.RegularExpressions;
using AwA.Arc;
using Input = AwAUI.UI.Input;

namespace BeautyGit;

public sealed partial class MainPage
{
    static void RefreshSearch(LocalEditor file)
    {
        file.FindRefresh?.Dispose();
        file.FindRefresh = null;
        file.SearchError = null;
        file.NoMatches = false;
        file.Pattern = null;
        if (!file.Finding || file.Query.Length == 0)
            return;
        try
        {
            var pattern = new EditorSearch(file.Query, file.MatchCase, file.WholeWord, file.UseRegex);
            file.NoMatches = !pattern.Any(file.Text);
            file.Pattern = pattern;
        }
        catch (ArgumentException)
        {
            file.SearchError = "正则表达式无效";
        }
        catch (RegexMatchTimeoutException)
        {
            file.SearchError = "搜索超时，请简化表达式";
        }
    }

    void FindInDocument(LocalEditor file, int direction)
    {
        if (file.Pattern is not { } pattern || file.View is not { } view || file.Buffer is not { } buffer)
            return;
        try
        {
            var start = file.MatchAt + (direction > 0 ? Math.Max(1, file.MatchLength) : 0);
            var hit = pattern.Find(file.Text, file.MatchAt < 0 ? 0 : start, direction < 0);
            file.MatchAt = hit.Index;
            file.MatchLength = hit.Length;
            file.NoMatches = hit.Index < 0;
            if (hit.Index >= 0)
            {
                var position = buffer.GetPositionAt(hit.Index);
                view.SetSelection(new(position, buffer.GetPositionAt(hit.Index + hit.Length)), "find");
                view.RevealPositionInCenterIfOutsideViewport(position);
            }
        }
        catch (RegexMatchTimeoutException)
        {
            file.SearchError = "搜索超时，请简化表达式";
        }
        Invalidate();
    }

    void ReplaceMatch(LocalEditor file, bool all, bool keepInputFocus = false)
    {
        if (file.Pattern is not { } pattern || file.Buffer is not { } buffer || file.Document is not { } doc)
            return;
        var text = file.Text;
        var start = !all && file.View?.GetSelection() is { } selected ? buffer.GetOffsetAt(new(selected.StartLineNumber, selected.StartColumn)) : 0;
        try
        {
            var hit = pattern.Find(text, start);
            if (hit.Index < 0)
                return;
            var at = all ? 0 : hit.Index;
            var end = all ? text.Length : at + hit.Length;
            var replacement = all ? doc.ReplaceAll(text, pattern, file.Replacement) : pattern.Replacement(text, at, file.Replacement);
            if (all && replacement == text)
                return;
            var edit = new EditorDocumentEdit(buffer.GetPositionAt(at), buffer.GetPositionAt(end), replacement);
            var result = buffer.ApplyEdits(new(buffer.Version, [edit]) { Source = all ? "replaceAll" : "replace" });
            if (!result.Applied)
            {
                NotifyError(result.Message ?? "无法替换选中内容。");
                return;
            }
            RefreshSearch(file);
            if (all)
            {
                file.MatchAt = -1;
                file.View?.FocusEditor();
                Invalidate();
                return;
            }
            file.MatchAt = at + replacement.Length - (hit.Length == 0 ? 0 : 1);
            file.MatchLength = 0;
            if (!keepInputFocus)
                file.View?.FocusEditor();
            FindInDocument(file, 1);
        }
        catch (RegexMatchTimeoutException)
        {
            file.SearchError = "替换超时，请简化表达式";
            Invalidate();
        }
        catch (InvalidOperationException ex)
        {
            NotifyError(ex.Message);
        }
    }

    void ToggleFind(LocalEditor file, bool open, bool replace = false)
    {
        if (open && !file.Finding && file.View?.GetSelection() is { } selection && selection.StartLineNumber == selection.EndLineNumber)
        {
            var length = selection.EndColumn - selection.StartColumn;
            if (length is > 0 and <= 512)
            {
                file.MatchAt = file.Buffer!.GetOffsetAt(new(selection.StartLineNumber, selection.StartColumn));
                file.MatchLength = length;
                var seed = file.Text.Substring(file.MatchAt, length);
                file.Query = file.UseRegex ? Regex.Escape(seed) : seed;
            }
        }
        file.Finding = open;
        file.Replacing = open && replace;
        RefreshSearch(file);
        Invalidate();
        Root!.RequestAfterLayout(() =>
        {
            if (!open)
            {
                file.View?.FocusEditor();
                return;
            }
            var target = file.Replacing && file.Query.Length != 0 ? file.Replace : file.Find;
            if (target.Current is not InputElement input)
                return;
            input.Focus(new FocusOptions { PreventScroll = true });
            input.SelectAll();
        });
    }

    void ToggleSearchOption(LocalEditor file, PhysicalKey key)
    {
        switch (key)
        {
            case PhysicalKey.KeyC:
                file.MatchCase = !file.MatchCase;
                break;
            case PhysicalKey.KeyW:
                file.WholeWord = !file.WholeWord;
                break;
            case PhysicalKey.KeyR:
                file.UseRegex = !file.UseRegex;
                break;
        }
        file.MatchAt = -1;
        RefreshSearch(file);
        Invalidate();
    }

    bool EditorKey(KeyEvent key)
    {
        if (editor is not { Document: not null } file || dialog != null || merge != null)
            return false;
        if (key.Modifiers == KeyModifiers.Control && key.Key.Equals("s", StringComparison.OrdinalIgnoreCase))
            SaveDocument(file);
        else if (key.Modifiers == KeyModifiers.Control && key.Key.Equals("f", StringComparison.OrdinalIgnoreCase))
            ToggleFind(file, true);
        else if (key.Modifiers == KeyModifiers.Control && key.Key.Equals("h", StringComparison.OrdinalIgnoreCase))
            ToggleFind(file, true, true);
        else if (file.Finding && key.Modifiers == KeyModifiers.Alt && key.PhysicalKey is PhysicalKey.KeyC or PhysicalKey.KeyW or PhysicalKey.KeyR)
            ToggleSearchOption(file, key.PhysicalKey);
        else if (file.Replacing && key.Key == "Enter" && (key.Modifiers == (KeyModifiers.Control | KeyModifiers.Alt) || file.Replace.Current?.IsFocused == true))
            ReplaceMatch(file, key.Modifiers.HasFlag(KeyModifiers.Control), keepInputFocus: true);
        else if (file.Finding && key.Key == "Escape")
            ToggleFind(file, false);
        else if (file.Finding && (key.Key == "F3" || key.Key == "Enter" && file.Find.Current?.IsFocused == true))
            FindInDocument(file, key.Modifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
        else
            return file.View?.HasTextFocus == true;
        key.PreventDefault();
        key.StopPropagation();
        return true;
    }

    static Node SearchOption(string label, string tooltip, PhysicalKey key, bool active, string css, Action action)
    {
        var button = Hit("findOption " + css + (active ? " findOptionOn" : ""), action, T(label, key == PhysicalKey.KeyW ? "findAb" : "small"));
        button.AriaLabel = tooltip;
        return Hint(tooltip, button);
    }

    Node DocumentSearch(LocalEditor file)
    {
        Node Option(string label, string tooltip, PhysicalKey key, bool active, string css) => SearchOption(label, tooltip, key, active, css, () => ToggleSearchOption(file, key));
        return Box(
            "column editorSearchPanel",
            Box(
                "line editorSearch",
                Tool(
                    file.Replacing ? L.ChevronDown : L.ChevronRight,
                    file.Replacing ? "收起替换" : "替换 (Ctrl + H)",
                    () => ToggleFind(file, true, !file.Replacing),
                    "toggleReplace"
                ),
                Box(
                    "line findShell",
                    new Input
                    {
                        Ref = file.Find,
                        Class = "searchInput",
                        Placeholder = "搜索",
                        Value = file.Query,
                        OnInput = e =>
                            Update(() =>
                            {
                                file.Query = e.Value;
                                file.MatchAt = -1;
                                RefreshSearch(file);
                            }),
                    },
                    Option("Aa", "区分大小写 (Alt + C)", PhysicalKey.KeyC, file.MatchCase, "findCase"),
                    Option("ab", "全字匹配 (Alt + W)", PhysicalKey.KeyW, file.WholeWord, "findWord"),
                    Option(".*", "使用正则表达式 (Alt + R)", PhysicalKey.KeyR, file.UseRegex, "findRegex")
                ),
                Tool(L.ArrowUp, "上一个 (Shift + F3)", () => FindInDocument(file, -1)),
                Tool(L.ArrowDown, "下一个 (F3)", () => FindInDocument(file, 1)),
                Tool(L.X, "关闭查找 (Esc)", () => ToggleFind(file, false), "closeFind")
            ),
            file.Replacing
                ? Box(
                    "line editorSearch editorReplace",
                    Box(
                        "line findShell",
                        new Input
                        {
                            Ref = file.Replace,
                            Class = "searchInput",
                            Placeholder = file.UseRegex ? "替换为 ($1, $2…)" : "替换为",
                            Value = file.Replacement,
                            OnInput = e => file.Replacement = e.Value,
                        }
                    ),
                    Btn("替换", () => ReplaceMatch(file, false), css: "flat replaceMatch"),
                    Btn("全部替换", () => ReplaceMatch(file, true), css: "flat replaceAll")
                )
                : null,
            file.SearchError != null || file.NoMatches ? T(file.SearchError ?? "无匹配", "tiny findWarning") : null
        );
    }
}
