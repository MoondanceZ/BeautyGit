namespace BeautyGit;

public sealed partial class MainPage
{
    enum Dropdown
    {
        None,
        Template,
        PatchFile,
        Remote,
        Destination,
        LocalBranch,
        Project,
        LfsRemote,
        Theme,
        UiLanguage,
        CommitLanguage,
        UiFont,
        CodeFont,
        AvatarSource,
        AvatarStyle,
        Model,
    }

    Dropdown dropdown;
    readonly Dictionary<Dropdown, Ref<Element>> dropdownAnchors = [];
    readonly Ref<Element> dropdownPanel = new();

    void ToggleDropdown(Dropdown kind) => Update(() => dropdown = dropdown == kind ? Dropdown.None : kind);

    Div DropdownOptions(Div list)
    {
        list.Class += " dropdown dropdownPanel";
        list.Ref = dropdownPanel;
        return list;
    }

    void MoveChoice(string key)
    {
        if (dropdownPanel.Current is not { IsAttached: true } panel)
            return;
        var choices = Root!.FocusManager.GetTabOrder(panel).Where(x => x.HasClass("choice")).ToArray();
        if (choices.Length == 0)
            return;
        var at = Array.FindIndex(choices, x => x.IsFocused);
        if (at < 0)
            at = Array.FindIndex(choices, x => x.HasClass("chosen") || x.HasClass("on"));
        var next = key switch
        {
            "Home" => 0,
            "End" => choices.Length - 1,
            "ArrowUp" => at < 0 ? choices.Length - 1 : Math.Max(0, at - 1),
            _ => Math.Min(choices.Length - 1, at + 1),
        };
        choices[next].Focus(new FocusOptions { Origin = FocusOrigin.Keyboard, FocusVisible = true });
    }

    void DropdownKey(KeyEvent e)
    {
        // The model combobox provides its own editable keyboard navigation.
        if (dropdown == Dropdown.Model || e.Modifiers != KeyModifiers.None)
            return;
        if (e.Key == "Escape")
            Update(CloseDropdown);
        else if (e.Key is "ArrowDown" or "ArrowUp" || e.Key is "Home" or "End" && Root!.FocusManager.FocusedElement is not InputElement)
            MoveChoice(e.Key);
        else
            return;
        e.StopPropagation();
        e.PreventDefault();
    }

    void CloseOutsideDropdown(Element? target)
    {
        if (dropdown == Dropdown.None)
            return;
        var anchor = dropdownAnchors.GetValueOrDefault(dropdown)?.Current;
        for (var node = target; node != null; node = node.Parent)
        {
            if (node.HasClass("dropdownPanel"))
                return;
            if (node.HasClass("dropdown") && (dropdown == Dropdown.Model || anchor?.IsInclusiveAncestorOf(node) == true))
                return;
        }
        Update(() => dropdown = Dropdown.None);
    }

    Ref<Element> DropdownAnchor(Dropdown kind)
    {
        if (!dropdownAnchors.TryGetValue(kind, out var anchor))
            dropdownAnchors[kind] = anchor = new();
        return anchor;
    }

    // A selected option unmounts. Keep the next Tab relative to the original control.
    void CloseDropdown()
    {
        var anchor = dropdownAnchors.GetValueOrDefault(dropdown)?.Current;
        dropdown = Dropdown.None;
        if (anchor is not { IsAttached: true })
            return;
        var trigger = anchor.IsFocusable ? anchor : Root!.FocusManager.GetTabOrder(anchor).FirstOrDefault(e => e.HasClass("dropdown"));
        trigger?.Focus(new FocusOptions { PreventScroll = true });
    }

    Div DropdownButton(Dropdown kind, string css, string value, Node? leading = null, Node? trailing = null)
    {
        var button = Hit(
            "line dropdownControl dropdown " + css,
            () => ToggleDropdown(kind),
            leading,
            T(value, "grow"),
            trailing,
            Icon(dropdown == kind ? L.ChevronUp : L.ChevronDown, 14, "muted")
        );
        BindDropdownButton(button, kind);
        return button;
    }

    void BindDropdownButton(Div button, Dropdown kind)
    {
        button.Ref = DropdownAnchor(kind);
        button.OnKeyDown += e =>
        {
            if (e.IsComposing || dropdown != Dropdown.None || e.Modifiers != KeyModifiers.None || e.Key is not ("ArrowDown" or "ArrowUp"))
                return;
            e.StopPropagation();
            e.PreventDefault();
            ToggleDropdown(kind);
            var key = e.Key;
            Root!.RequestAfterLayout(() =>
            {
                if (dropdown == kind)
                    MoveChoice(key);
            });
        };
    }

    Div DropdownChoice(string value, bool selected, Action choose, Node? icon = null, string css = "") =>
        Hit(
            "choice " + css + (selected ? " chosen" : ""),
            () =>
            {
                CloseDropdown();
                choose();
            },
            icon,
            T(value, "grow wrap"),
            selected ? Icon(L.Check, 15, "accent") : null
        );

    // The modal body scrolls. Anchor the list to its control in the popup layer
    // so opening a dropdown never moves the rest of the form or clips the last row.
    Div DropdownField(Dropdown kind, Div control, Func<Div> options, string css = "")
    {
        var anchor = control.Ref ??= DropdownAnchor(kind);
        var field = Box("column dropdownField " + css, control);
        if (dropdown != kind || anchor.Current is not { } element)
            return field;
        var list = DropdownOptions(options());
        list.Style = kind == Dropdown.Theme ? "width:164px" : FormattableString.Invariant($"width:{element.BoundingRect.Width}px");
        field.Children.Add(
            new AwAUI.Controls.Popup
            {
                Class = palette.Frame + " dropdownHost",
                Style = FrameStyle + "width:auto;height:auto;background-color:transparent;overflow:visible;padding:0;border:none;box-shadow:none;",
                Anchor = anchor,
                IsOpen = true,
                Align = kind == Dropdown.Theme ? AwAUI.Controls.Primitives.PopperAlign.End : AwAUI.Controls.Primitives.PopperAlign.Start,
                SideOffset = 6,
                // Settings pickers keep focus on the anchor. Let the page consume Escape
                // once there, without closing the preferences page as well.
                AutoFocus = false,
                DismissOnPointerDownOutside = false,
                DismissOnEscape =
                    kind
                        is not (
                            Dropdown.Theme
                            or Dropdown.UiLanguage
                            or Dropdown.CommitLanguage
                            or Dropdown.UiFont
                            or Dropdown.CodeFont
                            or Dropdown.AvatarSource
                            or Dropdown.AvatarStyle
                            or Dropdown.PatchFile
                            or Dropdown.Template
                        ),
                IsOpenChanged = open =>
                {
                    if (!open && dropdown == kind)
                        Update(CloseDropdown);
                },
                Content = list,
            }
        );
        return field;
    }

    Div RemoteField(Dropdown kind, IEnumerable<string> remotes, string current, Action<string> select, string css = "")
    {
        static string Label(string name) => name == "." ? Strings.Local : name;
        return DropdownField(
            kind,
            DropdownButton(kind, "remoteChoice", Label(current), Icon(L.Cloud, 15, "muted")),
            () => ListBox("picker opPicker", remotes.Select(name => DropdownChoice(Label(name), name == current, () => select(name), Icon(L.Cloud, 15, "muted"), "remoteOption"))),
            css
        );
    }
}
