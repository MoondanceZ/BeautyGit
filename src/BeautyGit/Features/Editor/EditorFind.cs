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
                file.SearchError = Strings.InvalidRegularExpression;
        }
        catch (RegexMatchTimeoutException)
        {
            if (!read.IsCancellationRequested)
                file.SearchError = Strings.SearchTimedOutSimplifyTheExpression;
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
            file.SearchError = Strings.SearchTimedOutSimplifyTheExpression;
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
            file.SearchError = Strings.SearchTimedOutSimplifyTheExpression;
        }
        Invalidate();
    }

    static string MatchLabel(LocalEditor file)
    {
        if (file.Matches is not { } index)
            return file.FindRead == null ? "" : Strings.Searching;
        if (index.Count == 0)
            return Strings.Count0Matches;
        var number = file.CurrentHit?.Number ?? 1;
        return index.Count > 9999 ? $"{number} / {index.Count}" : Strings.Of(number, index.Count);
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
            var replacement = all ? doc.ReplaceAll(text, pattern, file.Replacement, file.PreserveCase) : pattern.Replacement(text, at, file.Replacement, file.PreserveCase);
            if (all && replacement == text)
                return;
            var edit = new EditorDocumentEdit(buffer.GetPositionAt(at), buffer.GetPositionAt(end), replacement);
            var result = buffer.ApplyEdits(new(buffer.Version, [edit]) { Source = all ? "replaceAll" : "replace" });
            if (!result.Applied)
            {
                NotifyError(result.Message ?? Strings.CannotReplaceSelection);
                return;
            }
            RefreshSearch(file, offset: all ? 0 : at + replacement.Length + (hit.Length == 0 ? 1 : 0));
            if (all || !keepInputFocus)
                file.View?.FocusEditor();
        }
        catch (RegexMatchTimeoutException)
        {
            file.SearchError = Strings.ReplaceTimedOutSimplifyTheExpression;
            Invalidate();
        }
        catch (InvalidOperationException ex)
        {
            NotifyError(ex.Message);
        }
    }

    void ToggleFind(LocalEditor file, bool open, bool replace = false)
    {
        file.LineQuery = null;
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

    void OpenLineSearch(LocalEditor file)
    {
        if (file.LineQuery == null)
        {
            file.CloseSearchPanel();
            file.LineQuery = "";
        }
        Invalidate();
        Root!.RequestAfterLayout(() =>
        {
            if (editor != file || file.LineInput.Current is not InputElement input)
                return;
            input.Focus(new FocusOptions { PreventScroll = true });
            input.SelectAll();
        });
    }

    static int TargetLine(string? query, int? count) =>
        int.TryParse(query.AsSpan().Trim(), System.Globalization.NumberStyles.None, null, out var line) && line > 0 && line <= (count ?? int.MaxValue) ? line : 0;

    void FinishLineSearch(LocalEditor file, bool jump)
    {
        if (file.View is not { IsMounted: true } view)
            return;
        if (jump)
        {
            var line = TargetLine(file.LineQuery, file.Buffer!.LineCount);
            if (line == 0)
            {
                OpenLineSearch(file);
                return;
            }
            view.SetPosition(new(line, 1), "goToLine");
            view.RevealLineInCenter(line);
        }
        file.LineQuery = null;
        Invalidate();
        view.FocusEditor();
    }

    Node LineSearch(LocalEditor file)
    {
        var valid = TargetLine(file.LineQuery, file.Buffer!.LineCount) > 0;
        var invalid = !valid && !string.IsNullOrEmpty(file.LineQuery);
        var input = new Input
        {
            Ref = file.LineInput,
            Class = "searchInput",
            Placeholder = Strings.GoToLine,
            AriaLabel = Strings.GoToLine,
            Value = file.LineQuery!,
            OnInput = e => Update(() => file.LineQuery = e.Value),
        };
        return Box(
            "line editorSearchPanel lineSearch",
            Box("line findShell", input, T($"1 – {file.Buffer!.LineCount}", invalid ? "tiny error" : "tiny")),
            valid ? Tool(L.Check, Strings.GoEnter, () => FinishLineSearch(file, true), "goToLine") : Box("tool disabledJump", Icon(L.Check, 16)),
            Tool(L.X, Strings.CancelEsc, () => FinishLineSearch(file, false), "closeLine")
        );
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
        if (
            (key.Key == "ContextMenu" || key.PhysicalKey == PhysicalKey.F10 && key.Modifiers == KeyModifiers.Shift)
            && file.View is { HasTextFocus: true } view
            && file.Buffer is { } buffer
            && Root?.FocusManager.FocusedElement is { } focused
        )
            OpenActions(focused.BoundingRect.Center, menu => EditorMenu(menu, file, view, buffer, view.GetPosition()?.LineNumber ?? 1));
        else if (key.Modifiers == KeyModifiers.Control && key.Key.Equals("s", StringComparison.OrdinalIgnoreCase))
            SaveDocument(file);
        else if (key.Modifiers == KeyModifiers.Control && key.PhysicalKey == PhysicalKey.KeyG)
            OpenLineSearch(file);
        else if (file.LineQuery != null && key.Key == "Escape")
            FinishLineSearch(file, false);
        else if (file.LineInput.Current?.IsFocused == true && key.Key == "Enter")
            FinishLineSearch(file, true);
        else if (key.Modifiers == KeyModifiers.Control && key.Key.Equals("f", StringComparison.OrdinalIgnoreCase))
            ToggleFind(file, true);
        else if (key.Modifiers == KeyModifiers.Control && key.Key.Equals("h", StringComparison.OrdinalIgnoreCase))
            ToggleFind(file, true, true);
        else if (file.Replacing && key.Modifiers == KeyModifiers.Alt && key.PhysicalKey == PhysicalKey.KeyP)
            Update(() => file.PreserveCase = !file.PreserveCase);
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

    static readonly SvgDocument ClearSearchIcon = BranchIcon("M4 5l7 7m0-7-7 7M15 8h6M4 16h17M4 20h17");
    static readonly SvgDocument ReplaceIcon = BranchIcon("M4 10l3-7 3 7M5 8h4M4 14v2a2 2 0 0 0 2 2h5m-3-3 3 3-3 3M15 12h5v9h-5zM15 16h5");
    static readonly SvgDocument ReplaceAllIcon = BranchIcon("M3 10l3-7 3 7M4 8h4M13 8l3-6 3 6M14 6h4M3 14v2a2 2 0 0 0 2 2h4m-3-3 3 3-3 3M12 14h7v7h-7zM15 11h7v7");

    static Node ReplaceTool(bool all, bool enabled, Action invoke, string css)
    {
        var icon = all ? ReplaceAllIcon : ReplaceIcon;
        var title = all ? Strings.ReplaceAllCtrlAltEnter : Strings.ReplaceEnter;
        return enabled ? Tool(icon, title, invoke, css) : Hint(title, Box("tool disabledReplace", Icon(icon, 16)));
    }

    static Node ReplaceToggle(bool open, Action toggle, bool workspace)
    {
        var title =
            open ? Strings.HideReplace
            : workspace ? Strings.ShowReplaceCtrlShiftH
            : Strings.ShowReplaceCtrlH;
        var button = Hit("replaceToggle " + (workspace ? "workspaceToggle" : "toggleReplace"), toggle, Icon(open ? L.ChevronDown : L.ChevronRight, 15));
        button.AriaLabel = title;
        return Hint(title, button);
    }

    static Node PreserveCaseOption(bool active, Action toggle) => SearchOption("AB", Strings.PreserveCaseAltP, PhysicalKey.KeyP, active, "preserveCase", toggle);

    Node DocumentSearch(LocalEditor file)
    {
        Node Option(string label, string tooltip, PhysicalKey key, bool active, string css) => SearchOption(label, tooltip, key, active, css, () => ToggleSearchOption(file, key));
        var find = Box(
            "line findShell",
            new Input
            {
                Ref = file.Find,
                Class = "searchInput",
                Placeholder = Strings.Search,
                Value = file.Query,
                OnInput = e =>
                    Update(() =>
                    {
                        file.Query = e.Value;
                        RefreshSearch(file, offset: 0);
                    }),
            },
            Option("Aa", Strings.MatchCaseAltC, PhysicalKey.KeyC, file.MatchCase, "findCase"),
            Option("ab", Strings.WholeWordAltW, PhysicalKey.KeyW, file.WholeWord, "findWord"),
            Option(".*", Strings.RegularExpressionAltR, PhysicalKey.KeyR, file.UseRegex, "findRegex")
        );
        var replace = file.Replacing
            ? Box(
                "line findShell",
                new Input
                {
                    Ref = file.Replace,
                    Class = "searchInput",
                    Placeholder = file.UseRegex ? Strings.Replace12 : Strings.Replace,
                    Value = file.Replacement,
                    OnInput = e => file.Replacement = e.Value,
                },
                PreserveCaseOption(file.PreserveCase, () => Update(() => file.PreserveCase = !file.PreserveCase))
            )
            : null;
        var navigation = Box(
            "line editorSearch",
            T(MatchLabel(file), "tiny findCounter" + (file.NoMatches ? " error" : "")),
            Tool(L.ArrowUp, Strings.PreviousShiftF3, () => FindInDocument(file, -1)),
            Tool(L.ArrowDown, Strings.NextF3, () => FindInDocument(file, 1)),
            Tool(L.X, Strings.CloseFindEsc, () => ToggleFind(file, false), "closeFind")
        );
        var edits = file.Replacing
            ? Box(
                "line editorSearch",
                ReplaceTool(false, file.CurrentHit != null, () => ReplaceMatch(file, false), "replaceMatch"),
                ReplaceTool(true, file.Pattern != null && !file.NoMatches, () => ReplaceMatch(file, true), "replaceAll")
            )
            : null;
        return Box(
            "column editorSearchPanel",
            Box(
                "line workspaceFields",
                ReplaceToggle(file.Replacing, () => ToggleFind(file, true, !file.Replacing), false),
                Box("column grow workspaceInputs", find, replace),
                Box("column workspaceInputs", navigation, edits)
            ),
            file.SearchError != null ? T(file.SearchError, "tiny findWarning") : null
        );
    }
}
