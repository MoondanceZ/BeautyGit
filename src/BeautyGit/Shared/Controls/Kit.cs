namespace BeautyGit;

public sealed partial class MainPage
{
    static string Resource(string name)
    {
        using var stream = typeof(MainPage).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    static readonly Dictionary<string, SvgDocument> Art = [];

    static SvgDocument Graphic(string name)
    {
        if (!Art.TryGetValue(name, out var svg))
            Art[name] = svg = SvgDocument.Parse(Resource("Icons." + name));
        return svg;
    }

    static Node Icon(SvgDocument doc, int size = 16, string css = "") => new Icon(doc) { Size = size + "px", Class = css };

    static Node Logo(string id, int size = 18) => Icon(Graphic(id), size);

    static Text T(string s, string css = "") => new(s) { Class = css };

    static Node CountBadge(int count, bool changed = false)
    {
        var size = count switch
        {
            < 100 => "",
            < 1000 => " largeCount",
            _ => " denseCount",
        };
        var badge = T(count > 9999 ? "9999+" : count.ToString(), "count numberBadge" + size + (changed ? " changeCount" : ""));
        return count > 9999 ? Hint(count.ToString(), badge) : badge;
    }

    static Div Box(string css, params Node?[] children) => new() { Class = css, Children = [.. children.OfType<Node>()] };

    static Div ListBox(string css, IEnumerable<Node> items) => new() { Class = css, Children = [.. items] };

    static Node Gap() => Box("grow");

    static Div Hit(string css, Action click, params Node?[] nodes) =>
        new()
        {
            Class = css,
            Children = [.. nodes.OfType<Node>()],
            TabIndex = 0,
            OnClick = e =>
            {
                e.StopPropagation();
                click();
            },
            OnKeyDown = e =>
            {
                if (e.Key == "Enter" || e.Key == " ")
                {
                    e.StopPropagation();
                    click();
                }
            },
        };

    static ElementNode HintTarget(Node child)
    {
        var target = child as ElementNode ?? Box("line", child);
        // FocusScope restores focus after a dialog closes. Don't let that reopen the tooltip.
        target.OnFocus += static e =>
        {
            if (e.Origin == FocusOrigin.Programmatic)
                e.PreventDefault();
        };
        return target;
    }

    static Node Hint(string title, Node child) =>
        new AwAUI.Controls.ToolTip
        {
            Content = title,
            ShowDelay = 400,
            Children = [HintTarget(child)],
        };

    static Node Tool(SvgDocument icon, string name, Action click, string css = "", int? rightOffset = null)
    {
        var button = Hit("tool " + css, click, Icon(icon, 16));
        button.AriaLabel = name;
        return rightOffset is int offset ? FileHint(name, button, offset) : Hint(name, button);
    }

    static Node LabeledTool(SvgDocument icon, string label, Action click, string css = "", string? hint = null)
    {
        var button = Hit("btn flat labeledTool " + css, click, Icon(icon, 15), T(label));
        button.AriaLabel = hint ?? label;
        return hint == null ? button : Hint(hint, button);
    }

    static Node Btn(string name, Action click, SvgDocument? icon = null, string css = "outline") => Hit("btn " + css, click, icon == null ? null : Icon(icon, 16), T(name));

    // A full-height text area lets the surrounding viewport own both wheel and thumb scrolling.
    static Div ScrollEditor(string css, TextArea input) => Box("column editorScroll " + css, EditorContent("editorContent", input));

    static Div EditorContent(string css, TextArea input)
    {
        input.OnSelectionChange += e =>
        {
            if (e.Target is not InputElement field || field.Root is not { } root)
                return;
            var position = field.SelectionFocus;
            root.RequestAfterLayout(async () =>
            {
                // A paste can reflow the text. The input client updates the caret during paint.
                await Task.Yield();
                if (
                    !field.IsFocused
                    || field.Root != root
                    || field.SelectionFocus != position
                    || root.Input.TextInputTarget != field
                    || root.Input.TextInputMethod?.Client is not { } client
                )
                    return;
                var scroll = field.GetScrollContainer();
                if (scroll?.Element is not { } view || !view.HasClass("editorScroll") || scroll.MaxOffset.Y <= 0)
                    return;
                var caret = client.GetCaretRect();
                var bounds = view.BoundingRect;
                double delta = Math.Min(0, caret.Top - bounds.Top - 5) + Math.Max(0, caret.Bottom - bounds.Bottom + 5);
                if (Math.Abs(delta) > .5)
                    scroll.JumpTo(0, Math.Clamp(scroll.OffsetY + delta, 0, scroll.MaxOffset.Y));
            });
        };
        // TextArea auto height counts explicit line breaks only. Measure soft wraps at the
        // same width and reserve the final empty line without changing the user's text.
        var measure = T(input.Value + "\u200B", "editorText editorMeasure");
        measure.AriaHidden = true;
        return Box("column " + css, measure, input);
    }

    Node Txt(string placeholder, string value, Action<string> edit, string key, bool multi = false, bool secret = false, bool submit = false, bool autoGrow = false)
    {
        if (multi)
            return ScrollEditor(
                autoGrow ? "edit multi autoGrow" : "edit multi",
                new TextArea
                {
                    Key = key,
                    Class = value.Length == 0 ? "editorText emptyInput" : "editorText",
                    Value = value,
                    Placeholder = placeholder,
                    OnKeyDown = e => SubmitInput(e, KeyModifiers.Control),
                    OnInput = e => Update(() => edit(e.Value)),
                }
            );
        var empty = value.Length == 0;
        return new Input
        {
            Key = key,
            Class = empty ? "edit emptyInput" : "edit",
            InputType = secret ? "password" : "text",
            IsSensitive = secret,
            Value = value,
            Placeholder = placeholder,
            OnKeyDown = submit ? e => SubmitInput(e, KeyModifiers.None) : null,
            OnInput = e =>
            {
                edit(e.Value);
                if (empty != (e.Value.Length == 0) && dialog != null)
                    Invalidate();
            },
        };
    }

    // Opt in only on simple forms. In particular, typing a deletion confirmation must never submit it.
    void SubmitInput(KeyEvent e, KeyModifiers modifiers)
    {
        if (e.DefaultPrevented || e.IsComposing || e.Key != "Enter" || e.Modifiers != modifiers || dropdown != Dropdown.None || MenuVisible || askDiscard)
            return;
        e.StopPropagation();
        e.PreventDefault();
        if (!e.IsRepeat && busy == "" && dialog != null)
            Apply();
    }

    static Div Search(string label, string value, Action<string> edit, string key, string inputClass = "searchInput", SvgDocument? icon = null)
    {
        var input = new Input
        {
            Class = value.Length == 0 ? inputClass + " emptyInput" : inputClass,
            Key = key,
            AriaLabel = label,
            Placeholder = label,
            Value = value,
            Ref = new(),
            OnInput = e => edit(e.Value),
        };
        void Clear()
        {
            input.Ref?.Current?.Focus(new FocusOptions { PreventScroll = true });
            edit("");
        }
        var clear = value.Length > 0 ? Hit("clear", Clear, Icon(L.X, 13)) : null;
        if (clear != null)
            clear.AriaLabel = Strings.ClearSearch;
        return Box("find", Icon(icon ?? L.Search, 15), input, clear);
    }

    static string Shorten(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

    static string Since(DateTime when)
    {
        var t = DateTime.Now - when;
        return t.TotalMinutes < 1 ? Strings.JustNow
            : t.TotalHours < 1 ? Strings.MinAgo((int)t.TotalMinutes)
            : t.TotalDays < 1 ? Strings.HrAgo((int)t.TotalHours)
            : when.ToString("MM-dd HH:mm");
    }
}
