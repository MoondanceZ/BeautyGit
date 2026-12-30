namespace BeautyGit;

public sealed partial class MainPage
{
    enum Dropdown
    {
        None,
        Template,
        Remote,
        Destination,
        LocalBranch,
        Project,
        LfsRemote,
        UiFont,
        CodeFont,
        AvatarSource,
        AvatarStyle,
        Model,
    }

    Dropdown dropdown;
    readonly Dictionary<Dropdown, Ref<Element>> dropdownAnchors = [];

    void ToggleDropdown(Dropdown kind) => Update(() => dropdown = dropdown == kind ? Dropdown.None : kind);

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
        button.Ref = DropdownAnchor(kind);
        return button;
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
        var list = options();
        list.Class += " dropdown dropdownPanel";
        list.Style = FormattableString.Invariant($"width:{element.BoundingRect.Width}px");
        field.Children.Add(
            new AwAUI.Controls.Popup
            {
                Class = "frame dropdownHost",
                Style = FrameStyle + "width:auto;height:auto;background-color:transparent;overflow:visible;padding:0;border:none;box-shadow:none;",
                Anchor = anchor,
                IsOpen = true,
                Align = AwAUI.Controls.Primitives.PopperAlign.Start,
                SideOffset = 6,
                // Settings pickers keep focus on the anchor. Let the page consume Escape
                // once there, without closing the preferences page as well.
                AutoFocus = false,
                DismissOnPointerDownOutside = false,
                DismissOnEscape = kind is not (Dropdown.UiFont or Dropdown.CodeFont or Dropdown.AvatarSource or Dropdown.AvatarStyle),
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
        static string Label(string name) => name == "." ? "本地" : name;
        return DropdownField(
            kind,
            DropdownButton(kind, "remoteChoice", Label(current), Icon(L.Cloud, 15, "muted")),
            () => ListBox("picker opPicker", remotes.Select(name => DropdownChoice(Label(name), name == current, () => select(name), Icon(L.Cloud, 15, "muted"), "remoteOption"))),
            css
        );
    }
}
