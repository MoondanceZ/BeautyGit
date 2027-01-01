namespace BeautyGit;

public sealed partial class MainPage
{
    static readonly string[] CommitLanguages = [UiLocale.NativeName(UiLocale.English), UiLocale.NativeName(UiLocale.Simplified), UiLocale.NativeName(UiLocale.Traditional)];

    Node CommitLanguageField(Preferences form, Action<Action> edit)
    {
        const Dropdown kind = Dropdown.CommitLanguage;
        var follow = Strings.FollowInterfaceLanguage(UiLocale.NativeName(UiLocale.Current));
        var custom = !form.FollowUiLanguage && !CommitLanguages.Contains(form.Language);
        void Select(string? language) =>
            edit(() =>
            {
                form.FollowUiLanguage = language == null;
                form.Language = language ?? prefs.Language;
            });

        void EnterCustom()
        {
            Select(CommitLanguages.Contains(form.Language) ? "" : form.Language);
            Root!.RequestAfterLayout(() =>
            {
                if (DropdownAnchor(kind).Current is { IsAttached: true } anchor)
                    Root.FocusManager.GetTabOrder(anchor).OfType<InputElement>().FirstOrDefault()?.Focus(new FocusOptions { PreventScroll = true });
            });
        }

        Div control;
        if (!form.FollowUiLanguage)
        {
            var input = Txt(Strings.OutputLanguage, form.Language, v => edit(() => form.Language = v), "language");
            control = Box(
                "line dropdownControl dropdown commitLanguageEdit",
                input,
                Tool(dropdown == kind ? L.ChevronUp : L.ChevronDown, Strings.OutputLanguage, () => ToggleDropdown(kind), "commitLanguage")
            );
            BindDropdownButton(control, kind);
        }
        else
            control = DropdownButton(kind, "commitLanguage", follow);
        control.AriaLabel = Strings.OutputLanguage;

        return Box(
            "column field aiFieldLang",
            T(Strings.OutputLanguage, "medium small"),
            DropdownField(kind, control, () =>
                ListBox(
                    "picker opPicker",
                    [
                        DropdownChoice(follow, form.FollowUiLanguage, () => Select(null), css: "commitLanguageAuto"),
                        .. CommitLanguages.Select(
                            (name, index) => DropdownChoice(name, !form.FollowUiLanguage && form.Language == name, () => Select(name), css: "commitLanguage" + index)
                        ),
                        DropdownChoice(Strings.Custom, custom, EnterCustom, css: "commitLanguageCustom"),
                    ]
                )
            )
        );
    }
}
