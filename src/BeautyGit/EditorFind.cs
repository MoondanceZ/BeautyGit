using System.Text.RegularExpressions;
using AwA.Arc;
using Input = AwAUI.UI.Input;

namespace BeautyGit;

public sealed partial class MainPage
{
    async void RefreshSearch(LocalEditor file, bool reveal = true, int? offset = null)
    {
        var anchor = offset ?? Math.Max(0, file.MatchAt);
        if (
            file.Finding
            && reveal
            && file.CurrentHit is { } previous
            && file.View is { } view
            && file.Buffer is { } buffer
            && view.GetSelection() is { } selection
            && buffer.GetOffsetAt(new(selection.StartLineNumber, selection.StartColumn)) == previous.Index
            && buffer.GetOffsetAt(new(selection.EndLineNumber, selection.EndColumn)) == previous.Index + previous.Length
        )
            view.SetPosition(new(selection.StartLineNumber, selection.StartColumn), "find");
        file.ClearSearch();
        if (!file.Finding || file.Query.Length == 0)
            return;
        using var read = new CancellationTokenSource();
        file.FindRead = read;
        try
        {
            var pattern = new EditorSearch(file.Query, file.MatchCase, file.WholeWord, file.UseRegex);
            var text = file.Text;
            var matches =
                text.Length > 128 * 1024 || file.UseRegex && text.Length > 4096
                    ? await Task.Run(() => new EditorMatchIndex(pattern, text, read.Token), read.Token)
                    : new EditorMatchIndex(pattern, text);
            if (read.IsCancellationRequested)
                return;
            file.Pattern = pattern;
            file.Matches = matches;
            var number = matches.FirstAtOrAfter(anchor);
            if (number > 0)
                ShowMatch(file, number, reveal);
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested) { }
        catch (ArgumentException)
        {
            if (!read.IsCancellationRequested)
                file.SearchError = "正则表达式无效";
        }
        catch (RegexMatchTimeoutException)
        {
            if (!read.IsCancellationRequested)
                file.SearchError = "搜索超时，请简化表达式";
        }
        finally
        {
            if (file.FindRead == read)
            {
                file.FindRead = null;
                if (IsMounted && editor == file)
                    Invalidate();
            }
        }
    }

    void ShowMatch(LocalEditor file, int number, bool reveal)
    {
        if (file.View is not { } view || file.Buffer is not { } buffer || file.Matches is not { } matches)
            return;
        var hit = matches.At(number);
        file.CurrentHit = hit;
        if (reveal)
        {
            var position = buffer.GetPositionAt(hit.Index);
            view.SetSelection(new(position, buffer.GetPositionAt(hit.Index + hit.Length)), "find");
            view.RevealPositionInCenterIfOutsideViewport(position);
        }
        file.Marks ??= new();
        file.Marks.Paint(view, buffer, matches, hit);
    }

    void UpdateFindViewport(UIRoot root)
    {
        if (editor is not { Finding: true, Matches: { Count: > 256 } matches, CurrentHit: { } hit, Buffer: { } buffer, View: { } view, Marks: { } marks } file)
            return;
        try
        {
            marks.Paint(view, buffer, matches, hit);
        }
        catch (RegexMatchTimeoutException)
        {
            file.ClearSearch();
            file.SearchError = "搜索超时，请简化表达式";
            Invalidate();
        }
    }

    void FindInDocument(LocalEditor file, int direction)
    {
        if (file.Matches is not { Count: > 0 } matches || file.CurrentHit is not { } current)
            return;
        try
        {
            ShowMatch(file, (current.Number - 1 + direction + matches.Count) % matches.Count + 1, true);
        }
        catch (RegexMatchTimeoutException)
        {
            file.SearchError = "搜索超时，请简化表达式";
        }
        Invalidate();
    }

    static string MatchLabel(LocalEditor file)
    {
        if (file.Matches is not { } index)
            return file.FindRead == null ? "" : "搜索中…";
        if (index.Count == 0)
            return "共 0 项";
        var number = file.CurrentHit?.Number ?? 1;
        return index.Count > 9999 ? $"{number} / {index.Count}" : $"第 {number} 项，共 {index.Count} 项";
    }

    void ReplaceMatch(LocalEditor file, bool all, bool keepInputFocus = false)
    {
        if (file.Pattern is not { } pattern || file.Buffer is not { } buffer || file.Document is not { } doc)
            return;
        var text = file.Text;
        var start = Math.Max(0, file.MatchAt);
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
            RefreshSearch(file, offset: all ? 0 : at + replacement.Length + (hit.Length == 0 ? 1 : 0));
            if (all || !keepInputFocus)
                file.View?.FocusEditor();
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
        int? seedOffset = null;
        if (open && !file.Finding && file.View?.GetSelection() is { } selection && selection.StartLineNumber == selection.EndLineNumber)
        {
            var length = selection.EndColumn - selection.StartColumn;
            if (length is > 0 and <= 512)
            {
                seedOffset = file.Buffer!.GetOffsetAt(new(selection.StartLineNumber, selection.StartColumn));
                var seed = file.Text.Substring(seedOffset.Value, length);
                file.Query = file.UseRegex ? Regex.Escape(seed) : seed;
            }
        }
        file.Finding = open;
        file.Replacing = open && replace;
        RefreshSearch(file, offset: seedOffset);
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
        RefreshSearch(file, offset: 0);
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
                                RefreshSearch(file, offset: 0);
                            }),
                    },
                    Option("Aa", "区分大小写 (Alt + C)", PhysicalKey.KeyC, file.MatchCase, "findCase"),
                    Option("ab", "全字匹配 (Alt + W)", PhysicalKey.KeyW, file.WholeWord, "findWord"),
                    Option(".*", "使用正则表达式 (Alt + R)", PhysicalKey.KeyR, file.UseRegex, "findRegex")
                ),
                T(MatchLabel(file), "tiny findCounter" + (file.NoMatches ? " error" : "")),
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
            file.SearchError != null ? T(file.SearchError, "tiny findWarning") : null
        );
    }
}
